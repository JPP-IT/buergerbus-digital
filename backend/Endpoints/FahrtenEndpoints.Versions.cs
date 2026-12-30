using BuergerbusAPI.Data;
using BuergerbusAPI.Mappers;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Linq.Expressions;

namespace BuergerbusAPI.Endpoints;

// Several people at work (F13), see docs/api-structure.md. Every change of a ride names the version it is based on.
// It is compared while the ride is locked, so of two changes based on the same version only the first one is saved.
public static partial class FahrtenEndpoints
{
    private const string ChangedKey = "inzwischenGeaendert";
    private const string ChangedByYouKey = "vonDir";
    private const int MaxNamedDates = 10;

    private static IResult VersionMissing() => Results.Problem(
        detail: "Bitte lade die Seite neu und versuche es noch einmal.",
        statusCode: StatusCodes.Status428PreconditionRequired,
        title: "Stand der Fahrt fehlt");

    // The same answer for everybody, so it says neither who changed the ride nor what.
    private static IResult ChangedMeanwhile(string detail, bool byYou = false) => Results.Problem(
        detail: detail,
        statusCode: StatusCodes.Status409Conflict,
        title: "Fahrt inzwischen geändert",
        extensions: new Dictionary<string, object?> { [ChangedKey] = true, [ChangedByYouKey] = byYou });

    // After the access has been checked and before anything else, so an older form is not refused for another reason.
    private static IResult? RefuseOutdated(HttpContext httpContext, Fahrten ride, string? version)
    {
        if (RideVersion.Parse(version) is not { } seen)
            return VersionMissing();

        if (seen.Ride == ride.Version)
            return null;

        // Nothing but the own last change is missing, for example because its answer got lost on the way.
        if (seen.Ride == ride.Version - 1 && ride.GeaendertAm is { } changedAt && ride.GeaendertVonUserId is int userId
            && userId == AuthUtils.GetUserId(httpContext.User))
        {
            var time = RideTimes.ToLocal(changedAt);
            return ChangedMeanwhile($"Du hast diese Fahrt am {time:dd.MM.yyyy} um {time:HH\\:mm} Uhr selbst geändert. Vielleicht ist deine Änderung schon gespeichert. Bitte prüfe den aktuellen Stand.", byYou: true);
        }

        return ChangedMeanwhile("Diese Fahrt wurde inzwischen geändert. Bitte prüfe den aktuellen Stand und versuche es dann noch einmal.");
    }

    // A check mark leaves the version as it is, so drivers do not disturb an open form. Only a change that takes one
    // away has to know about it.
    private static IResult? RefuseUnseenCheckMarks(Fahrten ride, string? version)
        => RideVersion.Parse(version) is not { CheckMarks: int seen }
            ? VersionMissing()
            : seen == ride.HakenStand ? null : ChangedMeanwhile("In dieser Fahrt wurden inzwischen Fahrgäste abgehakt. Bitte prüfe den aktuellen Stand und versuche es dann noch einmal.");

    // The same for the other dates that a change of the series concerns.
    private static IResult? RefuseOutdatedDates(IEnumerable<Fahrten> dates, string? version)
    {
        if (RideVersion.Parse(version) is not { Series: int seen })
            return VersionMissing();

        // All of them: whoever loads the ride again has seen the changes of every date for the server.
        var changed = dates.Where(ride => ride.SerieStand > seen).Select(ride => ride.Datum).Order().Select(date => $"{date:dd.MM.yyyy}").ToList();
        if (changed.Count == 0)
            return null;

        if (changed.Count > MaxNamedDates + 1)
            changed = [.. changed.Take(MaxNamedDates), $"{changed.Count - MaxNamedDates} weitere"];

        var named = changed.Count == 1
            ? $"Der Termin am {changed[0]} wurde"
            : $"Die Termine am {string.Join(", ", changed.SkipLast(1))} und {changed[^1]} wurden";
        return ChangedMeanwhile($"{named} inzwischen geändert. Bitte prüfe den aktuellen Stand und versuche es dann noch einmal.");
    }

