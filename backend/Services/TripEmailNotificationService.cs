using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace BuergerbusAPI.Services;

public sealed class TripEmailNotificationService(AppDbContext db, IHttpContextAccessor httpContextAccessor, ILogger<TripEmailNotificationService> logger, SystemSettingsService settingsService, EmailOutboxService outbox, EmailTemplateService templates)
{
    /// <summary>Every mail about a ride or a rental request is prepared here, so nobody gets one they have deselected (F12.4).</summary>
    /// <param name="beginsSoon">See <see cref="MailUrgency.IsUrgent"/>.</param>
    private async Task QueueAsync(string type, object context, Benutzer user, int? initiativeId, bool beginsSoon = false)
    {
        if (!MailSelection.IsWanted(user.AbgewaehlteMails, type))
        {
            logger.LogInformation("Mail {MailType} nicht vorbereitet: im Profil abgewählt.", type);
            return;
        }

        var rendered = await templates.RenderAsync(type, context);
        var creatorId = int.TryParse(httpContextAccessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
        var notification = new Notification { Id = Guid.NewGuid(), Type = type, Subject = rendered.Subject, Message = rendered.PlainText, CreatedByUserId = creatorId, CreatedAt = DateTime.UtcNow, Status = "Pending", RecipientGroup = "SingleUser" };
        var recipient = new NotificationRecipient { Id = Guid.NewGuid(), NotificationId = notification.Id, UserId = user.Id, Email = user.Email, DisplayName = user.Nutzername, Status = "Pending", CreatedAt = DateTime.UtcNow };
        notification.Recipients.Add(recipient);
        db.Notifications.Add(notification);
        await db.SaveChangesAsync();
        await outbox.EnqueueAsync(type, user.Email, user.Nutzername, rendered.Subject, rendered.Html, MailUrgency.IsUrgent(type, beginsSoon), notification.Id, recipient.Id, initiativeId);
    }

    private async Task<Benutzer?> GetUserAsync(Fahrer fahrer) => await db.Benutzer.FirstOrDefaultAsync(user => user.Id == fahrer.BenutzerId);

    public async Task SendTripSelfRegistrationEmailAsync(Fahrten ride, Fahrer fahrer)
    {
        var settings = await settingsService.GetAsync();
        if (!settings.EnableSelfRegistrationEmails) { logger.LogInformation("Selbstanmeldungs-E-Mail aufgrund der Systemeinstellung übersprungen."); return; }
        var user = await GetUserAsync(fahrer); if (user is null) return;
        var context = new SelfRegistrationTemplateContext(user.Nutzername ?? user.Vorname ?? "", ride.Datum.ToString("dd.MM.yyyy"), ride.Startzeit.ToString("HH:mm"), ride.Zielort ?? "nicht angegeben", ride.Initiative?.Name ?? "Bürgerbus");
        // Drivers can also enter themselves afterwards.
        var now = RideTimes.LocalNow();
        var isOver = RideTimes.PlannedEnd(ride, ride.Teilnehmer.SelectMany(passenger => passenger.Teilstrecken), settings.DefaultRideDurationMinutes) <= now;
        await QueueAsync("TripSelfRegistered", context, user, ride.InitiativeId, !isOver && RideEvents.BeginsSoon(ride.Startzeit, now));
    }

    /// <summary>
    /// Prepares the mails for changes that are already stored. Each person gets one mail per kind of event, however many
    /// rides it is about. One that fails is logged and does not stop the others, so this needs a database context of its
    /// own. The rides can belong to another initiative than the one who changes them, as after deleting a vehicle that
    /// has moved: every search for recipients therefore names the initiative of the ride.
    /// </summary>
    public Task SendRideEventsAsync(IReadOnlyCollection<RideEvent> events, int? actingUserId) => db.AcrossInitiativesAsync(async () =>
    {
        var now = RideTimes.LocalNow();
        // Some mails state one time or one destination, so only rides that agree in them share such a mail.
        var groups = events.GroupBy(item => (item.Type, item.DriverId, item.Ride.InitiativeId, item.Text,
            Time: item.Type is RideEvents.DriverAssigned or RideEvents.Updated or RideEvents.ChangedAtShortNotice ? item.Ride.Start.ToString("HH:mm") : "",
            Destination: item.Type is RideEvents.DriverAssigned or RideEvents.Updated ? item.Ride.Destination : ""));
        foreach (var group in groups)
        {
            var (type, driverId, initiativeId, text, _, _) = group.Key;
            var rides = group.Select(item => item.Ride).OrderBy(ride => ride.Start).ToList();
            var beginsSoon = rides.Any(ride => RideEvents.IsAtShortNotice(ride, now));
            try
            {
                if (type == RideEvents.DriverAssigned && !(await settingsService.GetAsync()).EnableDriverAssignmentEmails)
                {
                    logger.LogInformation("Fahrerzuweisungs-E-Mail aufgrund der Systemeinstellung übersprungen.");
                    continue;
                }

                var recipients = driverId is int driver ? await ActiveDriverAsync(driver, initiativeId) : await PlannersAsync(initiativeId, actingUserId);
                var initiativeName = await InitiativeNameAsync(initiativeId);
                foreach (var user in recipients)
                {
                    try
                    {
                        await QueueAsync(type, ContextOf(type, user, rides, text, initiativeName), user, initiativeId, beginsSoon);
                    }
                    catch (Exception exception)
                    {
                        LogFailed(exception, rides[0].RideId);
                    }
                }
            }
            catch (Exception exception)
            {
                LogFailed(exception, rides[0].RideId);
            }
        }

        // Only the id of the ride, no names or addresses. What could not be saved must not be tried again with the next mail.
        void LogFailed(Exception exception, int rideId)
        {
            db.ChangeTracker.Clear();
            logger.LogError(exception, "Fahrt {RideId}: Eine Mail dazu konnte nicht vorbereitet werden.", rideId);
        }
    });

    private static object ContextOf(string type, Benutzer user, List<RideFacts> rides, string text, string initiativeName)
    {
        var (name, days, time) = (user.Nutzername ?? user.Vorname ?? "", RideEvents.DaysOf(rides), rides[0].Start.ToString("HH:mm"));
        var destination = string.IsNullOrWhiteSpace(rides[0].Destination) ? "nicht angegeben" : rides[0].Destination;
        return type switch
        {
            RideEvents.DriverAssigned => new DriverAssignmentTemplateContext(name, days, time, destination, initiativeName),
            RideEvents.Updated => new TripUpdatedTemplateContext(name, days, time, destination, initiativeName, text),
            RideEvents.ChangedAtShortNotice => new TripChangedShortNoticeTemplateContext(name, days, time, initiativeName, text),
            RideEvents.Reopened => new TripReopenedTemplateContext(name, days, RideEvents.ListOf(rides), initiativeName, text),
            _ => new TripEndedForDriverTemplateContext(name, days, RideEvents.ListOf(rides), initiativeName)
        };
    }

    // A driver who is blocked or has moved to another initiative stays in the ride, but gets no more data of it.
    private Task<List<Benutzer>> ActiveDriverAsync(int driverId, int initiativeId)
        => db.Benutzer.AsNoTracking()
            .Where(user => user.Aktiv && user.InitiativeId == initiativeId && user.Fahrer!.Id == driverId && user.Fahrer.Aktiv)
            .ToListAsync();

    /// <summary>
    /// The disposition of an initiative or, if it has none, the administration, which works for all initiatives. Without
    /// the one who has just done it: they know, and nobody else is told instead. The same goes for those who have deselected
    /// the mail: they are still responsible, so it does not go to the administration in their place.
    /// </summary>
    private async Task<List<Benutzer>> PlannersAsync(int initiativeId, int? exceptUserId = null)
    {
        var active = db.Benutzer.AsNoTracking().Where(user => user.Aktiv && user.AktiviertAm != null);
        var planners = await active
            .Where(user => user.InitiativeId == initiativeId && user.BenutzerRollen.Any(role => role.Rolle!.Rollenname == AuthUtils.DisponentRole))
            .OrderBy(user => user.Id).ToListAsync();
        if (planners.Count == 0)
        {
            logger.LogWarning("Für Initiative {InitiativeId} gibt es keine aktive Disposition. Die Mail geht an die Administration.", initiativeId);
            planners = await active.AcrossInitiatives()
                .Where(user => user.BenutzerRollen.Any(role => role.Rolle!.Rollenname == AuthUtils.AdminRole))
                .OrderBy(user => user.Id).ToListAsync();
        }

        return [.. planners.Where(user => user.Id != exceptUserId)];
    }

    /// <summary>To everybody who plans for the initiative. Who asks and for what stands in the application only.</summary>
    public async Task SendRentalRequestReceivedEmailsAsync(Mietanfrage request, string vehicleName)
    {
        var recipients = await PlannersAsync(request.InitiativeId);
        var initiativeName = await InitiativeNameAsync(request.InitiativeId);
        var beginsSoon = RideEvents.BeginsSoon(request.Von, RideTimes.LocalNow());
        foreach (var user in recipients)
        {
            var context = new RentalRequestReceivedTemplateContext(user.Nutzername, vehicleName, RideConflictService.Period(request.Von, request.Bis), request.Personenzahl.ToString(), initiativeName);
            await QueueAsync("RentalRequestReceived", context, user, request.InitiativeId, beginsSoon);
        }
    }

    /// <param name="note">What the guest has to know apart from the message of the disposition.</param>
    public async Task SendRentalRequestDecidedEmailAsync(Mietanfrage request, string vehicleName, string? note)
    {
        if (await GuestAsync(request) is not { } user) return;

        var type = request.Status == MietanfrageStatus.Angenommen ? "RentalRequestAccepted" : "RentalRequestRejected";
        var message = request.Antwort is null ? "Bei Fragen wende dich bitte an deine Bürgerbus-Initiative." : $"Nachricht der Disposition: {request.Antwort}";
        if (note is not null)
            message = $"{note} {message}";
        var context = new RentalRequestDecisionTemplateContext(user.Nutzername, vehicleName, RideConflictService.Period(request.Von, request.Bis), await InitiativeNameAsync(request.InitiativeId), message);
        await QueueAsync(type, context, user, request.InitiativeId);
    }

    /// <summary>The request was accepted, but its rental is not planned any more. Without the message that came with the acceptance.</summary>
    public async Task SendRentalRequestCancelledEmailAsync(Mietanfrage request, string vehicleName)
    {
        if (await GuestAsync(request) is not { } user) return;

        var context = new RentalRequestCancelledTemplateContext(user.Nutzername, vehicleName, RideConflictService.Period(request.Von, request.Bis), await InitiativeNameAsync(request.InitiativeId));
        await QueueAsync("RentalRequestCancelled", context, user, request.InitiativeId);
    }

    // An account that is blocked or has moved to another initiative gets no more data of this one.
    private Task<Benutzer?> GuestAsync(Mietanfrage request)
        => db.Benutzer.AsNoTracking().FirstOrDefaultAsync(user => user.Id == request.GastId && user.Aktiv && user.InitiativeId == request.InitiativeId);

    private async Task<string> InitiativeNameAsync(int id)
        => await db.Initiativen.AsNoTracking().Where(item => item.Id == id).Select(item => item.Name).FirstOrDefaultAsync() ?? "Bürgerbus";
}
