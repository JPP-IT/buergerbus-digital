using BuergerbusAPI.Models;

namespace BuergerbusAPI.Services;

/// <param name="HasDriver">Somebody is entered who can drive it, see <see cref="MailRecipients.ActiveDriversAsync"/>.</param>
public sealed record OverviewRide(RideFacts Facts, string Vehicle, int Passengers, bool HasDriver);

/// <summary>
/// When the overview of a day comes and what is in it (F12.7). It names no passenger and no destination, which can be the
/// address of one. All times are wall-clock times, see <see cref="RideTimes"/>.
/// </summary>
public static class DailyOverview
{
    /// <summary>After an outage it still comes, but not when most of the day it is about may be over.</summary>
    public static readonly TimeSpan LongestDelay = TimeSpan.FromHours(4);

    private static readonly string[] Weekdays = ["Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag", "Sonntag"];

    /// <summary>The latest moment at which it should have come.</summary>
    public static DateTime LastMoment(TimeOnly time, DateTime now)
    {
        var today = now.Date + time.ToTimeSpan();
        return today <= now ? today : today.AddDays(-1);
    }

    /// <param name="doneUntil">
    /// Everything up to then has been dealt with. When the clocks go back, an hour comes twice, but not the overview.
    /// </param>
    public static bool IsDue(TimeOnly time, DateTime? doneUntil, DateTime now)
        => LastMoment(time, now) is var moment && !(moment <= doneUntil) && now - moment <= LongestDelay;

    /// <summary>In the morning it is about the same day, from noon on about the next one.</summary>
    public static DateTime DayOf(DateTime moment) => moment.Hour < 12 ? moment.Date : moment.Date.AddDays(1);

    public static string NameOf(DateTime day) => $"{Weekdays[RideSeries.IsoWeekday(day) - 1]}, {day:dd.MM.yyyy}";

    /// <summary>For the driver: when, which vehicle and how many passengers.</summary>
    public static string? OwnRides(IReadOnlyList<OverviewRide> rides)
        => rides.Count == 0 ? null : Part($"Deine Fahrten: {rides.Count}", rides.Select(ride => LineOf(ride)));

    /// <summary>For the disposition: every ride of its initiative, and which of them still need a driver.</summary>
    public static IEnumerable<string> Initiative(IReadOnlyList<OverviewRide> rides, int openRequests)
    {
        if (rides.Count > 0)
            yield return Part($"Fahrten der Initiative: {CountOf(rides)}", rides.Select(ride => $"{LineOf(ride)}{(NeedsADriver(ride) ? ", Fahrer fehlt" : "")}"));
        if (openRequests > 0)
            yield return Part("Mietanfragen", [openRequests == 1 ? "1 Anfrage wartet auf eine Antwort." : $"{openRequests} Anfragen warten auf eine Antwort."]);
    }

    /// <summary>For the administration: only the numbers, and only of initiatives that have any.</summary>
    public static string? AllInitiatives(IEnumerable<(string Name, IReadOnlyList<OverviewRide> Rides, int OpenRequests)> initiatives)
    {
        var lines = initiatives.Where(item => item.Rides.Count + item.OpenRequests > 0).Select(item => $"{item.Name}: " + string.Join(", ", new[]
        {
            item.Rides.Count == 0 ? null : $"{(item.Rides.Count == 1 ? "1 Fahrt" : $"{item.Rides.Count} Fahrten")}{MissingDrivers(item.Rides)}",
            item.OpenRequests == 0 ? null : item.OpenRequests == 1 ? "1 offene Mietanfrage" : $"{item.OpenRequests} offene Mietanfragen"
        }.OfType<string>())).ToList();
        return lines.Count == 0 ? null : Part("Alle Initiativen", lines);
    }

    private static string Part(string heading, IEnumerable<string> lines) => $"{EmailTemplateService.PartMark}{heading}\n{string.Join("\n", lines)}";

    private static string CountOf(IReadOnlyList<OverviewRide> rides) => $"{rides.Count}{MissingDrivers(rides)}";

    private static string MissingDrivers(IReadOnlyList<OverviewRide> rides)
        => rides.Count(NeedsADriver) is > 0 and var missing ? $", davon {missing} ohne Fahrer" : "";

    // The guest drives a rental.
    private static bool NeedsADriver(OverviewRide ride) => !ride.Facts.IsRental && !ride.HasDriver;

    private static string LineOf(OverviewRide ride)
    {
        var facts = ride.Facts;
        // A rental can last for several days.
        var time = facts.IsRental ? $"Vermietung {RideConflictService.Period(facts.Start, facts.PlannedEnd)}"
            : facts.End > facts.Start ? $"{facts.Start:HH\\:mm} bis {facts.End:HH\\:mm} Uhr"
            : $"{facts.Start:HH\\:mm} Uhr";
        // A theme ride may have none in the list.
        var passengers = ride.Passengers == 0 ? "" : ride.Passengers == 1 ? ", 1 Fahrgast" : $", {ride.Passengers} Fahrgäste";
        return $"{time}: {ride.Vehicle}{passengers}";
    }
}
