using BuergerbusAPI.Data;
using BuergerbusAPI.Endpoints;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;
using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BuergerbusAPI.Services;

/// <summary>
/// Turns <see cref="WaitingNews"/> into mails (F12.6). What is not urgent waits, and then everything for one person goes into
/// one mail. Its text comes from the rides as they are at that moment, so several changes become one and what has been undone
/// is left out. Preparing the mail and deleting the news is one step in the database: whatever goes wrong, neither is one lost
/// nor is one told twice.
/// </summary>
public sealed class MailBundleService(IServiceScopeFactory scopes, ILogger<MailBundleService> logger)
{
    /// <summary>Counts from the oldest news somebody has not got yet, so there is never more than one bundle in this time.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private static readonly TimeSpan PauseAfterFailure = TimeSpan.FromMinutes(1);

    // The news of a change are stored right after the change itself. A bundle in between would already tell it, and then once more.
    private static readonly TimeSpan PauseAfterChange = TimeSpan.FromSeconds(30);

    private static readonly JsonSerializerOptions JsonOptions = new() { IgnoreReadOnlyProperties = true, Converters = { new JsonStringEnumConverter() } };

    private const string RentalRequestReceived = "RentalRequestReceived";

    // What nobody should overlook comes first.
    private static readonly string[] Order =
    [
        RideEvents.Cancelled, RideEvents.DriverRemoved, RideEvents.ChangedAtShortNotice, RideEvents.Reopened,
        RentalRequestReceived, RideEvents.Updated, RideEvents.DriverAssigned, RideEvents.SelfRegistered, RideEvents.Taken
    ];

    // By account, 0 for the news of deleted ones.
    private readonly ConcurrentDictionary<int, DateTime> pausedUntil = new();

    /// <param name="InitiativeId">Missing if the initiative has been deleted meanwhile with all of its rides.</param>
    private sealed record News(string Type, object Context, int? InitiativeId, string InitiativeName, bool IsUrgent, DateTime Begins);

    public static WaitingNews About(RideEvent item, int userId, bool isUrgent) => new()
    {
        UserId = userId, InitiativeId = item.Ride.InitiativeId, RideId = item.Ride.RideId, EventJson = JsonSerializer.Serialize(item, JsonOptions),
        IsUrgent = isUrgent, CreatedAtUtc = DateTime.UtcNow
    };

    /// <summary>
    /// The disposition has entered a driver itself. Then nobody has taken these rides any more, not even who had done so before
    /// (F18). That holds for everybody who was told, whatever else they want to hear of.
    /// </summary>
    public static async Task ForgetWhoHasTakenAsync(AppDbContext db, IReadOnlyCollection<int?> rideIds)
    {
        // First looked for, so that nothing else is locked. Quotation marks within a text are escaped.
        var ids = await db.WaitingNews.Where(row => rideIds.Contains(row.RideId) && row.EventJson!.Contains("\"Type\":\"" + RideEvents.Taken + "\""))
            .Select(row => row.Id).ToListAsync();
        if (ids.Count > 0)
            await db.WaitingNews.Where(row => ids.Contains(row.Id)).ExecuteDeleteAsync();
    }

    public static string ToldTo(IEnumerable<Benutzer> users) => string.Join(',', users.Select(user => user.Id));

