using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;

namespace BuergerbusAPI.Services;

/// <summary>
/// The known times of one leg of a passenger, the way there or back: pickup, fixed appointment or
/// arrival at the destination, and drop-off. Every time is optional.
/// </summary>
public readonly record struct RideLegTimes(DateTime? Abholung, DateTime? Termin, DateTime? Ausstieg)
{
    public static RideLegTimes Of(Teilstrecke leg) => new(leg.Startzeit, leg.Terminzeit, leg.Endzeit);

    public static IEnumerable<RideLegTimes> Of(CreateFahrtTeilnehmerDto participant)
    {
        yield return new(participant.Startzeit, participant.Terminzeit, participant.Endzeit);
        if (participant.Rueckfahrt is { } back && (back.Startzeit.HasValue || back.Endzeit.HasValue))
            yield return new(back.Startzeit, null, back.Endzeit);
    }

    /// <summary>All legs of a passenger. The way back of a draft without any time yet is none: nobody knows when it needs a seat.</summary>
    public static IEnumerable<RideLegTimes> Of(FahrtTeilnehmer passenger) => passenger.Teilstrecken
        .Where(leg => leg.Art != TeilstreckenArt.Rueckfahrt || leg.Startzeit.HasValue || leg.Endzeit.HasValue)
        .Select(Of);
}

/// <summary>
/// Time rules of a ride. Rides store their times as wall-clock times in Europe/Berlin, without an offset:
/// a time is what the clock in Hesse shows, also around midnight and on the days the clocks change.
/// </summary>
public static class RideTimes
{
    public static readonly TimeZoneInfo Berlin = FindBerlin();

    /// <summary>
    /// The planned end of a ride that is not a rental. A stated end counts as it is. Without one the ride lasts
    /// at least the usual duration from its departure and until the last passenger is out. A passenger without
    /// drop-off or appointment is assumed to ride the usual duration from the pickup.
    /// </summary>
    public static DateTime PlannedEnd(DateTime start, DateTime? end, IEnumerable<RideLegTimes> legs, int defaultDurationMinutes)
    {
        if (end.HasValue)
            return end.Value;

        var planned = AddMinutes(start, defaultDurationMinutes);
        foreach (var leg in legs)
        {
            if (LegEnd(leg, defaultDurationMinutes) is { } legEnd && legEnd > planned)
                planned = legEnd;
        }

        return planned;
    }

    public static DateTime PlannedEnd(Fahrten ride, IEnumerable<Teilstrecke> legs, int defaultDurationMinutes)
        => PlannedEnd(ride.Startzeit, ride.Endzeit, legs.Select(RideLegTimes.Of), defaultDurationMinutes);

    // The moment a passenger is out at the latest, as far as it is known.
    public static DateTime? LegEnd(RideLegTimes leg, int defaultDurationMinutes)
        => leg.Ausstieg ?? leg.Termin ?? (leg.Abholung is { } pickup ? AddMinutes(pickup, defaultDurationMinutes) : null);

    /// <summary>
    /// Adds a real duration to a wall-clock time. On 28 March 2027 the clock jumps from 02:00 to 03:00, so
    /// 01:30 plus 60 minutes is 03:30; on 31 October 2027 it goes back from 03:00 to 02:00.
    /// </summary>
    public static DateTime AddMinutes(DateTime local, int minutes)
        => ToLocal(MomentOf(local).AddMinutes(minutes));

    /// <summary>The end of the day, that is the beginning of the next one. Older data can hold the last date there is.</summary>
    public static DateTime EndOfDay(DateTime day)
        => day.Date < DateTime.MaxValue.Date ? day.Date.AddDays(1) : DateTime.MaxValue;

    /// <summary>A clock time that does not exist because the clocks are put forward, as 02:30 on 28 March 2027.</summary>
    public static bool IsSkippedByClockChange(DateTime local)
        => Berlin.IsInvalidTime(DateTime.SpecifyKind(local, DateTimeKind.Unspecified));

    public static DateTime LocalNow() => ToLocal(DateTime.UtcNow);

    public static DateTime ToLocal(DateTime utc)
        => DateTime.SpecifyKind(
            TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Berlin),
            DateTimeKind.Unspecified);

    /// <summary>The moment at which the clocks in Berlin show this time. It must not be one that <see cref="IsSkippedByClockChange"/> names.</summary>
    public static DateTime ToUtc(DateTime local)
        => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Berlin);

    /// <summary>
    /// The moment of a stored clock time. Older data can hold a time from the skipped hour, which is read as the one after the jump.
    /// </summary>
    public static DateTime MomentOf(DateTime local)
        => ToUtc(IsSkippedByClockChange(local) ? local.AddHours(1) : local);

    private static TimeZoneInfo FindBerlin()
    {
        foreach (var id in new[] { "Europe/Berlin", "W. Europe Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                // Try the next name. A container without time zone data falls back to the rules below.
            }
        }

        // Central European Time with the EU rule: summer time from the last Sunday in March 02:00
        // to the last Sunday in October 03:00.
        var summerTime = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date,
            DateTime.MaxValue.Date,
            TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday));
        return TimeZoneInfo.CreateCustomTimeZone("Europe/Berlin", TimeSpan.FromHours(1), "Europe/Berlin", "CET", "CEST", [summerTime]);
    }
}
