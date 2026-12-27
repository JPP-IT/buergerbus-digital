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
/// <param name="Text">What has changed, why the ride needs a driver again, or what the driver had to confirm to take it.</param>
/// <param name="Before">The ride as its driver knew it, unless it is new for them.</param>
/// <param name="Further">The part of the text that <see cref="RideFacts"/> does not know, such as another passenger.</param>
public sealed record RideEvent(string Type, RideFacts Ride, int? DriverId, string Text = "", RideFacts? Before = null, string Further = "");

/// <summary>Which change of a ride is worth a message, and to whom (F12.2).</summary>
public static class RideEvents
{
    public const string DriverAssigned = "TripDriverAssigned";
    public const string SelfRegistered = "TripSelfRegistered";
    public const string Updated = "TripUpdated";
    public const string ChangedAtShortNotice = "TripChangedShortNotice";
    public const string Cancelled = "TripCancelled";
    public const string DriverRemoved = "TripDriverRemoved";
    public const string Reopened = "TripReopened";
    public const string Taken = "RideTaken";

    // Why a ride needs a driver again.
    public const string DriverTakenOut = "Der bisherige Fahrer wurde ausgetragen.";
    public const string DriverBlocked = "Der eingetragene Fahrer ist nicht mehr als Fahrer aktiv, steht aber noch in der Planung.";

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
                yield return new RideEvent(ChangedAtShortNotice, after!, same, string.Join("\n", changes.Concat(furtherChanges)), before, string.Join("\n", furtherChanges));
            else if (changes.Count > 0)
                yield return new RideEvent(Updated, after!, same, string.Join("\n", changes), before);
        }

        if (former is not int gone || current == gone)
            yield break;

        // The former driver knows the ride as it was before. One that is over needs nobody any more.
        var goesOn = after?.Phase is RidePhase.Planned or RidePhase.Completed;
        if (before!.IsAhead(now) && gone != actingDriverId)
            yield return new RideEvent(goesOn ? DriverRemoved : Cancelled, before, gone, Before: before);

        if (goesOn && current is null && after!.NeedsADriver(now))
            yield return new RideEvent(Reopened, after, null, reason);
    }

    /// <summary>
    /// A driver has entered themselves (F18): they get a confirmation instead, and the disposition need not look for anybody
    /// any more. Who it was is in the ride.
    /// </summary>
    /// <param name="note">Whether the driver is planned elsewhere or absent at that time.</param>
    public static IEnumerable<RideEvent> BySelfRegistration(RideEvent assigned, string note, DateTime now)
    {
        yield return assigned with { Type = SelfRegistered };
        if (assigned.Ride.IsAhead(now))
            yield return new RideEvent(Taken, assigned.Ride, null, note);
    }

    /// <summary>
    /// What is left to say to one person about one ride, after its events have waited for a while (F12.6). Several of them
    /// become one, and what has been undone meanwhile is no news any more.
    /// </summary>
    /// <param name="waiting">In the order in which they came about.</param>
    /// <param name="current">The ride as it is now, or nothing if it is deleted.</param>
    /// <param name="hasActiveDriver">Whether the driver who is entered now can drive it.</param>
    public static IEnumerable<RideEvent> Settle(IReadOnlyList<RideEvent> waiting, RideFacts? current, bool hasActiveDriver, DateTime now)
    {
        // Somebody can both drive and plan.
        if (waiting.LastOrDefault(item => item.Type == Reopened) is { } open && current?.NeedsADriver(now) == true && !hasActiveDriver)
            yield return open with { Ride = current, Text = current.DriverId is not null ? DriverBlocked : open.Text == DriverBlocked ? DriverTakenOut : open.Text };

        // Only while it is still true that this driver takes care of it. If the ride was open again after that, the disposition
        // has entered them.
        var lastOpen = waiting.ToList().FindLastIndex(item => item is { Type: Reopened, Ride.DriverId: null });
        if (waiting.Skip(lastOpen + 1).LastOrDefault(item => item.Type == Taken) is { } taken && hasActiveDriver && current?.IsAhead(now) == true && current.DriverId == taken.Ride.DriverId)
            yield return taken with { Ride = current };

        var own = waiting.Where(item => item.DriverId is not null).ToList();
        if (own.Count == 0)
            yield break;

        var driver = own[0].DriverId;
        // Each ride they were taken out of, as they knew it.
        var lost = new List<RideFacts>();
        RideEvent? entered = null;
        var known = own[0].Before;
        var changed = new List<RideEvent>();
        RideEvent? last = null;
        foreach (var item in own)
        {
            switch (item.Type)
            {
                case DriverAssigned or SelfRegistered:
                    if (last is not null && !IsTakenOut(last))
                        LeaveWithoutAMessage(last);
                    // Whoever has entered themselves has seen the ride as it was then.
                    (entered, known, changed) = (item, item.Type == SelfRegistered ? item.Ride : null, []);
                    break;
                case Cancelled or DriverRemoved:
                    // One that was over before it was put on a new date is nothing they still expect.
                    lost.Add(known?.IsAhead(now) == true ? known : item.Ride);
                    (entered, known, changed) = (null, null, []);
                    break;
                default:
                    // After being taken out they were entered again without a message about it, because it is deselected.
                    if (entered is null)
                        known ??= item.Before;
                    changed.Add(item);
                    break;
            }

            last = item;
        }

        if (current is null || current.DriverWhoKnows != driver)
        {
            if (!IsTakenOut(last!))
                LeaveWithoutAMessage(last!);
            var goesOn = current?.Phase is RidePhase.Planned or RidePhase.Completed;
            foreach (var ride in lost.DistinctBy(ride => ride.Start))
                yield return new RideEvent(goesOn ? DriverRemoved : Cancelled, ride, driver, Before: ride);
            yield break;
        }

        // Also entered again without a message. If the time is still the same, it is the ride they know, with a change at most.
        if (IsTakenOut(last!) && lost[^1].Start == current.Start)
            (known, changed) = (lost[^1], [last!]);

        // They are in it again, but on another day or at another time. The old one is still in their calendar.
        foreach (var ride in lost.Where(ride => ride.Start != current.Start && ride.Start != known?.Start).DistinctBy(ride => ride.Start))
            yield return new RideEvent(DriverRemoved, ride, driver, Before: ride);

        // Also if they were in it before: they may have seen meanwhile that they were not.
        if (entered is not null)
            yield return entered with { Ride = current };

        // Whoever was assigned gets the ride as it is now, and that is all.
        if (known is null || changed.Count == 0)
            yield break;

        // A ride is completed by checking off its passengers, which is never told.
        var isStatusNews = changed.Any(item => item.Before?.Status != item.Ride.Status);
        var changes = ChangesOf(known, isStatusNews ? current : current with { Status = known.Status });
        var further = changed.Where(item => item.Further.Length > 0).Select(item => item.Further).ToList();
        if (changes.Count + further.Count > 0)
            yield return new RideEvent(changed.Any(item => item.Type == ChangedAtShortNotice) ? ChangedAtShortNotice : Updated,
                current, driver, string.Join("\n", changes.Concat(further)), known, string.Join("\n", further));

        static bool IsTakenOut(RideEvent item) => item.Type is Cancelled or DriverRemoved;

        // The last message says that they are in the ride, and then they are not. Nobody is told about a ride that is over. If
        // it was only put on a wrong date, its driver still expects the old one. Otherwise they have left it themselves.
        void LeaveWithoutAMessage(RideEvent lastOne)
        {
            var expected = known ?? entered!.Ride;
            if (expected.IsAhead(now) && !lastOne.Ride.IsAhead(now))
                lost.Add(expected);
            else
                lost.RemoveAll(ride => ride.Start == expected.Start || ride.Start == lastOne.Ride.Start);
        }
    }

    /// <summary>The events that fit into one mail: some mails state one time, one destination or one driver, so their rides have to agree in it.</summary>
    public static IEnumerable<IReadOnlyList<RideEvent>> GroupsOf(IEnumerable<RideEvent> events)
        => events
            .GroupBy(item => (item.Type, item.DriverId, item.Ride.InitiativeId, item.Text,
                Time: item.Type is DriverAssigned or SelfRegistered or Updated or ChangedAtShortNotice ? item.Ride.Start.ToString("HH:mm") : "",
                Destination: item.Type is DriverAssigned or SelfRegistered or Updated ? item.Ride.Destination : "",
                TakenBy: item.Type is Taken ? item.Ride.DriverId : null))
            .Select(group => group.OrderBy(item => item.Ride.Start).ToList());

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
