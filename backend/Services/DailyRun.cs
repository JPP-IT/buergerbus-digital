namespace BuergerbusAPI.Services;

/// <summary>When a service that runs once a day runs next.</summary>
public static class DailyRun
{
    private static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    /// <summary>
    /// After a failure soon again, then after twice the time, up to a day. So a short outage is made up for
    /// quickly and a lasting error does not fill the log.
    /// </summary>
    public static TimeSpan DelayAfter(int failuresInARow, TimeSpan firstRetry)
    {
        if (failuresInARow == 0)
            return Interval;

        var hours = firstRetry.TotalHours * Math.Pow(2, failuresInARow - 1);
        return hours < Interval.TotalHours ? TimeSpan.FromHours(hours) : Interval;
    }
}
