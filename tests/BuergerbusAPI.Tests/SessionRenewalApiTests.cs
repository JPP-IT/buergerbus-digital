using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// Every renewal replaces the session cookie. A browser may still send the previous one when an answer
// got lost on the way or a second tab loads at the same moment.
[Trait("Bereich", "Anmeldung")]
[Trait("Anforderung", "F01")]
public sealed class SessionRenewalApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    [MariaDbFact]
    public async Task LostAnswerKeepsAllDevicesLoggedIn()
    {
        var (_, email) = await api.CreateExtraAccountAsync();
        var laptop = await LoginAsync(email);
        var phone = await LoginAsync(email);
        var lost = await RenewAsync(laptop);
        Assert.NotNull(lost);

        var renewed = await RenewAsync(laptop);

        Assert.NotNull(renewed);
        Assert.NotNull(await RenewAsync(renewed));
        // Two tabs: either of the two cookies may be the one that the browser keeps.
        Assert.NotNull(await RenewAsync(lost));
        Assert.NotNull(await RenewAsync(phone));
    }

    // Somebody else may have copied the cookie, so this ends all sessions of the account.
    [MariaDbFact]
    public async Task PreviousCookieEndsAllSessionsAfterOneMinute()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        var laptop = await LoginAsync(email);
        var phone = await LoginAsync(email);
        var renewed = await RenewAsync(laptop);
        Assert.NotNull(renewed);
        await LetTimePassAsync(id, TimeSpan.FromSeconds(61));

        Assert.Null(await RenewAsync(laptop));

        Assert.Null(await RenewAsync(renewed));
        Assert.Null(await RenewAsync(phone));
    }

    [MariaDbFact]
    public async Task UsingThePreviousCookieDoesNotExtendTheMinute()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        var laptop = await LoginAsync(email);
        Assert.NotNull(await RenewAsync(laptop));
        await LetTimePassAsync(id, TimeSpan.FromSeconds(40));
        Assert.NotNull(await RenewAsync(laptop));
        await LetTimePassAsync(id, TimeSpan.FromSeconds(40));

        Assert.Null(await RenewAsync(laptop));
    }

    [MariaDbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreviousCookieDoesNotWorkAfterLogout(bool answerWasLost)
    {
        var (_, email) = await api.CreateExtraAccountAsync();
        var first = await LoginAsync(email);
        var current = await RenewAsync(first);
        if (answerWasLost)
            current = await RenewAsync(first);
        Assert.NotNull(current);
        using (var client = CreateClient(current))
        using (var logout = await client.PostAsync("/api/v1/auth/logout", null))
            await ApiAssert.StatusAsync(HttpStatusCode.NoContent, logout);

        Assert.Null(await RenewAsync(first));
    }

    private async Task<string> LoginAsync(string email)
    {
        using var client = api.CreateAnonymousClient();
        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, SeededApiFixture.Password));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return ReadCookie(response);
    }

    // Returns the new cookie, or null if the session is over.
    private async Task<string?> RenewAsync(string cookie)
    {
        using var client = CreateClient(cookie);
        using var response = await client.PostAsync("/api/v1/auth/refresh", null);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            return null;

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return ReadCookie(response);
    }

    private HttpClient CreateClient(string cookie)
    {
        var client = api.CreateAnonymousClient();
        client.DefaultRequestHeaders.Add("Cookie", cookie);
        return client;
    }

    private static string ReadCookie(HttpResponseMessage response)
        => response.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith("buergerbus_refresh=", StringComparison.Ordinal)).Split(';')[0];

    // The application reads the system clock, so the stored time moves instead.
    private Task<int> LetTimePassAsync(int userId, TimeSpan elapsed)
        => api.WithDbAsync(async db =>
        {
            var replaced = await db.RefreshSessions.Where(item => item.UserId == userId && item.RevokedAtUtc != null).ToListAsync();
            replaced.ForEach(item => item.RevokedAtUtc -= elapsed);
            return await db.SaveChangesAsync();
        });
}
