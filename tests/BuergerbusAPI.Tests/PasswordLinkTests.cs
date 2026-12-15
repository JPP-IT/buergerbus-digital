using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Anmeldung")]
[Trait("Anforderung", "F01")]
public sealed class PasswordLinkTests
{
    private static readonly DateTime Now = new(2027, 1, 15, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void TokensAreRandomAndFitIntoALink()
    {
        var tokens = Enumerable.Range(0, 100).Select(_ => PasswordResetTokenHelper.GenerateToken()).ToList();

        Assert.Equal(100, tokens.Distinct().Count());
        // 32 random bytes; no character that a mail program or browser would change.
        Assert.All(tokens, token => Assert.Matches("^[A-Za-z0-9_-]{43}$", token));
    }

    // Links that are already in a mailbox have to work after an update, so the stored form must not change.
    [Fact]
    public void StoredFormOfATokenStaysTheSame()
        => Assert.Equal("9F86D081884C7D659A2FEAA0C55AD015A3BF4F1B2B0B822CD15D6C15B0F00A08", PasswordResetTokenHelper.HashToken("test"));

    [Theory]
    [InlineData("https://example.invalid")]
    [InlineData("https://example.invalid/")]
    public void InvitationAndResetOpenTheirOwnPage(string frontendUrl)
    {
        Assert.Equal("https://example.invalid/konto-aktivieren?token=abc", PasswordResetTokenHelper.BuildInvitationLink(frontendUrl, "abc"));
        Assert.Equal("https://example.invalid/reset-password?token=abc", PasswordResetTokenHelper.BuildResetLink(frontendUrl, "abc"));
    }

    [Theory]
    [InlineData(PasswordResetTokenPurpose.Invitation, 1, null)]
    [InlineData(PasswordResetTokenPurpose.Invitation, 0, "Die Einladung ist abgelaufen")]
    [InlineData(PasswordResetTokenPurpose.Invitation, -1, "Die Einladung ist abgelaufen")]
    [InlineData(PasswordResetTokenPurpose.PasswordReset, 1, null)]
    [InlineData(PasswordResetTokenPurpose.PasswordReset, 0, "Der Link ist abgelaufen")]
    [InlineData(PasswordResetTokenPurpose.PasswordReset, -1, "Der Link ist abgelaufen")]
    public void LinkIsValidUntilItExpires(PasswordResetTokenPurpose purpose, int secondsLeft, string? rejection)
        => AssertRejection(rejection, new PasswordResetToken { Purpose = purpose, ExpiresAt = Now.AddSeconds(secondsLeft) });

    // "Expired" would send somebody to ask for a new link although the password is already set.
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void UsedLinkIsReportedAsUsedEvenAfterItExpired(int secondsLeft)
        => AssertRejection("Das Passwort wurde schon gesetzt",
            new PasswordResetToken { UsedAt = Now.AddDays(-1), ExpiresAt = Now.AddSeconds(secondsLeft) });

    // An older invitation stays open after the account became active through a newer one, because it had
    // expired already. Asking for a new invitation would not work then.
    [Fact]
    public void ExpiredInvitationOfAnActiveAccountSaysThePasswordIsSet()
        => AssertRejection("Das Passwort wurde schon gesetzt", new PasswordResetToken
        {
            Purpose = PasswordResetTokenPurpose.Invitation,
            ExpiresAt = Now.AddDays(-1),
            Benutzer = new Benutzer { Nutzername = "test", Email = "test@example.invalid", PasswortHash = "x", AktiviertAm = Now.AddHours(-1) }
        });

    [Fact]
    public void UnknownLinkIsInvalid() => AssertRejection("Der Link ist ungültig", null);

    private static void AssertRejection(string? expectedStart, PasswordResetToken? link)
    {
        var rejection = PasswordResetTokenHelper.GetRejection(link, Now);

        if (expectedStart is null)
            Assert.Null(rejection);
        else
            Assert.StartsWith(expectedStart, rejection);
    }
}
