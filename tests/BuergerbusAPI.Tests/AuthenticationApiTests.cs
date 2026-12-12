using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Anmeldung")]
public sealed class AuthenticationApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string LoginPath = "/api/v1/auth/login";
    private const string ForgotPasswordPath = "/api/v1/auth/forgot-password";
    private const string ResetPasswordPath = "/api/v1/auth/reset-password";
    private const string RefreshPath = "/api/v1/auth/refresh";
    private const string OwnProfilePath = "/api/v1/users/me";

    [MariaDbTheory]
    [InlineData("admin.a", AuthUtils.AdminRole)]
    [InlineData("disponent.a", AuthUtils.DisponentRole)]
    [InlineData("fahrer.a", AuthUtils.FahrerRole)]
    [InlineData("gast.a", AuthUtils.GastRole)]
    [InlineData("disponent-fahrer.a", AuthUtils.DisponentRole)]
    [InlineData("disponent-gast.a", AuthUtils.DisponentRole)]
    public async Task LoginReturnsTokenRolesAndInitiativeOfTheAccount(string accountKey, string activeRole)
    {
        var account = TestAccounts.ByKey(accountKey);
        using var client = api.CreateAnonymousClient();

        using var response = await client.PostAsJsonAsync(LoginPath, new LoginRequest(account.Email, SeededApiFixture.Password));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = await response.Content.ReadFromJsonAsync<LoginResponseDto>();
        Assert.NotNull(login);
        Assert.True(login.Success);
        Assert.False(string.IsNullOrWhiteSpace(login.Token));
        Assert.Equal(activeRole, login.User.ActiveRole);
        Assert.Equal(account.Roles.Order(), login.User.Roles.Order());
        Assert.Equal(api.Data.InitiativeId(account.InitiativeKey), login.User.Initiative?.Id);
    }

    [MariaDbTheory]
    [InlineData("disponent.a", "Wrong password 1!")]
    [InlineData("unbekannt@example.invalid", SeededApiFixture.Password)]
    [InlineData("inaktiv.a", SeededApiFixture.Password)]
    public async Task LoginIsRejectedForWrongPasswordUnknownOrInactiveAccount(string accountKeyOrEmail, string password)
    {
        var email = accountKeyOrEmail.Contains('@') ? accountKeyOrEmail : TestAccounts.ByKey(accountKeyOrEmail).Email;
        using var client = api.CreateAnonymousClient();

        using var response = await client.PostAsJsonAsync(LoginPath, new LoginRequest(email, password));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [MariaDbFact]
    public async Task InvitedAccountSetsOwnPasswordThroughMailLink()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var email = $"eingeladen-{suffix}@example.invalid";
        var request = new CreateBenutzerRequest($"Test Eingeladen {suffix}", email, "Initial password 1!",
            api.Data.RoleIds[AuthUtils.FahrerRole], api.Data.InitiativeA);

        using (var created = await admin.PostAsJsonAsync("/api/v1/users", request))
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var token = await api.ReadLatestLinkTokenAsync(email);
        using var client = api.CreateAnonymousClient();
        using (var reset = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(token, "Own new password 1!")))
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

        using var login = await client.PostAsJsonAsync(LoginPath, new LoginRequest(email, "Own new password 1!"));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [MariaDbFact]
    public async Task ResetLinkWorksOnceAndNotAfterExpiry()
    {
        var account = await api.CreateExtraAccountAsync();
        using var client = api.CreateAnonymousClient();

        using (var requested = await client.PostAsJsonAsync(ForgotPasswordPath, new ForgotPasswordRequest(account.Email)))
            Assert.Equal(HttpStatusCode.OK, requested.StatusCode);
        var token = await api.ReadLatestLinkTokenAsync(account.Email);
        using (var first = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(token, "First new password 1!")))
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using (var reused = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(token, "Second new password 1!")))
            Assert.Equal(HttpStatusCode.BadRequest, reused.StatusCode);

        using (var requestedAgain = await client.PostAsJsonAsync(ForgotPasswordPath, new ForgotPasswordRequest(account.Email)))
            Assert.Equal(HttpStatusCode.OK, requestedAgain.StatusCode);
        var expiringToken = await api.ReadLatestLinkTokenAsync(account.Email);
        Assert.NotEqual(token, expiringToken);
        await api.WithDbAsync(db => db.PasswordResetTokens
            .Where(item => item.UserId == account.Id && item.UsedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.ExpiresAt, DateTime.UtcNow.AddMinutes(-1))));
        using (var expired = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(expiringToken, "Third new password 1!")))
            Assert.Equal(HttpStatusCode.BadRequest, expired.StatusCode);

        using var login = await client.PostAsJsonAsync(LoginPath, new LoginRequest(account.Email, "First new password 1!"));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [MariaDbFact]
    public async Task ForgotPasswordAnswersAlikeForKnownAndUnknownAddress()
    {
        var account = await api.CreateExtraAccountAsync();
        var unknown = $"unbekannt-{Guid.NewGuid():N}@example.invalid";
        using var client = api.CreateAnonymousClient();

        using var known = await client.PostAsJsonAsync(ForgotPasswordPath, new ForgotPasswordRequest(account.Email));
        using var other = await client.PostAsJsonAsync(ForgotPasswordPath, new ForgotPasswordRequest(unknown));

        Assert.Equal(HttpStatusCode.OK, known.StatusCode);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        Assert.Equal(await known.Content.ReadAsStringAsync(), await other.Content.ReadAsStringAsync());
        Assert.True(await api.WithDbAsync(db => db.EmailOutbox.AnyAsync(item => item.Recipient == account.Email)));
        Assert.False(await api.WithDbAsync(db => db.EmailOutbox.AnyAsync(item => item.Recipient == unknown)));
    }

    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AccessTokenStopsWorkingAfterPasswordChangeOrDeactivation(bool changePassword)
    {
        var account = await api.CreateExtraAccountAsync();
        using var client = await api.LoginAsync(account.Email, SeededApiFixture.Password);
        using (var before = await client.GetAsync(OwnProfilePath))
            Assert.Equal(HttpStatusCode.OK, before.StatusCode);

        if (changePassword)
        {
            using var changed = await client.PostAsJsonAsync("/api/v1/auth/change-password",
                new ChangePasswordRequest(SeededApiFixture.Password, "Changed password 1!"));
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        }
        else
        {
            await api.WithDbAsync(db => db.Benutzer
                .Where(user => user.Id == account.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(user => user.Aktiv, false)));
        }

        using var after = await client.GetAsync(OwnProfilePath);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    [MariaDbFact]
    public async Task LoginLimitCountsAttemptsPerClientAddress()
    {
        var unknown = $"unbekannt-{Guid.NewGuid():N}@example.invalid";
        using var client = api.CreateAnonymousClient();
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            using var rejected = await client.PostAsJsonAsync(LoginPath, new LoginRequest(unknown, "Wrong password 1!"));
            Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        }

        using (var limited = await client.PostAsJsonAsync(LoginPath, new LoginRequest(unknown, "Wrong password 1!")))
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);

        using var otherClient = api.CreateAnonymousClient();
        using var other = await otherClient.PostAsJsonAsync(LoginPath,
            new LoginRequest(TestAccounts.DisponentA.Email, SeededApiFixture.Password));
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
    }

    [MariaDbFact]
    public async Task RefreshCookieRenewsAccessUntilLogout()
    {
        using var client = api.CreateAnonymousClient();
        using (var login = await client.PostAsJsonAsync(LoginPath,
                   new LoginRequest(TestAccounts.FahrerA.Email, SeededApiFixture.Password)))
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        string refreshCookie;
        using (var refreshed = await client.PostAsync(RefreshPath, content: null))
        {
            Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
            refreshCookie = refreshed.Headers.GetValues("Set-Cookie")
                .Single(value => value.StartsWith("buergerbus_refresh=", StringComparison.Ordinal))
                .Split(';')[0];
            var renewed = await refreshed.Content.ReadFromJsonAsync<RefreshTokenResponseDto>();
            Assert.False(string.IsNullOrWhiteSpace(renewed?.Token));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", renewed.Token);
        }

        using (var profile = await client.GetAsync(OwnProfilePath))
            Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        using (var logout = await client.PostAsync("/api/v1/auth/logout", content: null))
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        using (var afterLogout = await client.PostAsync(RefreshPath, content: null))
            Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);

        // The client dropped the cookie at logout; a copy of it must be rejected by the server as well.
        using var replayClient = api.CreateAnonymousClient();
        replayClient.DefaultRequestHeaders.Add("Cookie", refreshCookie);
        using var replayed = await replayClient.PostAsync(RefreshPath, content: null);
        Assert.Equal(HttpStatusCode.Unauthorized, replayed.StatusCode);
    }
}