    // Removed, replaced by somebody else, back to a draft, or no longer completed.
    private static bool LosesCheckMark(Fahrten ride, RideState before)
        => before.Abgehakt.Count > 0 && (!before.Abgehakt.IsSubsetOf(CheckMarksOf(ride))
            || (IsDraft(ride.Status) && !IsDraft(before.Fahrt.Status))
            || (IsCompleted(before.Fahrt.Status) && !IsCompleted(ride.Status)));

    private static bool IsCompleted(string? status)
        => string.Equals(status, "Abgeschlossen", StringComparison.OrdinalIgnoreCase)
           || string.Equals(status, "Completed", StringComparison.OrdinalIgnoreCase);

    // Counts a change of rides that are locked. The series is locked last, in the order of the ids, and remembers
    // that one of its dates has changed.
    private static async Task CountChangeAsync(AppDbContext db, int? userId, IReadOnlyCollection<Fahrten> rides)
    {
        // Whole seconds, so that the answer has the same moment as the database.
        var now = DateTime.UtcNow;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
        foreach (var ride in rides)
        {
            ride.Version++;
            ride.GeaendertAm = now;
            ride.GeaendertVonUserId = userId;
        }

        foreach (var dates in rides.Where(ride => ride.SerieId.HasValue).GroupBy(ride => ride.SerieId!.Value).OrderBy(group => group.Key))
        {
            await db.FahrtSerien.Where(series => series.Id == dates.Key)
                .ExecuteUpdateAsync(setters => setters.SetProperty(series => series.Version, series => series.Version + 1));
            var series = await db.FahrtSerien.SingleAsync(item => item.Id == dates.Key);
            // It may have been loaded before the lock.
            await db.Entry(series).ReloadAsync();
            foreach (var ride in dates)
                ride.SerieStand = series.Version;
        }
    }

    /// <summary>
    /// Begins a transaction for something that changes rides from outside, for example the deletion of a vehicle:
    /// first locks the rides concerned, in the order of their ids, then the vehicle.
    /// </summary>
    internal static async Task LockRidesAsync(AppDbContext db, Expression<Func<Fahrten, bool>> concerned, Func<Task> lockOther)
    {
        while (true)
        {
            await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            var locked = await IdsAsync();
            foreach (var id in locked)
            {
                await RideOccupancyService.LockRideAsync(db, id);
            }

            await lockOther();
            if ((await IdsAsync()).All(locked.Contains))
                return;

            // Another ride has been planned with it meanwhile. Rides are locked first, so from the beginning.
            await db.Database.RollbackTransactionAsync();
        }

        Task<List<int>> IdsAsync() => db.Fahrten.AcrossInitiatives().Where(concerned).Select(ride => ride.Id).Order().ToListAsync();
    }

    /// <summary>
    /// A vehicle, a passenger or a driver, locked by the caller, only moves to another initiative when nothing is planned
    /// with them anymore. Otherwise the new initiative could change rides of the former one.
    /// </summary>
    internal static async Task<IResult?> RefuseMoveAsync(
        AppDbContext db, SystemSettingsService settings, string who, int formerInitiativeId, Expression<Func<Fahrten, bool>> concerned)
    {
        // Completed rides count as well: as long as they are not over, ticking off can be taken back.
        var planned = (await RidesAheadAsync(db.Fahrten.Where(ride => ride.InitiativeId == formerInitiativeId).Where(concerned), settings)).Count;
        return planned switch
        {
            0 => null,
            1 => Results.Conflict($"{who} ist noch für 1 Fahrt der bisherigen Initiative eingeplant. Bitte ändere zuerst diese Fahrt, dann ist der Wechsel der Initiative möglich."),
            _ => Results.Conflict($"{who} ist noch für {planned} Fahrten der bisherigen Initiative eingeplant. Bitte ändere zuerst diese Fahrten, dann ist der Wechsel der Initiative möglich.")
        };
    }

