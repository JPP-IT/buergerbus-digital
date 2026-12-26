using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Endpoints;

// Who is told by mail that a ride has changed (F12.2). RideEvents decides it from the ride before and after, so every way
// to change a ride leads to the same mails. All of this runs after the commit: a mail that fails never undoes a change.
public static partial class FahrtenEndpoints
{
    private const string DriverLeft = "Der bisherige Fahrer hat sich abgemeldet.";
    internal const string DriverDeleted = "Das Konto des bisherigen Fahrers wurde gelöscht.";

    /// <summary>A stored change of a ride. Without a state before it is new, without one after it is deleted.</summary>
    internal sealed record StoredChange(int RideId, RideState? Before, RideState? After);

    private static Task TellAboutAsync(
        HttpContext httpContext, Fahrten ride, RideState? before, string reason = RideEvents.DriverTakenOut, bool alsoIfOver = false,
        IReadOnlyCollection<RideOverlapDto>? takenDespite = null)
        => TellAboutAsync(httpContext, [new StoredChange(ride.Id, before, StateOf(ride))], reason, alsoIfOver, takenDespite);

    /// <param name="alsoIfOver">
    /// Entering or changing a past ride in the form has always sent its mail. Everything else is only told about rides that
    /// were or are still ahead: a vehicle that is deleted can have years of rides.
    /// </param>
    /// <param name="takenDespite">Only if the new driver has entered themselves (F18): what they had to confirm for it, or an empty list.</param>
    internal static async Task TellAboutAsync(
        HttpContext httpContext, IReadOnlyCollection<StoredChange> changes, string reason = RideEvents.DriverTakenOut, bool alsoIfOver = false,
        IReadOnlyCollection<RideOverlapDto>? takenDespite = null)
    {
        // Without a driver before and after there is nobody to tell.
        var concerned = changes.Where(change => change.Before?.Fahrt.FahrerId is not null || change.After?.Fahrt.FahrerId is not null).ToList();
        if (concerned.Count == 0)
            return;

        await SendQuietlyAsync(httpContext, $"Fahrt {concerned[0].RideId}", async (db, defaultDuration, userId) =>
        {
            var now = RideTimes.LocalNow();
            var actingDriverId = await ResolveFahrerIdAsync(db, userId);
            return [.. concerned.SelectMany(change =>
            {
                var before = change.Before is null ? null : MessageFactsOf(change.RideId, change.Before, defaultDuration);
                var after = change.After is null ? null : MessageFactsOf(change.RideId, change.After, defaultDuration);
                // Without its last open passenger a ride is completed. Its driver may be on the way to them.
                return alsoIfOver || before?.IsAhead(now) == true || after?.IsAhead(now) == true
                    ? RideEvents.Between(before, after, FurtherChangesOf(change), now, actingDriverId, reason)
                    : [];
            }).SelectMany(item => takenDespite is not null && item.Type == RideEvents.DriverAssigned
                ? RideEvents.BySelfRegistration(item, RideConflictService.NoteForDisposition(takenDespite), now) : [item])];
        }, isAboutAnAccount: reason == DriverDeleted);
    }

    /// <summary>
    /// A blocked account or driver profile stays in its rides. Nobody else would notice that they need another driver.
    /// </summary>
    internal static Task TellDriverIsBlockedAsync(HttpContext httpContext, int driverId)
        => SendQuietlyAsync(httpContext, $"Fahrer {driverId}", async (db, defaultDuration, _) =>
        {
            var now = RideTimes.LocalNow();
            // A ride can last past midnight. RideFacts knows the exact end.
            var yesterday = now.Date.AddDays(-1);
            var rides = await CurrentFactsAsync(db.Fahrten.AcrossInitiatives()
                .Where(ride => ride.FahrerId == driverId && (ride.DatumBis ?? ride.Datum) >= yesterday), defaultDuration);
            return [.. rides.Where(ride => ride.NeedsADriver(now)).Select(ride => new RideEvent(RideEvents.Reopened, ride, null, RideEvents.DriverBlocked))];
        }, isAboutAnAccount: true);

    /// <summary>The rides as they are stored now.</summary>
    internal static async Task<List<RideFacts>> CurrentFactsAsync(IQueryable<Fahrten> rides, int defaultDuration, CancellationToken ct = default)
        => [.. (await rides.AsNoTracking().Include(ride => ride.Teilnehmer).ThenInclude(passenger => passenger.Teilstrecken).ToListAsync(ct))
            .Select(ride => MessageFactsOf(ride.Id, StateOf(ride), defaultDuration))];

