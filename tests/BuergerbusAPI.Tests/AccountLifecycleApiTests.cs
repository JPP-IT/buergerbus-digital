using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// Follows one person from the invitation to a forgotten password, using only what this person sees:
// the mails, the links in them and the answers of the API.
[Trait("Bereich", "Anmeldung")]
[Trait("Anforderung", "F01")]
public sealed class AccountLifecycleApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string FirstPassword = "First own password 1!";
    private const string SecondPassword = "Second own password 1!";

    [MariaDbFact]
    public async Task FromInvitationToLoginLogoutAndNewPassword()
    {
        // Invited by the dispatcher. The first link expires, so the dispatcher sends another one.
        var (id, email, expiredInvitation) = await api.InviteAsync(invitedBy: TestAccounts.DisponentA);
        using var laptop = new Browser(api.CreateAnonymousClient());
        Assert.Equal("invited", await ReadStatusAsync(id));
        await ExpireLinksAsync(id);
        await AssertLinkRejectedAsync(laptop, expiredInvitation, "Die Einladung ist abgelaufen.");
        var invitation = await SendInvitationAgainAsync(id, email);

        // Activation with an own password.
        Assert.Equal("invited", await ReadStatusAsync(id));
        await AssertStatusAsync(HttpStatusCode.OK, laptop.SetPasswordAsync(invitation, FirstPassword));
        Assert.Equal("active", await ReadStatusAsync(id));
        await AssertLinkRejectedAsync(laptop, invitation, "Das Passwort wurde schon gesetzt");

        // Login on two devices; logging out ends only the session on this device.
        using var phone = new Browser(api.CreateAnonymousClient());
        foreach (var device in new[] { laptop, phone })
        {
            await AssertStatusAsync(HttpStatusCode.OK, device.LoginAsync(email, FirstPassword));
            Assert.Equal(email, await device.ReadOwnEmailAsync());
        }
        await AssertStatusAsync(HttpStatusCode.NoContent, laptop.LogoutAsync());
        await AssertStatusAsync(HttpStatusCode.Unauthorized, laptop.RenewSessionAsync());
        await AssertStatusAsync(HttpStatusCode.OK, phone.RenewSessionAsync());

        // Asking for a reset link changes nothing yet, because anybody can do that for this address.
        await AssertStatusAsync(HttpStatusCode.OK, laptop.ForgotPasswordAsync(email));
        Assert.Equal(email, await phone.ReadOwnEmailAsync());

        // The new password replaces the old one and ends the session on the phone.
        var resetLink = await api.ReadLatestLinkTokenAsync(email);
        await AssertStatusAsync(HttpStatusCode.OK, laptop.SetPasswordAsync(resetLink, SecondPassword));
        await AssertStatusAsync(HttpStatusCode.Unauthorized, phone.OpenOwnProfileAsync());
        await AssertStatusAsync(HttpStatusCode.Unauthorized, phone.RenewSessionAsync());
        await AssertLinkRejectedAsync(laptop, resetLink, "Das Passwort wurde schon gesetzt");
        await AssertStatusAsync(HttpStatusCode.Unauthorized, laptop.LoginAsync(email, FirstPassword));
        await AssertStatusAsync(HttpStatusCode.OK, laptop.LoginAsync(email, SecondPassword));
        Assert.Equal(email, await laptop.ReadOwnEmailAsync());
        Assert.Equal("active", await ReadStatusAsync(id));
    }

    [MariaDbFact]
    public async Task LoginAndLogoutWorkAgainAndAgainInOneBrowser()
    {
        var (_, email) = await api.CreateExtraAccountAsync();
        using var browser = new Browser(api.CreateAnonymousClient());

        for (var round = 0; round < 3; round++)
        {
            await AssertStatusAsync(HttpStatusCode.OK, browser.LoginAsync(email, SeededApiFixture.Password));
            await AssertStatusAsync(HttpStatusCode.OK, browser.RenewSessionAsync());
            Assert.Equal(email, await browser.ReadOwnEmailAsync());
            await AssertStatusAsync(HttpStatusCode.NoContent, browser.LogoutAsync());
            await AssertStatusAsync(HttpStatusCode.Unauthorized, browser.RenewSessionAsync());
        }
    }

    private async Task<string?> ReadStatusAsync(int id)
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var profile = await dispatcher.GetFromJsonAsync<UserProfileDto>($"/api/v1/users/{id}");
        return profile?.AccountStatus;
    }

    private async Task<string> SendInvitationAgainAsync(int id, string email)
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        await AssertStatusAsync(HttpStatusCode.NoContent, dispatcher.PostAsync($"/api/v1/users/{id}/invitation", null));
        return await api.ReadLatestLinkTokenAsync(email);
    }

    // The application reads the system clock, so the stored deadline moves instead.
    private async Task ExpireLinksAsync(int id)
        => Assert.Equal(1, await api.WithDbAsync(db => db.PasswordResetTokens.Where(item => item.UserId == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)))));

    private static async Task AssertStatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        await ApiAssert.StatusAsync(expected, response);
    }

    private static async Task AssertLinkRejectedAsync(Browser browser, string token, string reason)
    {
        using var response = await browser.SetPasswordAsync(token, "Password of somebody else 1!");
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.StartsWith(reason, JsonSerializer.Deserialize<string>(await response.Content.ReadAsStringAsync()));
    }

    // Keeps the session cookie and the access token like the web application does.
    private sealed class Browser(HttpClient client) : IDisposable
    {
        internal async Task<HttpResponseMessage> LoginAsync(string email, string password)
        {
            var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
            UseToken(response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<LoginResponseDto>())?.Token : null);
            return response;
        }

        internal async Task<HttpResponseMessage> RenewSessionAsync()
        {
            var response = await client.PostAsync("/api/v1/auth/refresh", null);
            UseToken(response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<RefreshTokenResponseDto>())?.Token : null);
            return response;
        }

        internal async Task<HttpResponseMessage> LogoutAsync()
        {
            UseToken(null);
            return await client.PostAsync("/api/v1/auth/logout", null);
        }

        internal Task<HttpResponseMessage> SetPasswordAsync(string token, string password)
            => client.PostAsJsonAsync("/api/v1/auth/reset-password", new ResetPasswordRequest(token, password));

        internal Task<HttpResponseMessage> ForgotPasswordAsync(string email)
            => client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(email));

        internal Task<HttpResponseMessage> OpenOwnProfileAsync() => client.GetAsync("/api/v1/users/me");

        internal async Task<string?> ReadOwnEmailAsync()
        {
            using var response = await OpenOwnProfileAsync();
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
            return (await response.Content.ReadFromJsonAsync<UserProfileDto>())?.Email;
        }

        public void Dispose() => client.Dispose();

        private void UseToken(string? token)
            => client.DefaultRequestHeaders.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
    }
}
