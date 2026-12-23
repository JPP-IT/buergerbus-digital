using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;

namespace BuergerbusAPI.Services;

/// <summary>
/// The dates of a series of recurring rides. A series starts on the date of its first ride and repeats daily,
/// weekly or monthly, every n days, weeks or months, until a last day or for a number of rides.
/// </summary>
public static class RideSeries
{
    // A year of daily rides. More would be a typing error rather than a plan.
    public const int MaxRides = 366;

    public static string? Validate(SerienRegelDto rule, DateTime start)
    {
        if (!Enum.IsDefined(rule.Regel))
            return "Bitte täglich, wöchentlich oder monatlich wählen.";

        if (rule.Intervall is < 1 or > 99)
            return "Der Abstand der Wiederholung muss zwischen 1 und 99 liegen.";

        if (rule.Ende.HasValue == rule.Anzahl.HasValue)
            return "Bitte für die Serie entweder ein Enddatum oder eine Anzahl von Terminen angeben.";

        if (InputRules.IsFarAway(start) || InputRules.IsFarAway(rule.Ende))
            return "Eine Serie ist nur zwischen 2020 und 2100 möglich. Bitte prüfe das Datum.";

        if (rule.Ende.HasValue && rule.Ende.Value.Date < start.Date)
            return "Das Enddatum der Serie darf nicht vor dem ersten Termin liegen.";

        if (rule.Anzahl is > MaxRides)
            return TooMany;

        if (rule.Wochentage is { Count: > 0 } days)
        {
            if (rule.Regel != SerienRegel.Woechentlich)
                return "Wochentage gibt es nur bei einer wöchentlichen Serie.";

            if (days.Any(day => day is < 1 or > 7))
                return "Wochentage sind 1 (Montag) bis 7 (Sonntag).";
        }

        var count = Dates(rule, start, MaxRides + 1).Count;
        if (count > MaxRides)
            return TooMany;

        return count < 2 ? "Eine Serie braucht mindestens zwei Termine." : null;
    }

    private static readonly string TooMany = $"Eine Serie kann höchstens {MaxRides} Termine haben.";

    /// <summary>The dates of a valid rule, the first one included if it matches the rule.</summary>
    public static List<DateTime> Dates(SerienRegelDto rule, DateTime start) => Dates(rule, start, MaxRides);

    private static List<DateTime> Dates(SerienRegelDto rule, DateTime start, int limit)
    {
        var first = start.Date;
        var last = rule.Ende?.Date ?? DateTime.MaxValue.Date;
        limit = Math.Min(limit, rule.Anzahl ?? limit);
        var interval = Math.Max(1, rule.Intervall);
        var dates = new List<DateTime>();

        switch (rule.Regel)
        {
            case SerienRegel.Taeglich:
                for (var day = first; day <= last && dates.Count < limit; day = day.AddDays(interval))
                    dates.Add(day);
                break;

            case SerienRegel.Woechentlich:
                var weekdays = rule.Wochentage is { Count: > 0 } chosen ? chosen.Distinct().Order().ToList() : [IsoWeekday(first)];
                // Weeks start on Monday, also for an interval of more than one week.
                for (var monday = first.AddDays(1 - IsoWeekday(first)); monday <= last && dates.Count < limit; monday = monday.AddDays(7 * interval))
                {
                    foreach (var day in weekdays.Select(weekday => monday.AddDays(weekday - 1)))
                    {
                        if (day < first)
                            continue;
                        if (day > last || dates.Count == limit)
                            break;
                        dates.Add(day);
                    }
                }
                break;

            case SerienRegel.Monatlich:
                // Always counted from the first date, so the 31st stays the 31st after a shorter month.
                // A month without that day gets its last day instead.
                for (var month = 0; dates.Count < limit; month += interval)
                {
                    var day = first.AddMonths(month);
                    if (day > last)
                        break;
                    dates.Add(day);
                }
                break;
        }

        return dates;
    }

    /// <summary>Monday = 1 up to Sunday = 7.</summary>
    public static int IsoWeekday(DateTime day) => ((int)day.DayOfWeek + 6) % 7 + 1;

    public static int ToMask(IEnumerable<int>? isoWeekdays)
        => (isoWeekdays ?? []).Where(day => day is >= 1 and <= 7).Aggregate(0, (mask, day) => mask | (1 << (day - 1)));

    public static List<int> FromMask(int mask) => [.. Enumerable.Range(1, 7).Where(day => (mask & (1 << (day - 1))) != 0)];

    public static SerienRegelDto ToDto(FahrtSerie series) => new(
        series.Regel, series.Intervall,
        series.Regel == SerienRegel.Woechentlich ? FromMask(series.Wochentage) : null,
        series.Ende, series.Anzahl);

    /// <summary>
    /// The same ride some days later. Times are wall-clock times, so they keep their clock time, also across the
    /// change to or from summer time.
    /// </summary>
    public static (FahrtMetaDto Fahrt, List<CreateFahrtTeilnehmerDto> Teilnehmer) Shift(
        FahrtMetaDto ride, IEnumerable<CreateFahrtTeilnehmerDto> passengers, int days)
    {
        DateTime? Move(DateTime? time) => time?.AddDays(days);

        var meta = ride with
        {
            Datum = ride.Datum.AddDays(days),
            DatumBis = Move(ride.DatumBis),
            Startzeit = ride.Startzeit == default ? default : ride.Startzeit.AddDays(days),
            Endzeit = Move(ride.Endzeit)
        };
        var moved = passengers.Select(passenger => passenger with
        {
            Startzeit = Move(passenger.Startzeit),
            Terminzeit = Move(passenger.Terminzeit),
            Endzeit = Move(passenger.Endzeit),
            Rueckfahrt = passenger.Rueckfahrt is { } back
                ? back with { Startzeit = Move(back.Startzeit), Endzeit = Move(back.Endzeit) }
                : null
        }).ToList();

        return (meta, moved);
    }
}
