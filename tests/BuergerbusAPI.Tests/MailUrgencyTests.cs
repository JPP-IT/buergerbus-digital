using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>Which mails do not wait (F12.5), without a database.</summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F12")]
public sealed class MailUrgencyTests
{
    // Whoever adds a mail has to decide here whether somebody waits for it, however far away the day is.
    [Fact]
    public void EveryMailIsUrgentAlwaysOrShortlyBefore()
    {
        string[] onlyShortlyBefore = [EmailTemplateService.DailyOverview, EmailTemplateService.NewsBundle, "RentalRequestReceived", "RideTaken", "TripCancelled", "TripDriverAssigned", "TripDriverRemoved", "TripReopened", "TripSelfRegistered", "TripUpdated"];

        Assert.Equal(onlyShortlyBefore, EmailTemplateService.Types.Where(type => !MailUrgency.IsUrgent(type, beginsSoon: false)).Order(StringComparer.Ordinal));
        Assert.All(EmailTemplateService.Types, type => Assert.True(MailUrgency.IsUrgent(type, beginsSoon: true)));
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(47, true)]
    [InlineData(48, true)]
    [InlineData(49, false)]
    public void SoonIsWithinTwoDays(int hours, bool expected)
    {
        var now = new DateTime(2027, 5, 3, 10, 0, 0);
        Assert.Equal(expected, RideEvents.BeginsSoon(now.AddHours(hours), now));
    }
}
