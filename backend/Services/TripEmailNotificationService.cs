using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Services;

/// <summary>
/// Who is told about a ride or a rental request. The disposition and the drivers get it through <see cref="WaitingNews"/>:
/// what is urgent right away, the rest together a little later (F12.6). A guest waits for the answer and gets it directly.
/// </summary>
public sealed class TripEmailNotificationService(
    AppDbContext db, ILogger<TripEmailNotificationService> logger, SystemSettingsService settingsService, EmailOutboxService outbox, EmailTemplateService templates,
    MailRecipients recipients, MailBundleService bundles)
{
    /// <summary>
    /// Tells about changes that are already stored. What cannot be stored for one person is logged and does not stop the
    /// others, so this needs a database context of its own.
    /// </summary>
    public async Task SendRideEventsAsync(IReadOnlyCollection<RideEvent> events, int? actingUserId)
    {
        var urgent = new HashSet<int>();
        await db.AcrossInitiativesAsync(async () =>
        {
            await ForgetWhoHasTakenAsync(events);
            var now = RideTimes.LocalNow();
            var settings = await settingsService.GetAsync();
            // The rides of a series share one mail, so they are urgent together.
            foreach (var group in RideEvents.GroupsOf(events))
            {
                var (type, driverId, ride) = (group[0].Type, group[0].DriverId, group[0].Ride);
                if (!MailSelection.IsSwitchedOn(settings, type))
                {
                    logger.LogInformation("Mail {MailType} aufgrund der Systemeinstellung übersprungen.", type);
                    continue;
                }

                try
                {
                    var isUrgent = MailUrgency.IsUrgent(type, group.Any(item => RideEvents.IsAtShortNotice(item.Ride, now)));
                    var users = Interested(type, driverId is int driver
                        ? await recipients.ActiveDriverAsync(driver, ride.InitiativeId)
                        : await recipients.PlannersAsync(ride.InitiativeId, actingUserId));
                    var stored = await StoreAsync(users, isForPlanners: driverId is null, $"Fahrt {ride.RideId}",
                        user => group.Select(item => MailBundleService.About(item, user.Id, isUrgent)));
                    if (isUrgent)
                        urgent.UnionWith(stored);

                    // Whoever has done it knows. What still waits for them about these rides is out of date, and what waits for
                    // others, also from an earlier change, is not passed on to them.
                    if (driverId is null && actingUserId is not null)
                    {
                        var rides = group.Select(item => (int?)item.Ride.RideId).ToList();
                        var waiting = db.WaitingNews.Where(news => news.ToldTo != null && rides.Contains(news.RideId));
                        await waiting.Where(news => news.UserId == actingUserId).ExecuteDeleteAsync();
                        var andThem = $",{actingUserId}";
                        await waiting.ExecuteUpdateAsync(set => set.SetProperty(news => news.ToldTo, news => news.ToldTo + andThem));
                    }
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Fahrt {RideId}: Eine Meldung dazu konnte nicht vorgemerkt werden.", ride.RideId);
                }
            }
        });

        await bundles.SendUrgentAsync(urgent);
    }

    private async Task ForgetWhoHasTakenAsync(IReadOnlyCollection<RideEvent> events)
    {
        var rides = events.Where(item => item.Type == RideEvents.DriverAssigned).Select(item => (int?)item.Ride.RideId).ToList();
        if (rides.Count == 0)
            return;

        try
        {
            await MailBundleService.ForgetWhoHasTakenAsync(db, rides);
        }
        catch (Exception exception)
        {
            // What has happened now is more important.
            logger.LogError(exception, "Fahrt {RideId}: Eine überholte Vormerkung dazu konnte nicht gelöscht werden.", rides[0]);
        }
    }

    /// <summary>To everybody who plans for the initiative. Who asks and for what stands in the application only.</summary>
    public async Task SendRentalRequestReceivedEmailsAsync(Mietanfrage request)
    {
        const string type = "RentalRequestReceived";
        var isUrgent = MailUrgency.IsUrgent(type, RideEvents.BeginsSoon(request.Von, RideTimes.LocalNow()));
        var users = Interested(type, await recipients.PlannersAsync(request.InitiativeId));
        var stored = await StoreAsync(users, isForPlanners: true, $"Mietanfrage {request.Id}", user =>
            [new WaitingNews { UserId = user.Id, InitiativeId = request.InitiativeId, RentalRequestId = request.Id, IsUrgent = isUrgent, CreatedAtUtc = DateTime.UtcNow }]);
        if (isUrgent)
            await bundles.SendUrgentAsync(stored);
    }

    /// <summary>The same news for several people, each on their own: what cannot be stored for one does not stop the others.</summary>
    /// <param name="concerned">For the log: only a number, no names or addresses.</param>
    /// <returns>The accounts that have them now.</returns>
    private async Task<List<int>> StoreAsync(
        List<Benutzer> users, bool isForPlanners, string concerned, Func<Benutzer, IEnumerable<WaitingNews>> newsFor)
    {
        var stored = new List<int>();
        foreach (var user in users)
        {
            var news = newsFor(user).ToList();
            foreach (var item in news)
                item.ToldTo = isForPlanners ? MailBundleService.ToldTo(users) : null;
            try
            {
                await SaveAsync(news);
                stored.Add(user.Id);
            }
            catch (Exception exception)
            {
                try
                {
                    // Deleted just now. Then it is as if they had been deleted afterwards: somebody else may have to know.
                    if (!isForPlanners || await db.Benutzer.AcrossInitiatives().AnyAsync(item => item.Id == user.Id))
                        throw;
                    news.ForEach(item => item.UserId = null);
                    await SaveAsync(news);
                }
                catch (Exception)
                {
                    logger.LogError(exception, "{Concerned}: Eine Meldung dazu konnte nicht vorgemerkt werden.", concerned);
                }
            }
        }

        return stored;

        async Task SaveAsync(List<WaitingNews> news)
        {
            db.WaitingNews.AddRange(news);
            try
            {
                await db.SaveChangesAsync();
            }
            finally
            {
                // What could not be saved must not be tried again for the next person.
                db.ChangeTracker.Clear();
            }
        }
    }

    // Nobody gets a mail they have deselected (F12.4). It is checked again before the mail is made.
    private List<Benutzer> Interested(string type, List<Benutzer> users)
    {
        var interested = users.Where(user => MailSelection.IsWanted(user.AbgewaehlteMails, type)).ToList();
        if (interested.Count < users.Count)
            logger.LogInformation("Mail {MailType} für {Count} Konten nicht vorbereitet: im Profil abgewählt.", type, users.Count - interested.Count);
        return interested;
    }

    /// <param name="note">What the guest has to know apart from the message of the disposition.</param>
    public async Task SendRentalRequestDecidedEmailAsync(Mietanfrage request, string vehicleName, string? note)
    {
        if (await recipients.GuestAsync(request) is not { } user) return;

        var type = request.Status == MietanfrageStatus.Angenommen ? "RentalRequestAccepted" : "RentalRequestRejected";
        var message = request.Antwort is null ? "Bei Fragen wende dich bitte an deine Bürgerbus-Initiative." : $"Nachricht der Disposition: {request.Antwort}";
        if (note is not null)
            message = $"{note} {message}";
        await SendToGuestAsync(type, new RentalRequestDecisionTemplateContext(user.Nutzername, vehicleName, RideConflictService.Period(request.Von, request.Bis), await InitiativeNameAsync(request.InitiativeId), message), user, request);
    }

    /// <summary>The request was accepted, but its rental is not planned any more. Without the message that came with the acceptance.</summary>
    public async Task SendRentalRequestCancelledEmailAsync(Mietanfrage request, string vehicleName)
    {
        if (await recipients.GuestAsync(request) is not { } user) return;

        await SendToGuestAsync("RentalRequestCancelled", new RentalRequestCancelledTemplateContext(user.Nutzername, vehicleName, RideConflictService.Period(request.Von, request.Bis), await InitiativeNameAsync(request.InitiativeId)), user, request);
    }

    private async Task SendToGuestAsync(string type, object context, Benutzer user, Mietanfrage request)
        => await outbox.EnqueueAsync(type, await templates.RenderAsync(type, context), user, request.InitiativeId, MailUrgency.IsUrgent(type, beginsSoon: false));

    private async Task<string> InitiativeNameAsync(int id)
        => await db.Initiativen.AsNoTracking().Where(item => item.Id == id).Select(item => item.Name).FirstOrDefaultAsync() ?? "Bürgerbus";
}