    /// <summary>With services of its own: what the request has loaded or failed to save has nothing to do with the mails.</summary>
    /// <param name="isAboutAnAccount">Whoever changes an account does not see which rides that concerns, so they are told too.</param>
    private static async Task SendQuietlyAsync(
        HttpContext httpContext, string concerned, Func<AppDbContext, int, int?, Task<List<RideEvent>>> find, bool isAboutAnAccount)
    {
        try
        {
            await using var scope = httpContext.RequestServices.CreateAsyncScope();
            var defaultDuration = (await scope.ServiceProvider.GetRequiredService<SystemSettingsService>().GetAsync()).DefaultRideDurationMinutes;
            var userId = AuthUtils.GetUserId(httpContext.User);
            var events = await find(scope.ServiceProvider.GetRequiredService<AppDbContext>(), defaultDuration, userId);
            if (events.Count > 0)
                await scope.ServiceProvider.GetRequiredService<TripEmailNotificationService>().SendRideEventsAsync(events, isAboutAnAccount ? null : userId);
        }
        catch (Exception exception)
        {
            LogFailedMail(httpContext, exception, concerned);
        }
    }

    private static RideFacts MessageFactsOf(int rideId, RideState state, int defaultDuration)
    {
        var ride = state.Fahrt;
        var phase = IsDraft(ride.Status) ? RidePhase.Draft
            : IsCancelledRideStatus(ride.Status) ? RidePhase.Cancelled
            : IsCompleted(ride.Status) ? RidePhase.Completed
            : RidePhase.Planned;
        // An older ride can have an end before its start. It counts as missing, as everywhere.
        var statedEnd = ride.Endzeit > ride.Startzeit ? ride.Endzeit : null;
        // A draft can be without a departure, and nobody is told about it anyway.
        var end = phase == RidePhase.Draft ? ride.Datum
            : IsRentalRide(ride.Fahrttyp) ? statedEnd ?? RideTimes.EndOfDay(ride.DatumBis ?? ride.Startzeit)
            : RideTimes.PlannedEnd(ride.Startzeit, statedEnd, state.Teilnehmer.SelectMany(RideLegTimes.Of), defaultDuration);
        return new RideFacts(rideId, ride.InitiativeId!.Value, phase, ride.Status ?? "nicht angegeben", ride.FahrerId, ride.Datum, ride.Startzeit,
            ride.Endzeit, end, ride.Zielort ?? string.Empty, ride.Fahrttyp ?? string.Empty, IsRentalRide(ride.Fahrttyp), ride.FahrzeugId);
    }

    /// <summary>
    /// What else is different, for a mail shortly before the ride: of passengers only how many and which details, never who
    /// or what. The names of the details are those of the ride's history. RideEvents names the changes of the ride itself.
    /// </summary>
    private static List<string> FurtherChangesOf(StoredChange change)
    {
        if (change is not { Before: { } before, After: { } after })
            return [];

        var fields = ChangesOf(before, after, new Dictionary<int, string>()).Select(item => item.Feld).ToList();
        var lines = new List<string>();
        void Line(string field, string text)
        {
            if (fields.Contains(field)) lines.Add(text);
        }

        void People(string field, string one, string several)
        {
            var count = fields.Count(item => item == field);
            if (count > 0) lines.Add(count == 1 ? $"1 Fahrgast {one}" : $"{count} Fahrgäste {several}");
        }

        Line("Fahrzeugtour", "Fahrzeugtour wurde geändert");
        Line("Titel", "Titel wurde geändert");
        Line("Bemerkungen", "Bemerkungen wurden geändert");
        People("Fahrgast hinzugefügt", "ist dazugekommen", "sind dazugekommen");
        People("Fahrgast entfernt", "fährt nicht mehr mit", "fahren nicht mehr mit");
        People(PassengerReplaced, "wurde ersetzt", "wurden ersetzt");
        var details = fields.Where(DetailsForTheDriver.Contains).Distinct().ToList();
        if (details.Count > 0) lines.Add($"Angaben zu Fahrgästen wurden geändert: {string.Join(", ", details)}");
        Line("Reihenfolge", "Reihenfolge der Fahrgäste wurde geändert");
        return lines;
    }

    // Not the home address and the link to the master data, which make no difference on the way.
    private static readonly HashSet<string> DetailsForTheDriver =
    [
        "Name", "Telefon", "Abholort", "Ziel", "Abholung", "Termin/Ankunft", "Ausstieg", "Begleitperson", "Hinweise für die Fahrt",
        "Rückfahrt", "Abholort Rückfahrt", "Ziel Rückfahrt", "Abholung Rückfahrt", "Ankunft Rückfahrt"
    ];
}
