using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Mail")]
[Trait("Anforderung", "F01")]
public sealed class MailTextTests
{
    // Whoever adds a mail has to decide here what an own text may not leave out.
    [Fact]
    [Trait("Anforderung", "F12")]
    public void EveryMailHasToSayWhatItIsAbout()
    {
        var required = new Dictionary<string, string>
        {
            ["TripDriverAssigned"] = "", ["TripUpdated"] = "ChangedFieldsSummary", ["TripChangedShortNotice"] = "ChangedFieldsSummary",
            ["TripCancelled"] = "RideList", ["TripDriverRemoved"] = "RideList", ["TripReopened"] = "RideList", ["TripSelfRegistered"] = "", ["RideTaken"] = "RideList OverlapNote",
            ["RentalRequestReceived"] = "", ["RentalRequestAccepted"] = "DecisionMessage", ["RentalRequestRejected"] = "DecisionMessage", ["RentalRequestCancelled"] = "RentalPeriod",
            [EmailTemplateService.NewsBundle] = "Messages", [EmailTemplateService.DailyOverview] = "Overview",
            ["UserCreated"] = "ResetLink ExpirationDays", ["PasswordReset"] = "ResetLink ExpirationMinutes"
        };

        Assert.Equal(required.OrderBy(item => item.Key, StringComparer.Ordinal),
            EmailTemplateService.Definitions.ToDictionary(item => item.Type, item => string.Join(" ", item.RequiredPlaceholders)).OrderBy(item => item.Key, StringComparer.Ordinal));
        Assert.All(EmailTemplateService.Definitions, item =>
        {
            var used = PlaceholdersOf(item.DefaultTemplate);
            Assert.Subset(item.AllowedPlaceholders.ToHashSet(), used);
            Assert.Superset(item.RequiredPlaceholders.ToHashSet(), used);
        });
    }

    private static HashSet<string> PlaceholdersOf(EmailTemplateDto text)
        => EmailTemplateService.PlaceholdersIn(text.Subject, text.Heading, text.Intro, text.Body, text.Closing, text.Signature, text.Footer);

    [Theory]
    [InlineData("<div><h2>Fahrt ge&#228;ndert</h2><p>Hallo M&#252;ller &amp; Co,</p><p>Datum: 17.07.2026<br />Uhrzeit: 13:30</p></div>")]
    // Indented markup, as used for messages to groups.
    [InlineData("<div>\n  <h2>Fahrt ge&#228;ndert</h2>\n  <p>Hallo M&#252;ller &amp; Co,</p>\n  <p>Datum: 17.07.2026<br />Uhrzeit: 13:30</p>\n</div>")]
    public void PlainTextKeepsLinesAndUmlauts(string html)
    {
        var settings = new EmailSettings { FromAddress = "buergerbus@example.invalid", FromName = "Test" };

        var plainText = SmtpEmailService.CreateMessage(settings, "test@example.invalid", "Test", html).TextBody;

        Assert.NotNull(plainText);
        Assert.Equal("Fahrt geändert\n\nHallo Müller & Co,\n\nDatum: 17.07.2026\nUhrzeit: 13:30", plainText.ReplaceLineEndings("\n"));
    }
}
