namespace BuergerbusAPI.Services;

/// <summary>
/// The days a calendar shows (F10): the start of the first day and the end of the last one, which is the start of
/// the day after. With it an answer grows with the days asked for and not with the rides stored over the years.
/// </summary>
public readonly record struct CalendarPeriod(DateTime Start, DateTime End)
{
    // A whole leap year. A month with the days around it has at most 42.
    public const int MaxDays = 366;

    /// <summary>Both days are included. Returns what is wrong with them, or nothing.</summary>
    public static string? Read(DateOnly? from, DateOnly? to, out CalendarPeriod period)
    {
        period = default;
        if (from is not { } first || to is not { } last)
            return "Bitte einen Zeitraum mit from und to angeben (JJJJ-MM-TT).";
        if (last < first)
            return "Das Ende des Zeitraums darf nicht vor dem Beginn liegen.";
        if (last.DayNumber - first.DayNumber >= MaxDays)
            return $"Der Zeitraum darf höchstens {MaxDays} Tage lang sein.";

        period = new CalendarPeriod(first.ToDateTime(TimeOnly.MinValue), RideTimes.EndOfDay(last.ToDateTime(TimeOnly.MinValue)));
        return null;
    }

    /// <summary>From a day on, without an end. For the vehicles that are taken, which are only a few numbers each.</summary>
    public static string? ReadOpenEnded(DateOnly? from, DateOnly? to, out CalendarPeriod period)
    {
        if (from is not { } first || to is not null)
            return Read(from, to, out period);

        period = new CalendarPeriod(first.ToDateTime(TimeOnly.MinValue), DateTime.MaxValue);
        return null;
    }
}
