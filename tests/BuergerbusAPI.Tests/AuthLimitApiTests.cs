using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// Strict per account and client address and per link, generous for one address in total, because a
// training room or an office shares one.
[Trait("Bereich", "Anmeldung")]
[Trait("Anforderung", "F01")]
public sealed class AuthLimitApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string LoginPath = "/api/v1/auth/login";
    private const string ForgotPasswordPath = "/api/v1/auth/forgot-password";
    private const string ResetPasswordPath = "/api/v1/auth/reset-password";
    private const string NewPassword = "Own new password 1!";
    private const string WrongPassword = "Wrong password 1!";

    [MariaDbFact]
    public async Task ManyPeopleBehindOneAddressCanLogIn()
    {
        using var room = api.CreateAnonymousClient();
        for (var person = 0; person < 8; person++)
        {
            var (_, email) = await api.CreateExtraAccountAsync();
            using var login = await room.PostAsJsonAsync(LoginPath, new LoginRequest(email, SeededApiFixture.Password));
            await ApiAssert.StatusAsync(HttpStatusCode.OK, login);
        }
    }

    [MariaDbFact]
    public async Task ManyPeopleBehindOneAddressCanActivateTheirAccounts()
    {
        using var room = api.CreateAnonymousClient();
        for (var person = 0; person < 8; person++)
        {
            var (_, _, invitation) = await api.InviteAsync();
            using var accepted = await room.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(invitation, NewPassword));
            await ApiAssert.StatusAsync(HttpStatusCode.OK, accepted);
        }
    }

    [MariaDbFact]
    public async Task ManyPeopleBehindOneAddressCanRequestAResetLink()
    {
        using var room = api.CreateAnonymousClient();
        for (var person = 0; person < 8; person++)
        {
            var (_, email) = await api.CreateExtraAccountAsync();
            using var requested = await room.PostAsJsonAsync(ForgotPasswordPath, new ForgotPasswordRequest(email));
            await ApiAssert.StatusAsync(HttpStatusCode.OK, requested);
        }
    }

    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LoginAttemptsCountPerAccountAndAddress(bool known)
    {
        using var client = api.CreateAnonymousClient();
        var email = known ? (await api.CreateExtraAccountAsync()).Email : $"unbekannt-{Guid.NewGuid():N}@example.invalid";
        string[] spellings = [email, email.ToUpperInvariant(), $" {email} ", email, email];
        foreach (var spelling in spellings)
            using (var rejected = await client.PostAsJsonAsync(LoginPath, new LoginRequest(spelling, WrongPassword)))
                await ApiAssert.StatusAsync(HttpStatusCode.Unauthorized, rejected);

        using var limited = await client.PostAsJsonAsync(LoginPath, new LoginRequest(email, SeededApiFixture.Password));

        await AssertLimitedAsync(limited, "eine Minute");
    }

    // Otherwise anybody could lock somebody else out by typing wrong passwords for their address.
    [MariaDbFact]
    public async Task WrongLoginsFromOneAddressDoNotLockTheAccountElsewhere()
    {
        var (_, email) = await api.CreateExtraAccountAsync();
        using var stranger = api.CreateAnonymousClient();
        foreach (var letter in "eéèêëēĕėęě")
            for (var attempt = 0; attempt < 6; attempt++)
                using (await stranger.PostAsJsonAsync(LoginPath, new LoginRequest(Accented(email, letter), WrongPassword))) { }

        using var own = await PostFromNewAddressAsync(LoginPath, new LoginRequest(email, SeededApiFixture.Password));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, own);
    }

    [MariaDbFact]
    public async Task ManyAddressesTogetherGiveNoUnlimitedGuesses()
    {
        var (_, email) = await api.CreateExtraAccountAsync();
        await Task.WhenAll(Enumerable.Range(0, 12).Select(async _ =>
        {
            using var client = api.CreateAnonymousClient();
            for (var attempt = 0; attempt < 5; attempt++)
                using (var rejected = await client.PostAsJsonAsync(LoginPath, new LoginRequest(email, WrongPassword)))
                    await ApiAssert.StatusAsync(HttpStatusCode.Unauthorized, rejected);
        }));

        // The answer does not change, otherwise it would reveal that the account exists.
        using var blocked = await PostFromNewAddressAsync(LoginPath, new LoginRequest(email, SeededApiFixture.Password));
        await ApiAssert.StatusAsync(HttpStatusCode.Unauthorized, blocked);
    }

    [MariaDbFact]
    public async Task OtherAccountsStayUsableWhileOneIsLimited()
    {
        var (_, limitedEmail) = await api.CreateExtraAccountAsync();
        var (_, otherEmail) = await api.CreateExtraAccountAsync();
        using var client = api.CreateAnonymousClient();
        for (var attempt = 0; attempt < 6; attempt++)
            using (await client.PostAsJsonAsync(LoginPath, new LoginRequest(limitedEmail, WrongPassword))) { }

        using var other = await client.PostAsJsonAsync(LoginPath, new LoginRequest(otherEmail, SeededApiFixture.Password));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, other);
    }

    // The database treats "é" and "e" as equal, so one account can be addressed in many spellings.
    [MariaDbFact]
    public async Task OtherSpellingsOfAnAddressGiveNoUnlimitedGuesses()
    {
        var (_, email) = await api.CreateExtraAccountAsync();
        using var client = api.CreateAnonymousClient();
        using (var accented = await client.PostAsJsonAsync(LoginPath, new LoginRequest(Accented(email, 'é'), SeededApiFixture.Password)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, accented);

        foreach (var letter in "èêë")
            for (var attempt = 0; attempt < 4; attempt++)
                using (var rejected = await client.PostAsJsonAsync(LoginPath, new LoginRequest(Accented(email, letter), WrongPassword)))
                    await ApiAssert.StatusAsync(HttpStatusCode.Unauthorized, rejected);

        using var blocked = await client.PostAsJsonAsync(LoginPath, new LoginRequest(email, SeededApiFixture.Password));
        await ApiAssert.StatusAsync(HttpStatusCode.Unauthorized, blocked);
    }

    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResetRequestsCountPerAccountAndAddress(bool known)
    {
        using var client = api.CreateAnonymousClient();
        var email = known ? (await api.CreateExtraAccountAsync()).Email : $"unbekannt-{Guid.NewGuid():N}@example.invalid";
        string[] spellings = [email, email.ToUpperInvariant(), $" {email} "];
        foreach (var spelling in spellings)
            using (var requested = await client.PostAsJsonAsync(ForgotPasswordPath, new ForgotPasswordRequest(spelling)))
                await ApiAssert.StatusAsync(HttpStatusCode.OK, requested);

        using var limited = await client.PostAsJsonAsync(ForgotPasswordPath, new ForgotPasswordRequest(email));

        await AssertLimitedAsync(limited, "15 Minuten");
        Assert.Equal(known ? 3 : 0, await CountMailsAsync(email));
    }

    // Anybody can ask for a link for somebody else's address. The mails all go to that person, so each
    // of the links has to work, also after the limit for the account is reached.
    [MariaDbFact]
    public async Task ResetRequestsFromElsewhereLeaveTheOwnLinkValid()
    {
        var (_, email) = await api.CreateExtraAccountAsync();
        using var own = api.CreateAnonymousClient();
        using (var requested = await own.PostAsJsonAsync(ForgotPasswordPath, new ForgotPasswordRequest(email)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, requested);
        var link = await api.ReadLatestLinkTokenAsync(email);
        for (var stranger = 0; stranger < 7; stranger++)
            using (var requested = await PostFromNewAddressAsync(ForgotPasswordPath, new ForgotPasswordRequest(email)))
                await ApiAssert.StatusAsync(HttpStatusCode.OK, requested);
        Assert.Equal(6, await CountMailsAsync(email));
        var latest = await api.ReadLatestLinkTokenAsync(email);

        using var accepted = await own.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(link, NewPassword));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, accepted);
        // Once the password is set, the other links are used up.
        using var second = await own.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(latest, NewPassword));
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, second);
    }

    [MariaDbFact]
    public async Task OtherSpellingsOfAnAddressGiveNoUnlimitedResetMails()
    {
        var (_, email) = await api.CreateExtraAccountAsync();
        foreach (var letter in "éèêë")
            for (var attempt = 0; attempt < 3; attempt++)
                using (var requested = await PostFromNewAddressAsync(ForgotPasswordPath, new ForgotPasswordRequest(Accented(email, letter))))
                    await ApiAssert.StatusAsync(HttpStatusCode.OK, requested);

        Assert.Equal(6, await CountMailsAsync(email));
    }

    [MariaDbFact]
    public async Task AttemptsCountPerLinkFromAllAddresses()
    {
        var (_, _, invitation) = await api.InviteAsync();
        using (var accepted = await PostFromNewAddressAsync(ResetPasswordPath, new ResetPasswordRequest(invitation, NewPassword)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, accepted);
        for (var attempt = 0; attempt < 4; attempt++)
            using (var used = await PostFromNewAddressAsync(ResetPasswordPath, new ResetPasswordRequest(invitation, NewPassword)))
                await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, used);

        using var limited = await PostFromNewAddressAsync(ResetPasswordPath, new ResetPasswordRequest(invitation, NewPassword));

        await AssertLimitedAsync(limited, "15 Minuten");
    }

    [MariaDbTheory]
    [InlineData(LoginPath, "eine Minute")]
    [InlineData(ForgotPasswordPath, "15 Minuten")]
    [InlineData(ResetPasswordPath, "15 Minuten")]
    public async Task OneAddressIsLimitedAfterSixtyAttempts(string path, string wait)
    {
        using var client = api.CreateAnonymousClient();
        for (var attempt = 0; attempt < 60; attempt++)
            using (var response = await client.PostAsJsonAsync(path, new { }))
                await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);

        using (var limited = await client.PostAsJsonAsync(path, new { }))
            await AssertLimitedAsync(limited, wait);

        using var other = await PostFromNewAddressAsync(path, new { });
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, other);
    }

    // An IPv6 connection usually has a whole /64 network and can change its address at any time.
    [MariaDbTheory]
    [InlineData("2001:db8:1:2::{0:x}", "2001:db8:1:3::1")]
    [InlineData("2001:db8:1:4:{0:x}:1:1:1", "2001:db8:2:4::1")]
    [InlineData("::ffff:198.51.100.7", "::ffff:198.51.100.8")]
    public async Task OneConnectionIsLimitedWhateverItsAddress(string addresses, string otherConnection)
    {
        for (var attempt = 1; attempt <= 60; attempt++)
            using (var response = await PostAsync(string.Format(addresses, attempt)))
                await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);

        // The same IPv4 address may arrive in either notation.
        using (var limited = await PostAsync(string.Format(addresses, 61).Replace("::ffff:", "")))
            await AssertLimitedAsync(limited, "15 Minuten");

        using var other = await PostAsync(otherConnection);
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, other);

        async Task<HttpResponseMessage> PostAsync(string address)
        {
            using var client = api.Host.CreateApiClient(IPAddress.Parse(address));
            return await client.PostAsJsonAsync(ForgotPasswordPath, new { });
        }
    }

    private static string Accented(string email, char letter) => $"{letter}{email[1..]}";

    private async Task<HttpResponseMessage> PostFromNewAddressAsync<T>(string path, T body)
    {
        using var client = api.CreateAnonymousClient();
        return await client.PostAsJsonAsync(path, body);
    }

    private Task<int> CountMailsAsync(string email)
        => api.WithDbAsync(db => db.EmailOutbox.CountAsync(item => item.Recipient == email));

    private static async Task AssertLimitedAsync(HttpResponseMessage response, string wait)
    {
        await ApiAssert.StatusAsync(HttpStatusCode.TooManyRequests, response);
        var longest = wait == "eine Minute" ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(15);
        Assert.InRange(response.Headers.RetryAfter?.Delta ?? TimeSpan.Zero, TimeSpan.FromSeconds(1), longest);
        Assert.Equal($"Zu viele Versuche. Bitte warte {wait} und versuche es dann noch einmal.",
            JsonSerializer.Deserialize<string>(await response.Content.ReadAsStringAsync()));
    }
}
