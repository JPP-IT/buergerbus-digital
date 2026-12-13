using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Anmeldung")]
public sealed class InvitationApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string LoginPath = "/api/v1/auth/login";
    private const string ForgotPasswordPath = "/api/v1/auth/forgot-password";
    private const string ResetPasswordPath = "/api/v1/auth/reset-password";
    private const string InitialPassword = "Initial password 1!";
    private const string OwnPassword = "Own new password 1!";

    [MariaDbFact]
    public async Task InvitationStillWorksAfterPasswordResetRequest()
    {
        var (email, invitation) = await InviteAsync();
        using var client = api.CreateAnonymousClient();
        using (var requested = await client.PostAsJsonAsync(ForgotPasswordPath, new ForgotPasswordRequest(email)))
            Assert.Equal(HttpStatusCode.OK, requested.StatusCode);

        using (var accepted = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(invitation, OwnPassword)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, accepted);

        using var login = await client.PostAsJsonAsync(LoginPath, new LoginRequest(email, OwnPassword));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [MariaDbTheory]
    [InlineData(7 * 24 - 1, HttpStatusCode.OK)]
    [InlineData(7 * 24 + 1, HttpStatusCode.BadRequest)]
    public async Task InvitationIsValidForSevenDays(int hoursLater, HttpStatusCode expected)
    {
        var (email, invitation) = await InviteAsync();
        await LetTimePassAsync(email, TimeSpan.FromHours(hoursLater));
        using var client = api.CreateAnonymousClient();

        using var accepted = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(invitation, OwnPassword));

        await ApiAssert.StatusAsync(expected, accepted);
    }

    [MariaDbFact]
    public async Task OpenInvitationEndsOnceThePasswordWasReset()
    {
        var (email, invitation) = await InviteAsync();
        using var client = api.CreateAnonymousClient();
        var resetToken = await RequestResetAsync(client, email);
        using (var reset = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(resetToken, OwnPassword)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, reset);

        using var rejected = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(invitation, "Other new password 1!"));

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, rejected);
    }

    [MariaDbFact]
    public async Task OpenInvitationEndsOnceThePasswordWasChanged()
    {
        var (email, invitation) = await InviteAsync();
        using (var loggedIn = await api.LoginAsync(email, InitialPassword))
        using (var changed = await loggedIn.PostAsJsonAsync("/api/v1/auth/change-password", new ChangePasswordRequest(InitialPassword, OwnPassword)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, changed);
        using var client = api.CreateAnonymousClient();

        using var rejected = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(invitation, "Other new password 1!"));

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, rejected);
    }

    [MariaDbFact]
    public async Task InvitationMailNamesTheDeadline()
    {
        var (email, _) = await InviteAsync();

        Assert.Contains("7 Tage", await api.ReadLatestMailAsync(email));
    }

    [MariaDbTheory]
    [InlineData(59, HttpStatusCode.OK)]
    [InlineData(61, HttpStatusCode.BadRequest)]
    public async Task PasswordResetLinkIsValidForOneHour(int minutesLater, HttpStatusCode expected)
    {
        var account = await api.CreateExtraAccountAsync();
        using var client = api.CreateAnonymousClient();
        var token = await RequestResetAsync(client, account.Email);
        await LetTimePassAsync(account.Email, TimeSpan.FromMinutes(minutesLater));

        using var reset = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(token, OwnPassword));

        await ApiAssert.StatusAsync(expected, reset);
    }

    [MariaDbFact]
    public async Task NewResetRequestReplacesTheOlderResetLink()
    {
        var account = await api.CreateExtraAccountAsync();
        using var client = api.CreateAnonymousClient();
        var older = await RequestResetAsync(client, account.Email);
        var newer = await RequestResetAsync(client, account.Email);
        Assert.NotEqual(older, newer);

        using (var rejected = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(older, OwnPassword)))
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var accepted = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(newer, OwnPassword));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, accepted);
    }

    [MariaDbFact]
    public async Task PasswordOfOneAccountLeavesLinksOfOtherAccountsOpen()
    {
        var (_, invitation) = await InviteAsync();
        var other = await api.CreateExtraAccountAsync();
        var account = await api.CreateExtraAccountAsync();
        using var client = api.CreateAnonymousClient();
        var otherReset = await RequestResetAsync(client, other.Email);
        var ownReset = await RequestResetAsync(client, account.Email);

        foreach (var token in new[] { ownReset, invitation, otherReset })
        {
            using var accepted = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(token, OwnPassword));
            await ApiAssert.StatusAsync(HttpStatusCode.OK, accepted);
        }
    }

    [MariaDbFact]
    public async Task InvitationTemplateWithoutDeadlineIsRejected()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var template = EmailTemplateService.Default("UserCreated") with { Body = "Bitte setze dein Passwort über {{ResetLink}}" };

        using var saved = await admin.PutAsJsonAsync("/api/v1/admin/email/templates/UserCreated", template);

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, saved);
    }

    [MariaDbFact]
    public async Task MailHistoryDoesNotKeepThePersonalLink()
    {
        var (email, invitation) = await InviteAsync();

        var stored = await api.WithDbAsync(db => db.Notifications
            .Where(item => item.Recipients.Any(recipient => recipient.Email == email))
            .Select(item => item.Message)
            .SingleAsync());

        Assert.Contains("Benutzerkonto", stored);
        Assert.DoesNotContain(invitation, stored);
    }

    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LinkInThePlainTextPartOfTheMailWorks(bool invited)
    {
        using var client = api.CreateAnonymousClient();
        var email = await SendLinkAsync(client, invited);
        var html = await api.ReadLatestMailAsync(email);
        var settings = await api.WithScopeAsync(services => Task.FromResult(services.GetRequiredService<EmailSettings>()));
        var plainText = SmtpEmailService.CreateMessage(settings, email, "Test", html).TextBody;
        Assert.NotNull(plainText);

        using var accepted = await client.PostAsJsonAsync(ResetPasswordPath,
            new ResetPasswordRequest(SeededApiFixture.ReadLinkToken(plainText), OwnPassword));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, accepted);
    }

    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MailContainsAClickableLink(bool invited)
    {
        using var client = api.CreateAnonymousClient();
        var email = await SendLinkAsync(client, invited);

        var link = $"https://example.invalid/reset-password?token={await api.ReadLatestLinkTokenAsync(email)}";

        // The address stays visible, so it can still be copied.
        Assert.Contains($"<a href='{link}'>{link}</a>", await api.ReadLatestMailAsync(email));
    }

    private async Task<string> SendLinkAsync(HttpClient client, bool invited)
    {
        if (invited)
            return (await InviteAsync()).Email;

        var account = await api.CreateExtraAccountAsync();
        await RequestResetAsync(client, account.Email);
        return account.Email;
    }

    private async Task<(string Email, string Token)> InviteAsync()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var email = $"eingeladen-{suffix}@example.invalid";
        var request = new CreateBenutzerRequest($"Test Eingeladen {suffix}", email, InitialPassword,
            api.Data.RoleIds[AuthUtils.FahrerRole], api.Data.InitiativeA);
        using var created = await admin.PostAsJsonAsync("/api/v1/users", request);
        await ApiAssert.StatusAsync(HttpStatusCode.Created, created);
        return (email, await api.ReadLatestLinkTokenAsync(email));
    }

    private async Task<string> RequestResetAsync(HttpClient client, string email)
    {
        using var requested = await client.PostAsJsonAsync(ForgotPasswordPath, new ForgotPasswordRequest(email));
        Assert.Equal(HttpStatusCode.OK, requested.StatusCode);
        return await api.ReadLatestLinkTokenAsync(email);
    }

    // The application reads the system clock, so the stored deadline moves instead.
    private async Task LetTimePassAsync(string email, TimeSpan elapsed)
    {
        var changed = await api.WithDbAsync(async db =>
        {
            var tokens = await db.PasswordResetTokens.Where(item => item.Benutzer!.Email == email).ToListAsync();
            tokens.ForEach(item => item.ExpiresAt -= elapsed);
            return await db.SaveChangesAsync();
        });
        Assert.Equal(1, changed);
    }
}
