using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Mail")]
[Trait("Anforderung", "F01")]
public sealed class MailTextTests
{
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
