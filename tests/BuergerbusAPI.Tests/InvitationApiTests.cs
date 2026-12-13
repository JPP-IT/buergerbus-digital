using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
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
