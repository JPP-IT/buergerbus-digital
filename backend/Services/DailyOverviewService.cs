using BuergerbusAPI.Data;
using BuergerbusAPI.Endpoints;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace BuergerbusAPI.Services;

/// <summary>
/// Sends the overview of a day to everybody who has chosen a time for it in the profile (F12.7), see <see cref="DailyOverview"/>.
/// Preparing the mail and remembering it is one step in the database, so it neither gets lost nor comes twice.
/// </summary>
public sealed class DailyOverviewService(IServiceScopeFactory scopes, ILogger<DailyOverviewService> logger)
{
    private static readonly TimeSpan PauseAfterFailure = TimeSpan.FromMinutes(1);

    // By account. Only the worker is here, one run after the other.
    private readonly Dictionary<int, DateTime> pausedUntil = [];

    public async Task SendDueAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        var now = RideTimes.ToLocal(nowUtc);
        List<int> due;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var chosen = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Benutzer.AcrossInitiatives()
                .Where(user => user.Aktiv && user.TagesuebersichtUm != null)
                .Select(user => new { user.Id, user.TagesuebersichtUm, user.TagesuebersichtErledigtBis }).ToListAsync(ct);
            due = [.. chosen.Where(user => DailyOverview.IsDue(user.TagesuebersichtUm!.Value, user.TagesuebersichtErledigtBis, now)).Select(user => user.Id)];
        }

        foreach (var userId in due.Where(id => !pausedUntil.TryGetValue(id, out var until) || until <= nowUtc))
        {
            try
            {
                await SendAsync(userId, now, ct);
                pausedUntil.Remove(userId);
            }
            catch (Exception exception) when (!ct.IsCancellationRequested)
            {
                // One person does not stop the others.
                pausedUntil[userId] = nowUtc + PauseAfterFailure;
                logger.LogError(exception, "Konto {UserId}: Die Tagesübersicht konnte nicht vorbereitet werden. Der nächste Versuch folgt in einer Minute.", userId);
            }
        }
    }

    private async Task SendAsync(int userId, DateTime now, CancellationToken ct)
    {
        // What a failed attempt leaves in the database context must not get into the next one.
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        // Another server is at it, or the account is just being changed. The next run looks again.
        if ((await db.Database.SqlQuery<int>($"SELECT Id FROM Benutzer WHERE Id = {userId} FOR UPDATE SKIP LOCKED").ToListAsync(ct)).Count == 0)
            return;

        var user = await db.Benutzer.AcrossInitiatives().AsNoTracking().Include(item => item.Fahrer)
            .Include(item => item.BenutzerRollen).ThenInclude(role => role.Rolle).SingleAsync(item => item.Id == userId, ct);
        if (!user.Aktiv || user.TagesuebersichtUm is not { } time || !DailyOverview.IsDue(time, user.TagesuebersichtErledigtBis, now))
            return;

        var moment = DailyOverview.LastMoment(time, now);
        var day = DailyOverview.DayOf(moment);
        var parts = await FindPartsAsync(services, user, day, now, ct);
        // Nobody needs a mail that says that there is nothing.
        if (parts.Count > 0)
        {
            var context = new DailyOverviewTemplateContext(user.Nutzername, DailyOverview.NameOf(day), string.Join("\n\n", parts));
            var mail = await services.GetRequiredService<EmailTemplateService>().RenderAsync(EmailTemplateService.DailyOverview, context, ct);
            // Not urgent: at seven o'clock many of them would be in front of a ride that is cancelled.
            await services.GetRequiredService<EmailOutboxService>().EnqueueAsync(EmailTemplateService.DailyOverview, mail, user,
                MailRecipients.Has(user, AuthUtils.AdminRole) ? null : user.InitiativeId, isUrgent: false, ct);
        }

        await db.Benutzer.AcrossInitiatives().Where(item => item.Id == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.TagesuebersichtErledigtBis, moment), ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>By the roles somebody has now. Whoever has several gets all of it in one mail.</summary>
    private static async Task<List<string>> FindPartsAsync(IServiceProvider services, Benutzer user, DateTime day, DateTime now, CancellationToken ct)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var isAdmin = MailRecipients.Has(user, AuthUtils.AdminRole);
        var isPlanner = MailRecipients.Has(user, AuthUtils.DisponentRole);
        int? driverId = user.Fahrer is { Aktiv: true } driver ? driver.Id : null;

        var end = day.AddDays(1);
        var ofTheDay = db.Fahrten.AcrossInitiatives().Where(ride => ride.Datum < end && (ride.Datum >= day || ride.DatumBis >= day));
        if (!isAdmin)
            ofTheDay = ofTheDay.Where(ride => ride.InitiativeId == user.InitiativeId && (isPlanner || ride.FahrerId == driverId && driverId != null));
        var rides = await FindRidesAsync(services, ofTheDay, day, now, ct);

        var openRequests = !isAdmin && !isPlanner ? [] : await db.Mietanfragen.AcrossInitiatives()
            .Where(request => request.Status == MietanfrageStatus.Offen && (isAdmin || request.InitiativeId == user.InitiativeId))
            .GroupBy(request => request.InitiativeId).Select(group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(group => group.Key, group => group.Count, ct);

        var parts = new List<string?>();
        if (driverId is not null)
            parts.Add(DailyOverview.OwnRides([.. rides.Where(ride => ride.Facts.DriverId == driverId && ride.Facts.InitiativeId == user.InitiativeId)]));
        if (isPlanner)
            parts.AddRange(DailyOverview.Initiative([.. rides.Where(ride => ride.Facts.InitiativeId == user.InitiativeId)], openRequests.GetValueOrDefault(user.InitiativeId)));
        if (isAdmin)
        {
            var initiatives = await db.Initiativen.AcrossInitiatives().OrderBy(item => item.Name).Select(item => new { item.Id, item.Name }).ToListAsync(ct);
            parts.Add(DailyOverview.AllInitiatives(initiatives.Select(item =>
                (item.Name, (IReadOnlyList<OverviewRide>)[.. rides.Where(ride => ride.Facts.InitiativeId == item.Id)], openRequests.GetValueOrDefault(item.Id)))));
        }

        return [.. parts.OfType<string>()];
    }

    private static async Task<List<OverviewRide>> FindRidesAsync(IServiceProvider services, IQueryable<Fahrten> ofTheDay, DateTime day, DateTime now, CancellationToken ct)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var settings = await services.GetRequiredService<SystemSettingsService>().GetAsync(ct);
        // Neither drafts nor what is cancelled or already over. As in the calendar, a ride past midnight belongs to the day it
        // starts, and a rental to every day it reaches into.
        var rides = (await FahrtenEndpoints.CurrentFactsAsync(ofTheDay, settings.DefaultRideDurationMinutes, ct))
            .Where(ride => ride.IsAhead(now) && (ride.Date >= day || ride.IsRental && ride.PlannedEnd > day)).ToList();
        var ids = rides.Select(ride => ride.RideId).ToList();
        var passengers = await db.FahrtTeilnehmer.AcrossInitiatives().Where(item => ids.Contains(item.FahrtId))
            .GroupBy(item => item.FahrtId).Select(group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(group => group.Key, group => group.Count, ct);
        var vehicleIds = rides.Select(ride => ride.VehicleId).OfType<int>().Distinct().ToList();
        var vehicles = await db.Fahrzeuge.AcrossInitiatives().AsNoTracking().Where(vehicle => vehicleIds.Contains(vehicle.Id)).ToDictionaryAsync(vehicle => vehicle.Id, ct);
        var drivers = await services.GetRequiredService<MailRecipients>().ActiveDriversAsync([.. rides.Select(ride => ride.DriverId).OfType<int>().Distinct()], ct);

        return [.. rides.OrderBy(ride => ride.Start).ThenBy(ride => ride.RideId).Select(ride => new OverviewRide(ride,
            ride.VehicleId is int id && vehicles.TryGetValue(id, out var vehicle) ? FahrtenEndpoints.VehicleName(vehicle) : "ohne Fahrzeug",
            passengers.GetValueOrDefault(ride.RideId), ride.DriverId is int driver && drivers.Contains((driver, ride.InitiativeId))))];
    }
}
