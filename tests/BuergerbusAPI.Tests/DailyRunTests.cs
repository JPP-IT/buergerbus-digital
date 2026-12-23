using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

// A short outage is made up for soon. A lasting error must not fill the log with an entry every hour.
[Trait("Bereich", "Betrieb")]
[Trait("Anforderung", "P6")]
public sealed class DailyRunTests
{
    [Theory]
    [InlineData(0, 24)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(5, 16)]
    [InlineData(6, 24)]
    [InlineData(10_000, 24)]
    public void EachFailureDoublesTheWaitUpToADay(int failuresInARow, int expectedHours)
        => Assert.Equal(TimeSpan.FromHours(expectedHours), DailyRun.DelayAfter(failuresInARow, TimeSpan.FromHours(1)));
}