    /// <summary>
    /// A vehicle or a passenger, locked by the caller, is only deleted without a question when no ride is planned with them
    /// anymore. The rides stay without them, so until the planner confirms that, the answer says how many there are.
    /// </summary>
    internal static async Task<IResult?> AskAboutPlannedRidesAsync(
        AppDbContext db, SystemSettingsService settings, string who, string consequence, Expression<Func<Fahrten, bool>> concerned, bool confirmed)
    {
        if (confirmed)
            return null;

        // Also those of another initiative: they lose the vehicle or the passenger as well.
        var planned = (await RidesAheadAsync(db.Fahrten.AcrossInitiatives().Where(concerned), settings)).Where(ride => !IsCompleted(ride.Status)).ToList();
        if (planned.Count == 0)
            return null;

        var rentals = planned.Count(ride => IsRentalRide(ride.Fahrttyp));
        var rides = planned.Count - rentals;
        var counted = string.Join(" und ", new[]
        {
            rides == 0 ? null : rides == 1 ? "1 Fahrt" : $"{rides} Fahrten",
            rentals == 0 ? null : rentals == 1 ? "1 Vermietung" : $"{rentals} Vermietungen"
        }.OfType<string>());
        return Results.Problem(
            detail: $"{who} ist noch für {counted} eingeplant. {consequence}{(rentals == 0 ? "" : " Mieter bekommen keine Mail, bitte gib ihnen Bescheid.")}",
            statusCode: StatusCodes.Status409Conflict,
            title: "Noch eingeplant",
            extensions: new Dictionary<string, object?> { [PlannedRidesKey] = planned.Count });
    }

    private const string PlannedRidesKey = "geplanteFahrten";

    // Neither over nor cancelled.
    private static async Task<List<Fahrten>> RidesAheadAsync(IQueryable<Fahrten> rides, SystemSettingsService settings)
    {
        var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
        // Ride times in the database are local clock times from the planning form.
        var localNow = RideTimes.LocalNow();
        // A ride without an end can last until the day after its date, see RideTimeValidationService.
        var earliestOpenDate = localNow.Date.AddDays(-3);
        var candidates = await rides.AsNoTracking()
            .Include(ride => ride.Teilnehmer).ThenInclude(passenger => passenger.Teilstrecken)
            .Where(ride => ride.Endzeit > localNow
                || ((ride.Endzeit == null || ride.Endzeit <= ride.Startzeit) && (ride.DatumBis ?? ride.Datum) >= earliestOpenDate))
            .ToListAsync();
        return [.. candidates.Where(ride => IsAhead(ride, defaultDuration, localNow))];
    }

    private static bool IsAhead(Fahrten ride, int defaultDurationMinutes, DateTime localNow)
        => !IsCancelledRideStatus(ride.Status) && EndOf(ride, defaultDurationMinutes) > localNow;

    // From when on a stored ride is over.
    private static DateTime EndOf(Fahrten ride, int defaultDurationMinutes)
    {
        // Older rides can have an end before the start. It counts as missing, as in the occupancy of the vehicles.
        var hasEnd = ride.Endzeit > ride.Startzeit;
        var end = FahrtenMapper.PlannedEnd(hasEnd ? ride
            : new Fahrten { Fahrttyp = ride.Fahrttyp, Startzeit = ride.Startzeit, DatumBis = ride.DatumBis, Teilnehmer = ride.Teilnehmer }, defaultDurationMinutes);
        // A draft without a time is stored with the beginning of its day. It counts until the end of the day.
        var endOfDay = RideTimes.EndOfDay(ride.DatumBis ?? ride.Datum);
        return end is null || (IsDraft(ride.Status) && !hasEnd && end < endOfDay) ? endOfDay : end.Value;
    }

    /// <summary>
    /// A vehicle, locked by the caller, only moves to another initiative when nobody waits for an answer about it (F16).
    /// The request stays in the former initiative, which could not accept it for this vehicle anymore. That applies to a
    /// period that is over as well, because the disposition can choose another one.
    /// </summary>
    internal static async Task<IResult?> RefuseMoveWithOpenRequestsAsync(AppDbContext db, int formerInitiativeId, int vehicleId)
    {
        var open = await db.Mietanfragen.CountAsync(request => request.FahrzeugId == vehicleId
            && request.InitiativeId == formerInitiativeId && request.Status == MietanfrageStatus.Offen);
        return open == 0 ? null : Results.Conflict(
            $"Für das Fahrzeug gibt es in der bisherigen Initiative noch {(open == 1 ? "1 offene Mietanfrage" : $"{open} offene Mietanfragen")}. Bitte entscheide zuerst darüber, dann ist der Wechsel der Initiative möglich.");
    }
}