    /// <summary>For everybody whose oldest news has waited long enough, and for what is urgent but could not be sent at once.</summary>
    public async Task SendDueAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        List<int?> due;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var oldest = nowUtc - Interval;
            due = await scope.ServiceProvider.GetRequiredService<AppDbContext>().WaitingNews.AcrossInitiatives()
                .Where(item => item.IsUrgent || item.CreatedAtUtc <= oldest).Select(item => item.UserId).Distinct().ToListAsync(ct);
        }

        foreach (var userId in due.Where(userId => !pausedUntil.TryGetValue(userId ?? 0, out var until) || until <= nowUtc))
            await SendQuietlyAsync(userId, nowUtc, ct);
    }

    /// <summary>Right after an urgent event. If it fails, <see cref="SendDueAsync"/> tries it again.</summary>
    public async Task SendUrgentAsync(IEnumerable<int> userIds)
    {
        foreach (var userId in userIds)
            await SendQuietlyAsync(userId, DateTime.UtcNow, CancellationToken.None);
    }

    // One person does not stop the others.
    private async Task SendQuietlyAsync(int? userId, DateTime nowUtc, CancellationToken ct)
    {
        try
        {
            await SendAsync(userId, nowUtc, ct);
            pausedUntil.TryRemove(userId ?? 0, out _);
        }
        catch (Exception exception) when (!ct.IsCancellationRequested)
        {
            pausedUntil[userId ?? 0] = nowUtc + PauseAfterFailure;
            logger.LogError(exception, "Konto {UserId}: Die vorgemerkten Meldungen konnten nicht verschickt werden. Sie bleiben vorgemerkt.", userId);
        }
    }

    private async Task SendAsync(int? userId, DateTime nowUtc, CancellationToken ct)
    {
        // What a failed attempt leaves in the database context must not get into the next one.
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<AppDbContext>();
        // The administration plans for all initiatives.
        await db.AcrossInitiativesAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var rows = await LockAsync(db, userId, ct);
            // Before looking for the moment of their last change: what is stored in between is then neither in here nor told twice.
            var settings = await services.GetRequiredService<SystemSettingsService>().GetAsync(ct);
            var rideIds = rows.Where(row => row.RideId is not null).Select(row => row.RideId!.Value).Distinct().ToList();
            var rides = await FahrtenEndpoints.CurrentFactsAsync(db.Fahrten.Where(ride => rideIds.Contains(ride.Id)), settings.DefaultRideDurationMinutes, ct);
            var changed = nowUtc - PauseAfterChange;
            var isDue = rows.Any(row => row.CreatedAtUtc <= nowUtc - Interval)
                && !await db.Fahrten.AnyAsync(ride => rideIds.Contains(ride.Id) && ride.GeaendertAm > changed, ct);
            if (!isDue)
                rows = OnlyUrgent(rows);
            if (rows.Count == 0)
                return;

            var user = userId is null ? null : await db.Benutzer.AsNoTracking().Include(item => item.Fahrer)
                .Include(item => item.BenutzerRollen).ThenInclude(role => role.Rolle).FirstOrDefaultAsync(item => item.Id == userId, ct);

            // Somebody has to look for a driver or answer the request, also if this person is not responsible any more.
            var left = rows.Where(row => row.ToldTo is not null && (user is null || !MailRecipients.PlansFor(user, row.InitiativeId))).ToList();
            await HandOverAsync(db, services.GetRequiredService<MailRecipients>(), rows, left, ct);

            if (user is not null)
                await PrepareMailsAsync(services, user, await FindNewsAsync(services, user, [.. rows.Except(left)], rides, settings, ct), ct);

            var ids = rows.Select(row => row.Id).ToList();
            await db.WaitingNews.Where(row => ids.Contains(row.Id)).ExecuteDeleteAsync(ct);
            await transaction.CommitAsync(ct);
        });
    }

    private static async Task<List<WaitingNews>> LockAsync(AppDbContext db, int? userId, CancellationToken ct)
    {
        var locked = (await db.Database.SqlQuery<long>($"SELECT Id FROM WaitingNews WHERE UserId <=> {userId} FOR UPDATE SKIP LOCKED").ToListAsync(ct)).ToHashSet();
        // As it happened. What was handed over is stored later than what came after it.
        var rows = await db.WaitingNews.AsNoTracking().Where(row => row.UserId == userId).OrderBy(row => row.CreatedAtUtc).ThenBy(row => row.Id).ToListAsync(ct);
        // Somebody else is at it. What they leave is taken by the next run.
        return rows.All(row => locked.Contains(row.Id)) ? rows : [];
    }

    // But everything about these rides: a later mail must not say something else about the same one.
    private static List<WaitingNews> OnlyUrgent(List<WaitingNews> rows)
    {
        var urgent = rows.Where(row => row.IsUrgent).Select(row => (row.RideId, row.RentalRequestId)).ToHashSet();
        return [.. rows.Where(row => urgent.Contains((row.RideId, row.RentalRequestId)))];
    }

    /// <summary>To those who are responsible now, if nobody is left of those who were told.</summary>
    private static async Task HandOverAsync(AppDbContext db, MailRecipients recipients, List<WaitingNews> rows, List<WaitingNews> left, CancellationToken ct)
    {
        var taken = rows.Select(row => row.Id).ToList();
        foreach (var row in left)
        {
            // Those who are responsible now. An administrator is not one of them as long as there is a disposition.
            var told = row.ToldTo!.Split(',').Select(int.Parse).Where(id => id != row.UserId).ToHashSet();
            var planners = await recipients.PlannersAsync(row.InitiativeId);
            if (planners.Any(planner => told.Contains(planner.Id)) || await IsWaitingForOthersAsync(row))
                continue;

            db.WaitingNews.AddRange(planners.Select(planner => new WaitingNews
            {
                UserId = planner.Id, InitiativeId = row.InitiativeId, RideId = row.RideId, RentalRequestId = row.RentalRequestId, EventJson = row.EventJson,
                IsUrgent = row.IsUrgent, ToldTo = ToldTo(planners), CreatedAtUtc = row.CreatedAtUtc
            }));
        }

        await db.SaveChangesAsync(ct);

        // The last of them passes it on, so it is not passed on twice. Two at the same time wait for each other here.
        async Task<bool> IsWaitingForOthersAsync(WaitingNews row)
        {
            var ids = await db.WaitingNews.AsNoTracking()
                .Where(item => item.RideId == row.RideId && item.RentalRequestId == row.RentalRequestId && item.EventJson == row.EventJson
                    && item.ToldTo != null && !taken.Contains(item.Id))
                .OrderBy(item => item.Id).Select(item => item.Id).ToListAsync(ct);
            foreach (var id in ids)
            {
                if ((await db.Database.SqlQuery<long>($"SELECT Id FROM WaitingNews WHERE Id = {id} FOR UPDATE").ToListAsync(ct)).Count > 0)
                    return true;
            }

            return false;
        }
    }

    private Dictionary<long, RideEvent> Read(List<WaitingNews> rows)
    {
        var events = new Dictionary<long, RideEvent>();
        foreach (var row in rows.Where(row => row.RideId is not null))
        {
            try
            {
                events[row.Id] = JsonSerializer.Deserialize<RideEvent>(row.EventJson!, JsonOptions)!;
            }
            catch (JsonException exception)
            {
                // It will never become readable and would keep back everything else for this person.
                logger.LogError(exception, "Fahrt {RideId}: Eine vorgemerkte Meldung ist nicht lesbar und entfällt.", row.RideId);
            }
        }

        return events;
    }

    private async Task<List<News>> FindNewsAsync(
        IServiceProvider services, Benutzer user, List<WaitingNews> rows, List<RideFacts> rides, SystemSettings settings, CancellationToken ct)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var recipients = services.GetRequiredService<MailRecipients>();
        var now = RideTimes.LocalNow();
        var news = new List<News>();
        // Asked for the events, so that a new ride that is not wanted any more does not swallow its change, and for what they become.
        bool IsWanted(string type) => MailSelection.IsSwitchedOn(settings, type) && MailSelection.IsWanted(user.AbgewaehlteMails, type);

        var events = Read(rows);
        var active = new Dictionary<int, bool>();
        var settled = new List<RideEvent>();
        foreach (var ride in rows.Where(row => events.TryGetValue(row.Id, out var item) && IsWanted(item.Type)).GroupBy(row => row.RideId!.Value))
        {
            var current = rides.FirstOrDefault(item => item.RideId == ride.Key);
            if (current?.DriverId is int driver && !active.ContainsKey(driver))
                active[driver] = (await recipients.ActiveDriverAsync(driver, current.InitiativeId)).Count > 0;
            var hasActiveDriver = current?.DriverId is int entered && active[entered];
            settled.AddRange(RideEvents.Settle([.. ride.Select(row => events[row.Id])], current, hasActiveDriver, now)
                .Where(item => IsWanted(item.Type) && MayKnow(user, item)));
        }

        var requestIds = rows.Where(row => row.RentalRequestId is not null).Select(row => row.RentalRequestId!.Value).Distinct().ToList();
        var requests = !IsWanted(RentalRequestReceived) ? [] : await db.Mietanfragen.AsNoTracking().Include(request => request.Fahrzeug)
            .Where(request => requestIds.Contains(request.Id) && request.Status == MietanfrageStatus.Offen).ToListAsync(ct);

        var initiatives = settled.Select(item => item.Ride.InitiativeId).Concat(requests.Select(request => request.InitiativeId)).Distinct().ToList();
        var names = await db.Initiativen.AsNoTracking().Where(item => initiatives.Contains(item.Id)).ToDictionaryAsync(item => item.Id, item => item.Name, ct);
        (int? Id, string Name) InitiativeOf(int id) => names.TryGetValue(id, out var name) ? (id, name) : (null, "Bürgerbus");
        var takenBy = settled.Where(item => item.Type == RideEvents.Taken).Select(item => item.Ride.DriverId!.Value).Distinct().ToList();
        var drivers = takenBy.Count == 0 ? [] : await FahrtenEndpoints.DriverNamesAsync(db, takenBy, ct);
        foreach (var group in RideEvents.GroupsOf(settled))
        {
            var type = group[0].Type;
            var (id, name) = InitiativeOf(group[0].Ride.InitiativeId);
            var isUrgent = MailUrgency.IsUrgent(type, group.Any(item => RideEvents.IsAtShortNotice(item.Ride, now)));
            news.Add(new News(type, ContextOf(user, group, name, drivers), id, name, isUrgent, group[0].Ride.Start));
        }

        foreach (var request in requests)
        {
            var (id, name) = InitiativeOf(request.InitiativeId);
            var vehicle = request.Fahrzeug is null ? "nicht mehr vorhanden" : FahrtenEndpoints.VehicleName(request.Fahrzeug);
            var context = new RentalRequestReceivedTemplateContext(user.Nutzername, vehicle, RideConflictService.Period(request.Von, request.Bis),
                request.Personenzahl.ToString(), name);
            news.Add(new News(RentalRequestReceived, context, id, name, MailUrgency.IsUrgent(RentalRequestReceived, RideEvents.BeginsSoon(request.Von, now)), request.Von));
        }

        return [.. news.OrderBy(item => Array.IndexOf(Order, item.Type)).ThenBy(item => item.Begins)];
    }

    // Whoever is no longer in a ride has to hear it, also if they are not a driver or not in this initiative any more: they
    // may only leave after they have been taken out of their rides. That mail names nothing but the date.
    private static bool MayKnow(Benutzer user, RideEvent item) => item.Type switch
    {
        RideEvents.Reopened or RideEvents.Taken => MailRecipients.PlansFor(user, item.Ride.InitiativeId),
        RideEvents.Cancelled or RideEvents.DriverRemoved => user.Aktiv,
        _ => user.Aktiv && user.InitiativeId == item.Ride.InitiativeId && user.Fahrer is { Aktiv: true } driver && driver.Id == item.DriverId
    };

    private static object ContextOf(Benutzer user, IReadOnlyList<RideEvent> group, string initiativeName, Dictionary<int, string> drivers)
    {
        var rides = group.Select(item => item.Ride).ToList();
        var (name, days, time, text) = (user.Nutzername ?? user.Vorname ?? "", RideEvents.DaysOf(rides), rides[0].Start.ToString("HH:mm"), group[0].Text);
        var destination = string.IsNullOrWhiteSpace(rides[0].Destination) ? "nicht angegeben" : rides[0].Destination;
        return group[0].Type switch
        {
            RideEvents.DriverAssigned => new DriverAssignmentTemplateContext(name, days, time, destination, initiativeName),
            RideEvents.SelfRegistered => new SelfRegistrationTemplateContext(name, days, time, destination, initiativeName),
            RideEvents.Updated => new TripUpdatedTemplateContext(name, days, time, destination, initiativeName, text),
            RideEvents.ChangedAtShortNotice => new TripChangedShortNoticeTemplateContext(name, days, time, initiativeName, text),
            RideEvents.Reopened => new TripReopenedTemplateContext(name, days, RideEvents.ListOf(rides), initiativeName, text),
            RideEvents.Taken => new RideTakenTemplateContext(name, drivers.GetValueOrDefault(rides[0].DriverId!.Value, "Ein Fahrer"), days, RideEvents.ListOf(rides), initiativeName, text),
            RideEvents.Cancelled or RideEvents.DriverRemoved => new TripEndedForDriverTemplateContext(name, days, RideEvents.ListOf(rides), initiativeName),
            var type => throw new InvalidOperationException($"Unbekannte Meldung {type}.")
        };
    }

    /// <summary>What is urgent gets a mail of its own, with a subject that says what it is about. The same goes for a single one.</summary>
    private static async Task PrepareMailsAsync(IServiceProvider services, Benutzer user, List<News> news, CancellationToken ct)
    {
        var (outbox, templates) = (services.GetRequiredService<EmailOutboxService>(), services.GetRequiredService<EmailTemplateService>());
        var single = news.Where(item => item.IsUrgent).ToList();
        var others = news.Where(item => !item.IsUrgent).ToList();
        if (others.Count == 1)
            single.Add(others[0]);

        foreach (var item in single)
            await outbox.EnqueueAsync(item.Type, await templates.RenderAsync(item.Type, item.Context, ct), user, item.InitiativeId, item.IsUrgent, ct);

        if (others.Count < 2)
            return;

        // The administration can get news of several initiatives.
        var initiatives = others.Select(item => item.InitiativeId).Distinct().ToList();
        var parts = new List<string>();
        foreach (var item in others)
            parts.Add(await templates.RenderPartAsync(item.Type, item.Context, initiatives.Count == 1 ? null : item.InitiativeName, ct));

        var bundle = new NewsBundleTemplateContext(user.Nutzername ?? user.Vorname ?? "", others.Count.ToString(), string.Join("\n\n", parts));
        await outbox.EnqueueAsync(EmailTemplateService.NewsBundle, await templates.RenderAsync(EmailTemplateService.NewsBundle, bundle, ct), user,
            initiatives.Count == 1 ? initiatives[0] : null, isUrgent: false, ct);
    }
}
