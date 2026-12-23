namespace BuergerbusAPI.Services;

public enum RidePhase { Draft, Planned, Completed, Cancelled }

/// <summary>
/// What the messages need to know of a ride at one moment. Times are wall-clock times, see <see cref="RideTimes"/>.
/// Of the passengers only the destination is in here: in a standard ride it is the address one of them goes to. It only
/// belongs into the mails that have always had it, those about a new ride and a change of the driver's own ride.
/// </summary>
public sealed record RideFacts(
    int RideId, int InitiativeId, RidePhase Phase, string Status, int? DriverId,
    DateTime Date, DateTime Start, DateTime? End, DateTime PlannedEnd,
    string Destination, string RideType, bool IsRental, int? VehicleId)
{
    // Drivers do not see drafts, and nobody drives a cancelled ride.
    public int? DriverWhoKnows => Phase is RidePhase.Planned or RidePhase.Completed ? DriverId : null;

    public bool IsAhead(DateTime now) => Phase == RidePhase.Planned && PlannedEnd > now;

    // The guest drives a rental, so nobody looks for a driver there, not even if one was entered.
    public bool NeedsADriver(DateTime now) => IsAhead(now) && !IsRental;
}

/// <param name="DriverId">The driver who is told. Without one it is the disposition of the initiative.</param>
/// <param name="Text">What has changed, or why the ride needs a driver again.</param>
public sealed record RideEvent(string Type, RideFacts Ride, int? DriverId, string Text = "");

/// <summary>Which change of a ride is worth a message, and to whom (F12.2).</summary>
public static class RideEvents
{
    public const string DriverAssigned = "TripDriverAssigned";
    public const string Updated = "TripUpdated";
    public const string ChangedAtShortNotice = "TripChangedShortNotice";
    public const string Cancelled = "TripCancelled";
    public const string DriverRemoved = "TripDriverRemoved";
    public const string Reopened = "TripReopened";

    /// <summary>Two days always include the whole of tomorrow, however early it is today.</summary>
    public static readonly TimeSpan ShortNotice = TimeSpan.FromHours(48);

    /// <param name="before">Nothing if the ride is new.</param>
    /// <param name="after">Nothing if the ride is deleted.</param>
    /// <param name="furtherChanges">Changes that only matter shortly before the ride, such as another passenger.</param>
    /// <param name="actingDriverId">The driver who makes the change themselves and knows about it.</param>
    /// <param name="reason">Why the driver is no longer in the ride. It is told to the disposition.</param>
    public static IEnumerable<RideEvent> Between(
        RideFacts? before, RideFacts? after, IReadOnlyCollection<string> furtherChanges, DateTime now, int? actingDriverId, string reason)
    {
        var former = before?.DriverWhoKnows;
        var current = after?.DriverWhoKnows;

        if (current is int driver && former != driver)
        {
            yield return new RideEvent(DriverAssigned, after!, driver);
        }
        else if (current is int same)
        {
            var changes = ChangesOf(before!, after!);
            var isShort = same != actingDriverId && (IsAtShortNotice(before!, now) || IsAtShortNotice(after!, now));
            if (isShort && changes.Count + furtherChanges.Count > 0)
                yield return new RideEvent(ChangedAtShortNotice, after!, same, string.Join("\n", changes.Concat(furtherChanges)));
            else if (changes.Count > 0)
                yield return new RideEvent(Updated, after!, same, string.Join("\n", changes));
        }

        if (former is not int gone || current == gone)
            yield break;

        // The former driver knows the ride as it was before. One that is over needs nobody any more.
        var goesOn = after?.Phase is RidePhase.Planned or RidePhase.Completed;
        if (before!.IsAhead(now) && gone != actingDriverId)
            yield return new RideEvent(goesOn ? DriverRemoved : Cancelled, before, gone);

        if (goesOn && current is null && after!.NeedsADriver(now))
            yield return new RideEvent(Reopened, after, null, reason);
    }

    public static bool IsAtShortNotice(RideFacts ride, DateTime now)
        => ride.IsAhead(now) && BeginsSoon(ride.Start, now);

    /// <summary>Also true once it has begun. Whoever can ask about something that is over has to look at its end too.</summary>
    public static bool BeginsSoon(DateTime start, DateTime now) => start <= now + ShortNotice;

    private static List<string> ChangesOf(RideFacts was, RideFacts now)
    {
        var changes = new List<string>();
        if (was.Date != now.Date) changes.Add($"Datum: {was.Date:dd.MM.yyyy} → {now.Date:dd.MM.yyyy}");
        // The times have a date too. If only the day changes, they are still the same for the driver.
        if (was.Start - was.Date.Date != now.Start - now.Date.Date) changes.Add($"Startzeit: {was.Start:HH\\:mm} → {now.Start:HH\\:mm}");
        if (was.End - was.Date.Date != now.End - now.Date.Date) changes.Add("Endzeit wurde geändert");
        if (!string.Equals(was.Destination, now.Destination, StringComparison.OrdinalIgnoreCase)) changes.Add("Ziel wurde geändert");
        if (!string.Equals(was.RideType, now.RideType, StringComparison.OrdinalIgnoreCase)) changes.Add("Fahrtart wurde geändert");
        if (was.VehicleId != now.VehicleId) changes.Add(now.VehicleId is null ? "Fahrzeug wurde entfernt, zurzeit ist keines eingetragen" : "Fahrzeug wurde geändert");
        if (!string.Equals(was.Status, now.Status, StringComparison.OrdinalIgnoreCase)) changes.Add($"Status: {was.Status} → {now.Status}");
        return changes;
    }

    /// <summary>The days of one or more rides for a subject or a sentence. Two rides on one day are one day.</summary>
    public static string DaysOf(IEnumerable<RideFacts> rides)
    {
        var days = rides.Select(ride => ride.Date.Date).Distinct().Order().Select(day => $"{day:dd.MM.yyyy}").ToList();
        return days.Count switch
        {
            1 => days[0],
            <= 3 => $"{string.Join(", ", days.SkipLast(1))} und {days[^1]}",
            _ => $"{days[0]} und {days.Count - 1} weitere Termine bis {days[^1]}"
        };
    }

    /// <summary>One line for each ride. A long series is cut off, all of its dates are in the application.</summary>
    public static string ListOf(IEnumerable<RideFacts> rides)
    {
        const int maxLines = 30;
        var sorted = rides.OrderBy(ride => ride.Start).ThenBy(ride => ride.RideId).ToList();
        var lines = sorted.Take(maxLines).Select(LineOf).ToList();
        if (sorted.Count > maxLines)
            lines.Add($"… und {sorted.Count - maxLines} weitere bis {sorted[^1].Date:dd.MM.yyyy}");
        return string.Join("\n", lines);
    }

    private static string LineOf(RideFacts ride)
        => ride.IsRental
            ? $"Vermietung {RideConflictService.Period(ride.Start, ride.PlannedEnd)}"
            : $"{ride.Start:dd.MM.yyyy}, {ride.Start:HH\\:mm} Uhr";
}
