using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace BuergerbusAPI.Services;

public sealed class TripEmailNotificationService(AppDbContext db, IHttpContextAccessor httpContextAccessor, ILogger<TripEmailNotificationService> logger, SystemSettingsService settingsService, EmailOutboxService outbox, EmailTemplateService templates)
{
    private async Task QueueRenderedAsync(string type, RenderedEmail rendered, Benutzer user, int? initiativeId)
    {
        var creatorId = int.TryParse(httpContextAccessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
        var notification = new Notification { Id = Guid.NewGuid(), Type = type, Subject = rendered.Subject, Message = rendered.PlainText, CreatedByUserId = creatorId, CreatedAt = DateTime.UtcNow, Status = "Pending", RecipientGroup = "SingleUser" };
        var recipient = new NotificationRecipient { Id = Guid.NewGuid(), NotificationId = notification.Id, UserId = user.Id, Email = user.Email, DisplayName = user.Nutzername, Status = "Pending", CreatedAt = DateTime.UtcNow };
        notification.Recipients.Add(recipient);
        db.Notifications.Add(notification);
        await db.SaveChangesAsync();
        await outbox.EnqueueAsync(type, user.Email, user.Nutzername, rendered.Subject, rendered.Html, notification.Id, recipient.Id, initiativeId);
    }

    private async Task<Benutzer?> GetUserAsync(Fahrer fahrer) => await db.Benutzer.FirstOrDefaultAsync(user => user.Id == fahrer.BenutzerId);

    public async Task SendTripSelfRegistrationEmailAsync(Fahrten ride, Fahrer fahrer)
    {
        if (!(await settingsService.GetAsync()).EnableSelfRegistrationEmails) { logger.LogInformation("Selbstanmeldungs-E-Mail aufgrund der Systemeinstellung übersprungen."); return; }
        var user = await GetUserAsync(fahrer); if (user is null) return;
        var context = new SelfRegistrationTemplateContext(user.Nutzername ?? user.Vorname ?? "", ride.Datum.ToString("dd.MM.yyyy"), ride.Startzeit.ToString("HH:mm"), ride.Zielort ?? "nicht angegeben", ride.Initiative?.Name ?? "Bürgerbus");
        await QueueRenderedAsync("TripSelfRegistered", await templates.RenderAsync("TripSelfRegistered", context), user, ride.InitiativeId);
    }

    public async Task SendTripDriverAssignedEmailAsync(Fahrten ride, Fahrer fahrer, ClaimsPrincipal assignedBy)
    {
        if (!(await settingsService.GetAsync()).EnableDriverAssignmentEmails) { logger.LogInformation("Fahrerzuweisungs-E-Mail aufgrund der Systemeinstellung übersprungen."); return; }
        var user = await GetUserAsync(fahrer); if (user is null) return;
        var context = new DriverAssignmentTemplateContext(user.Nutzername ?? user.Vorname ?? "", ride.Datum.ToString("dd.MM.yyyy"), ride.Startzeit.ToString("HH:mm"), ride.Zielort ?? "nicht angegeben", ride.Initiative?.Name ?? "Bürgerbus");
        await QueueRenderedAsync("TripDriverAssigned", await templates.RenderAsync("TripDriverAssigned", context), user, ride.InitiativeId);
    }

    public async Task SendTripUpdatedEmailAsync(Fahrten ride, Fahrer fahrer, string changedFieldsSummary)
    {
        if (string.IsNullOrWhiteSpace(changedFieldsSummary)) return;
        var user = await GetUserAsync(fahrer); if (user is null) return;
        var context = new TripUpdatedTemplateContext(user.Nutzername ?? user.Vorname ?? "", ride.Datum.ToString("dd.MM.yyyy"), ride.Startzeit.ToString("HH:mm"), ride.Zielort ?? "nicht angegeben", ride.Initiative?.Name ?? "Bürgerbus", changedFieldsSummary);
        await QueueRenderedAsync("TripUpdated", await templates.RenderAsync("TripUpdated", context), user, ride.InitiativeId);
    }

    /// <summary>
    /// A driver has taken an open ride (F18). To everybody who plans for the initiative, but not to the driver, who may plan
    /// as well. Who rides along stands in the application only.
    /// </summary>
    public async Task SendRideTakenEmailsAsync(Fahrten ride, int driverId, IReadOnlyCollection<RideOverlapDto> overlaps)
    {
        var note = RideConflictService.NoteForDisposition(overlaps);
        await SendToDispositionAsync(ride, driverId, "RideTaken", (recipient, driver, initiative) => new RideTakenTemplateContext(
            recipient, driver, ride.Datum.ToString("dd.MM.yyyy"), ride.Startzeit.ToString("HH:mm"), ride.Zielort ?? "nicht angegeben", initiative, note));
    }

    /// <summary>A driver has given a ride back, so it needs another one (F18). Otherwise as <see cref="SendRideTakenEmailsAsync"/>.</summary>
    public Task SendRideGivenBackEmailsAsync(Fahrten ride, int driverId)
        => SendToDispositionAsync(ride, driverId, "RideGivenBack", (recipient, driver, initiative) => new RideGivenBackTemplateContext(
            recipient, driver, ride.Datum.ToString("dd.MM.yyyy"), ride.Startzeit.ToString("HH:mm"), ride.Zielort ?? "nicht angegeben", initiative));

    private async Task SendToDispositionAsync(Fahrten ride, int driverId, string type, Func<string, string, string, object> contextFor)
    {
        var driver = await db.Benutzer.AsNoTracking().FirstOrDefaultAsync(user => user.Fahrer!.Id == driverId); if (driver is null) return;
        var initiativeName = await InitiativeNameAsync(ride.InitiativeId);
        foreach (var user in (await DispositionAsync(ride.InitiativeId)).Where(user => user.Id != driver.Id))
        {
            var rendered = await templates.RenderAsync(type, contextFor(user.Nutzername, driver.Nutzername, initiativeName));
            await QueueRenderedAsync(type, rendered, user, ride.InitiativeId);
        }
    }

    private async Task<List<Benutzer>> DispositionAsync(int initiativeId)
    {
        var active = db.Benutzer.AsNoTracking().Where(user => user.Aktiv && user.AktiviertAm != null);
        var recipients = await active
            .Where(user => user.InitiativeId == initiativeId && user.BenutzerRollen.Any(role => role.Rolle!.Rollenname == AuthUtils.DisponentRole))
            .OrderBy(user => user.Id).ToListAsync();
        if (recipients.Count > 0) return recipients;

        // Admins work for all initiatives, so nothing gets lost.
        logger.LogWarning("Für Initiative {InitiativeId} gibt es keine aktive Disposition. Die Mail geht an die Administration.", initiativeId);
        return await active.AcrossInitiatives()
            .Where(user => user.BenutzerRollen.Any(role => role.Rolle!.Rollenname == AuthUtils.AdminRole))
            .OrderBy(user => user.Id).ToListAsync();
    }

    /// <summary>To everybody who plans for the initiative. Who asks and for what stands in the application only.</summary>
    public async Task SendRentalRequestReceivedEmailsAsync(Mietanfrage request, string vehicleName)
    {
        var recipients = await DispositionAsync(request.InitiativeId);
        var initiativeName = await InitiativeNameAsync(request.InitiativeId);
        foreach (var user in recipients)
        {
            var context = new RentalRequestReceivedTemplateContext(user.Nutzername, vehicleName, RideConflictService.Period(request.Von, request.Bis), request.Personenzahl.ToString(), initiativeName);
            await QueueRenderedAsync("RentalRequestReceived", await templates.RenderAsync("RentalRequestReceived", context), user, request.InitiativeId);
        }
    }

    /// <param name="askedPeriod">What the guest had asked for, if the disposition has changed the period.</param>
    public async Task SendRentalRequestDecidedEmailAsync(Mietanfrage request, string vehicleName, string? askedPeriod)
    {
        // An account that is blocked or has moved to another initiative gets no more data of this one.
        var user = await db.Benutzer.AsNoTracking().FirstOrDefaultAsync(user => user.Id == request.GastId && user.Aktiv && user.InitiativeId == request.InitiativeId);
        if (user is null) return;

        var type = request.Status == MietanfrageStatus.Angenommen ? "RentalRequestAccepted" : "RentalRequestRejected";
        var message = request.Antwort is null ? "Bei Fragen wende dich bitte an deine Bürgerbus-Initiative." : $"Nachricht der Disposition: {request.Antwort}";
        if (askedPeriod is not null)
            message = $"Die Disposition hat den Zeitraum angepasst. Angefragt hattest du das Fahrzeug {askedPeriod}. {message}";
        var context = new RentalRequestDecisionTemplateContext(user.Nutzername, vehicleName, RideConflictService.Period(request.Von, request.Bis), await InitiativeNameAsync(request.InitiativeId), message);
        await QueueRenderedAsync(type, await templates.RenderAsync(type, context), user, request.InitiativeId);
    }

    private async Task<string> InitiativeNameAsync(int id)
        => await db.Initiativen.AsNoTracking().Where(item => item.Id == id).Select(item => item.Name).FirstOrDefaultAsync() ?? "Bürgerbus";
}
