using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// The messages are shown to people as they are, so they have to say what to do next.
[Trait("Bereich", "Anmeldung")]
public sealed class AuthMessageApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string LoginPath = "/api/v1/auth/login";
    private const string ForgotPasswordPath = "/api/v1/auth/forgot-password";
    private const string ResetPasswordPath = "/api/v1/auth/reset-password";
    private const string NewPassword = "Own new password 1!";

    [MariaDbFact]
    public async Task EveryRejectedLoginGetsTheSameMessage()
    {
        var (_, invited, _) = await api.InviteAsync();
        string[] emails =
        [
            TestAccounts.DisponentA.Email, "unbekannt@example.invalid", TestAccounts.ByKey("inaktiv.a").Email, invited
        ];

        var messages = new List<string>();
        foreach (var email in emails)
        {
            using var client = api.CreateAnonymousClient();
            using var response = await client.PostAsJsonAsync(LoginPath, new LoginRequest(email, "Wrong password 1!"));
            await ApiAssert.StatusAsync(HttpStatusCode.Unauthorized, response);
            messages.Add(await response.Content.ReadAsStringAsync());
        }

        Assert.All(messages, message => Assert.Equal("Anmeldung nicht möglich. Bitte prüfe E-Mail-Adresse und Passwort.", message));
    }

    [MariaDbFact]
    public async Task ExpiredInvitationExplainsTheWayOut()
    {
        var (id, _, invitation) = await api.InviteAsync();
        await ExpireLinksAsync(id);

        Assert.Equal("Die Einladung ist abgelaufen. Bitte lass dir eine neue schicken oder nutze „Passwort vergessen“.",
            await RejectedLinkAsync(invitation));
    }

    [MariaDbFact]
    public async Task ExpiredResetLinkExplainsTheWayOut()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        var token = await RequestResetAsync(email);
        await ExpireLinksAsync(id);

        Assert.Equal("Der Link ist abgelaufen. Bitte fordere über „Passwort vergessen“ einen neuen an.",
            await RejectedLinkAsync(token));
    }

    [MariaDbFact]
    public async Task UsedLinkPointsToTheLogin()
    {
        var (_, _, invitation) = await api.InviteAsync();
        using var client = api.CreateAnonymousClient();
        using (var accepted = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(invitation, NewPassword)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, accepted);

        Assert.Equal("Das Passwort wurde schon gesetzt, der Link gilt nicht mehr. Bitte melde dich an oder nutze „Passwort vergessen“.",
            await RejectedLinkAsync(invitation));
    }

    [MariaDbTheory]
    [InlineData("")]
    [InlineData("abgeschnitten")]
    public async Task IncompleteLinkPointsBackToTheMail(string token)
        => Assert.Equal("Der Link ist ungültig. Bitte öffne ihn vollständig aus der neuesten E-Mail.", await RejectedLinkAsync(token));

    [MariaDbTheory]
    [InlineData(LoginPath, 5, 1)]
    [InlineData(ForgotPasswordPath, 3, 15)]
    [InlineData(ResetPasswordPath, 5, 15)]
    public async Task TooManyAttemptsTellHowLongToWait(string path, int allowed, int longestWait)
    {
        using var client = api.CreateAnonymousClient();
        for (var attempt = 0; attempt < allowed; attempt++)
            using (var response = await client.PostAsJsonAsync(path, new { }))
                await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);

        using var limited = await client.PostAsJsonAsync(path, new { });

        await ApiAssert.StatusAsync(HttpStatusCode.TooManyRequests, limited);
        Assert.InRange(limited.Headers.RetryAfter?.Delta ?? TimeSpan.Zero, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(longestWait));
        var wait = longestWait == 1 ? "eine Minute" : $"{longestWait} Minuten";
        Assert.Equal($"Zu viele Versuche. Bitte warte {wait} und versuche es dann noch einmal.", await ReadMessageAsync(limited));
    }

    [MariaDbFact]
    public async Task OwnDriverStatusMessageIsReadable()
    {
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        await api.WithDbAsync(db =>
        {
            db.Fahrer.Add(new Fahrer { BenutzerId = id, Aktiv = false, AngelegtAm = DateTime.UtcNow });
            return db.SaveChangesAsync();
        });
        using var client = await api.LoginAsync(email, SeededApiFixture.Password);

        using var response = await client.PutAsJsonAsync($"/api/v1/users/{id}", new UpdateUserProfileRequest(
            null, null, "Test", null, null, null, null, null, null, null, null, null, new UpdateFahrerProfileRequest(null, true)));

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.Equal("Der Status des eigenen Fahrerprofils kann nicht geändert werden.", await ReadMessageAsync(response));
    }

    private Task<int> ExpireLinksAsync(int userId)
        => api.WithDbAsync(db => db.PasswordResetTokens.Where(item => item.UserId == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ExpiresAt, DateTime.UtcNow.AddMinutes(-1))));

    private async Task<string> RequestResetAsync(string email)
    {
        using var client = api.CreateAnonymousClient();
        using var requested = await client.PostAsJsonAsync(ForgotPasswordPath, new ForgotPasswordRequest(email));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, requested);
        return await api.ReadLatestLinkTokenAsync(email);
    }

    private async Task<string?> RejectedLinkAsync(string token)
    {
        using var client = api.CreateAnonymousClient();
        using var response = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(token, NewPassword));
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        return await ReadMessageAsync(response);
    }

    private static async Task<string?> ReadMessageAsync(HttpResponseMessage response)
        => JsonSerializer.Deserialize<string>(await response.Content.ReadAsStringAsync());
}
