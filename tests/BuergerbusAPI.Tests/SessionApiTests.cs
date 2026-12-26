using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace BuergerbusAPI.Tests;

// Every renewal replaces the session cookie. A browser may still send the previous one when an answer
// got lost on the way or a second tab loads at the same moment.
[Trait("Bereich", "Anmeldung")]
[Trait("Anforderung", "F01")]
public sealed class SessionApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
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

    // If a logout arrives at the same moment as a renewal, the replaced session may end up marked as logged out.
    [MariaDbFact]
    public async Task PreviousCookieEndsAllSessionsEvenIfMarkedAsLoggedOut()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        var laptop = await LoginAsync(email);
        var renewed = await RenewAsync(laptop);
        Assert.NotNull(renewed);
        await api.WithDbAsync(async db =>
        {
            var replaced = await db.RefreshSessions.SingleAsync(item => item.UserId == id && item.RevokedAtUtc != null);
            replaced.RevokedReason = "logout";
            return await db.SaveChangesAsync();
        });
        await LetTimePassAsync(id, TimeSpan.FromSeconds(61));

        Assert.Null(await RenewAsync(laptop));

        Assert.Null(await RenewAsync(renewed));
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
        var laptop = await LoginAsync(email);
        var phone = await LoginAsync(email);
        var current = await RenewAsync(laptop);
        if (answerWasLost)
            current = await RenewAsync(laptop);
        Assert.NotNull(current);

        await LogoutAsync(current);

        Assert.Null(await RenewAsync(laptop));
        Assert.NotNull(await RenewAsync(phone));
    }

    [MariaDbFact]
    public async Task LogoutWithThePreviousCookieEndsTheRenewedSession()
    {
        var (_, email) = await api.CreateExtraAccountAsync();
        var laptop = await LoginAsync(email);
        var phone = await LoginAsync(email);
        var lost = await RenewAsync(laptop);
        Assert.NotNull(lost);

        await LogoutAsync(laptop);

        Assert.Null(await RenewAsync(laptop));
        Assert.Null(await RenewAsync(lost));
        Assert.NotNull(await RenewAsync(phone));
    }

    // The access token is still in another tab or was copied. It must not outlive the logout.
    [MariaDbFact]
    public async Task LogoutAlsoEndsTheAccessTokensOfThisDevice()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        using var phone = await api.LoginAsync(email, SeededApiFixture.Password);
        using var laptop = await api.LoginAsync(email, SeededApiFixture.Password);
        using var laptopSecondTab = api.CreateAnonymousClient();
        using (var renewed = await laptop.PostAsync("/api/v1/auth/refresh", null))
            laptopSecondTab.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
                (await renewed.Content.ReadFromJsonAsync<RefreshTokenResponseDto>())!.Token);
        await AssertProfileAsync(HttpStatusCode.OK, laptop, laptopSecondTab, phone);

        laptop.DefaultRequestHeaders.Authorization = null;
        using (var loggedOut = await laptop.PostAsync("/api/v1/auth/logout", null))
            await ApiAssert.StatusAsync(HttpStatusCode.NoContent, loggedOut);

        await AssertProfileAsync(HttpStatusCode.Unauthorized, laptopSecondTab);
        await AssertProfileAsync(HttpStatusCode.OK, phone);
        Assert.Equal(1, await api.WithDbAsync(db => db.AuditLogs.CountAsync(item => item.Action == "Logout" && item.UserId == id)));
    }

    // For example a second tab that is still loading. Whatever comes first, afterwards nobody is logged in.
    [MariaDbFact]
    public async Task ALogoutCountsEvenIfTheSessionIsRenewedAtTheSameMoment()
    {
        for (var round = 0; round < 25; round++)
        {
            var (id, email) = await api.CreateExtraAccountAsync();
            var laptop = await LoginAsync(email);

            var renewal = RenewAsync(laptop);
            await Task.WhenAll(renewal, LogoutAsync(laptop));

            Assert.Equal(0, await OpenSessionsAsync(id));
            if (await renewal is { } renewed)
                Assert.Null(await RenewAsync(renewed));
        }
    }

    // The browser has only one cookie, and logging out ends the login that it belongs to.
    [MariaDbFact]
    public async Task LoggingInAgainReplacesTheFormerLoginOfThisBrowser()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        using var phone = await api.LoginAsync(email, SeededApiFixture.Password);
        using var laptop = await api.LoginAsync(email, SeededApiFixture.Password);
        using (var secondTab = await laptop.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, SeededApiFixture.Password)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, secondTab);

        await AssertProfileAsync(HttpStatusCode.Unauthorized, laptop);
        await AssertProfileAsync(HttpStatusCode.OK, phone);
        Assert.Equal(2, await OpenSessionsAsync(id));

        // A wrong password changes nothing.
        using (var rejected = await laptop.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "Wrong password 1!")))
            await ApiAssert.StatusAsync(HttpStatusCode.Unauthorized, rejected);
        Assert.Equal(2, await OpenSessionsAsync(id));
    }

    // While a new password is saved, another device can still have read the account from before.
    [MariaDbFact]
    public async Task ATokenIsOnlyAsValidAsItsSession()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        await LoginAsync(email);
        var token = await api.WithScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            var session = await db.RefreshSessions.AsNoTracking().SingleAsync(item => item.UserId == id);
            await db.Benutzer.Where(user => user.Id == id).ExecuteUpdateAsync(set => set.SetProperty(user => user.AuthVersion, user => user.AuthVersion + 1));
            return await services.GetRequiredService<JwtService>().CreateTokenAsync(session);
        });
        using var client = api.CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        await AssertProfileAsync(HttpStatusCode.Unauthorized, client);
    }

    [MariaDbFact]
    public async Task ACopiedCookieAlsoEndsTheAccessTokens()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        using var phone = await api.LoginAsync(email, SeededApiFixture.Password);
        var copied = await LoginAsync(email);
        Assert.NotNull(await RenewAsync(copied));
        await LetTimePassAsync(id, TimeSpan.FromSeconds(61));

        Assert.Null(await RenewAsync(copied));

        await AssertProfileAsync(HttpStatusCode.Unauthorized, phone);
    }

    [MariaDbFact]
    public async Task ChangingTheOwnRolesKeepsThisDeviceLoggedIn()
    {
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.AdminRole);
        using var laptop = await api.LoginAsync(email, SeededApiFixture.Password);
        using var phone = await api.LoginAsync(email, SeededApiFixture.Password);

        using var changed = await laptop.PutAsJsonAsync($"/api/v1/users/{id}/roles", new UpdateRolesRequest([AuthUtils.AdminRole, AuthUtils.DisponentRole], null));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, changed);
        laptop.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await changed.Content.ReadFromJsonAsync<UserRolesDto>())!.NewToken);
        await AssertProfileAsync(HttpStatusCode.OK, laptop);
        await AssertProfileAsync(HttpStatusCode.Unauthorized, phone);
        using var renewed = await laptop.PostAsync("/api/v1/auth/refresh", null);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, renewed);
    }

    // Whoever knows the old password is out, the person who changed it goes on working.
    [MariaDbFact]
    public async Task ChangingTheOwnPasswordKeepsOnlyThisDeviceLoggedIn()
    {
        var (_, email) = await api.CreateExtraAccountAsync(AuthUtils.AdminRole);
        using var laptop = await api.LoginAsync(email, SeededApiFixture.Password);
        using var phone = await api.LoginAsync(email, SeededApiFixture.Password);
        var elsewhere = await LoginAsync(email);

        using var changed = await laptop.PostAsJsonAsync("/api/v1/auth/change-password",
            new ChangePasswordRequest(SeededApiFixture.Password, "Changed password 1!"));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, changed);
        await AssertProfileAsync(HttpStatusCode.Unauthorized, laptop);
        laptop.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await changed.Content.ReadFromJsonAsync<ChangePasswordResponse>())!.NewToken);
        await AssertProfileAsync(HttpStatusCode.OK, laptop);
        // With the same roles as before.
        using var settings = await laptop.GetAsync("/api/v1/admin/settings");
        await ApiAssert.StatusAsync(HttpStatusCode.OK, settings);
        await AssertProfileAsync(HttpStatusCode.Unauthorized, phone);
        Assert.Null(await RenewAsync(elsewhere));
        using var renewed = await laptop.PostAsync("/api/v1/auth/refresh", null);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, renewed);
    }

    // That takes no password, so the thirty days still count from the login.
    [MariaDbTheory]
    [InlineData(20, 10)]
    [InlineData(31, 0)]
    public async Task ChangingTheOwnRolesDoesNotExtendTheLogin(int daysOld, int daysLeft)
    {
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.AdminRole);
        using var laptop = await api.LoginAsync(email, SeededApiFixture.Password);
        await LogInEarlierAsync(id, daysOld);

        using var changed = await laptop.PutAsJsonAsync($"/api/v1/users/{id}/roles", new UpdateRolesRequest([AuthUtils.AdminRole, AuthUtils.DisponentRole], null));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, changed);
        Assert.Equal(daysLeft > 0, (await changed.Content.ReadFromJsonAsync<UserRolesDto>())!.NewToken is not null);
        if (daysLeft > 0)
            await AssertNewestSessionEndsAsync(id, daysLeft);
        using var renewed = await laptop.PostAsync("/api/v1/auth/refresh", null);
        await ApiAssert.StatusAsync(daysLeft > 0 ? HttpStatusCode.OK : HttpStatusCode.Unauthorized, renewed);
        if (daysLeft > 0)
            await AssertNewestSessionEndsAsync(id, daysLeft);
    }

    // The change waits for another one. Meanwhile a second tab logs out, or a copied cookie ends all sessions.
    [MariaDbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangingTheOwnRolesDoesNotContinueALoginThatEndedMeanwhile(bool copiedCookie)
    {
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.AdminRole);
        using var laptop = await api.LoginAsync(email, SeededApiFixture.Password);
        var copied = await LoginAsync(email);
        Assert.NotNull(await RenewAsync(copied));
        await LetTimePassAsync(id, TimeSpan.FromSeconds(61));

        using var changed = await api.WithDbAsync(async db =>
        {
            await using var other = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM Rollen ORDER BY Id FOR UPDATE");
            var waiting = laptop.PutAsJsonAsync($"/api/v1/users/{id}/roles", new UpdateRolesRequest([AuthUtils.AdminRole, AuthUtils.DisponentRole], null));
            await SeededApiFixture.SomebodyWaitsAsync(db);
            if (copiedCookie)
                Assert.Null(await RenewAsync(copied));
            else
                using (var loggedOut = await laptop.PostAsync("/api/v1/auth/logout", null))
                    await ApiAssert.StatusAsync(HttpStatusCode.NoContent, loggedOut);
            await other.CommitAsync();
            return await waiting;
        });

        await ApiAssert.StatusAsync(HttpStatusCode.OK, changed);
        Assert.Null((await changed.Content.ReadFromJsonAsync<UserRolesDto>())!.NewToken);
        Assert.Equal(0, await OpenSessionsAsync(id));
    }

    [MariaDbFact]
    public async Task SavingTheOwnRolesUnchangedStartsNoSecondLogin()
    {
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.AdminRole);
        using var laptop = await api.LoginAsync(email, SeededApiFixture.Password);

        using var saved = await laptop.PutAsJsonAsync($"/api/v1/users/{id}/roles", new UpdateRolesRequest([AuthUtils.AdminRole], null));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        Assert.Null((await saved.Content.ReadFromJsonAsync<UserRolesDto>())!.NewToken);
        await AssertProfileAsync(HttpStatusCode.OK, laptop);
        Assert.Equal(1, await OpenSessionsAsync(id));
    }

    // A device that was logged out still sends its old cookie when somebody opens it.
    [MariaDbFact]
    public async Task AfterANewPasswordBothDevicesStayLoggedIn()
    {
        const string password = "Own new password 1!";
        var (id, email) = await api.CreateExtraAccountAsync();
        var oldLaptop = await LoginAsync(email);
        var oldPhone = await LoginAsync(email);
        await ResetPasswordAsync(email, password);
        await LetTimePassAsync(id, TimeSpan.FromSeconds(61));

        var phone = await LoginAsync(email, password);
        Assert.Null(await RenewAsync(oldLaptop));
        var laptop = await LoginAsync(email, password);
        Assert.Null(await RenewAsync(oldPhone));

        Assert.NotNull(await RenewAsync(phone));
        Assert.NotNull(await RenewAsync(laptop));
    }

    [MariaDbFact]
    public async Task AfterACopiedCookieBothDevicesStayLoggedIn()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        var copied = await LoginAsync(email);
        var oldPhone = await LoginAsync(email);
        var oldLaptop = await RenewAsync(copied);
        Assert.NotNull(oldLaptop);
        await LetTimePassAsync(id, TimeSpan.FromSeconds(61));
        Assert.Null(await RenewAsync(copied));
        await LetTimePassAsync(id, TimeSpan.FromSeconds(61));

        var phone = await LoginAsync(email);
        Assert.Null(await RenewAsync(oldLaptop));
        var laptop = await LoginAsync(email);
        Assert.Null(await RenewAsync(oldPhone));

        Assert.NotNull(await RenewAsync(phone));
        Assert.NotNull(await RenewAsync(laptop));
    }

    [MariaDbFact]
    public async Task NewPasswordLeavesOtherAccountsLoggedIn()
    {
        var (_, email) = await api.CreateExtraAccountAsync();
        var (_, otherEmail) = await api.CreateExtraAccountAsync();
        var other = await LoginAsync(otherEmail);

        await ResetPasswordAsync(email, "Own new password 1!");

        Assert.NotNull(await RenewAsync(other));
    }

    // Each renewal counts fourteen days from now, but whoever has the cookie cannot renew it forever.
    [MariaDbTheory]
    [InlineData(15, 14)]
    [InlineData(16, 14)]
    [InlineData(20, 10)]
    [InlineData(29, 1)]
    [InlineData(31, 0)]
    public async Task ALoginEndsAfterThirtyDays(int daysOld, int daysLeft)
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        var laptop = await RenewAsync(await LoginAsync(email));
        Assert.NotNull(laptop);
        var phone = await LoginAsync(email);
        await api.WithDbAsync(async db =>
        {
            var family = await db.RefreshSessions.Where(item => item.UserId == id && item.RevokedAtUtc != null).Select(item => item.FamilyId).SingleAsync();
            return await db.RefreshSessions.Where(item => item.FamilyId == family)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.CreatedAtUtc, item => item.CreatedAtUtc.AddDays(-daysOld)));
        });

        var renewed = await RenewAsync(laptop);

        Assert.Equal(daysLeft > 0, renewed is not null);
        if (renewed is not null)
            await AssertNewestSessionEndsAsync(id, daysLeft);

        // The other devices have their own thirty days.
        Assert.NotNull(await RenewAsync(phone));
    }

    // The database returns times without a kind. The cookie would take them for the local time of the server.
    [MariaDbFact]
    public async Task TheEndOfALoginIsInUtc()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        var cookie = await LoginAsync(email);
        await LogInEarlierAsync(id, 20);

        var renewed = await api.WithScopeAsync(services => services.GetRequiredService<RefreshSessionService>().RotateAsync(cookie.Split('=', 2)[1]));

        Assert.NotNull(renewed);
        Assert.Equal(DateTimeKind.Utc, renewed.Value.New.ExpiresAtUtc.Kind);
    }

    [MariaDbTheory]
    [InlineData(14 * 24 - 1, true)]
    [InlineData(14 * 24 + 1, false)]
    public async Task SessionEndsAfterFourteenDays(int hoursLater, bool stillOpen)
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        var laptop = await LoginAsync(email);
        await api.WithDbAsync(async db =>
        {
            var session = await db.RefreshSessions.SingleAsync(item => item.UserId == id);
            session.ExpiresAtUtc -= TimeSpan.FromHours(hoursLater);
            return await db.SaveChangesAsync();
        });

        Assert.Equal(stillOpen, await RenewAsync(laptop) is not null);
    }

    [MariaDbTheory]
    [InlineData("10", HttpStatusCode.OK)]
    [InlineData("-1", HttpStatusCode.Unauthorized)]
    public async Task AccessTokenEndsAfterItsLifetime(string minutes, HttpStatusCode expected)
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        await LoginAsync(email);
        var token = await api.WithScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            return await new JwtService(
                new ConfigurationBuilder().AddConfiguration(services.GetRequiredService<IConfiguration>())
                    .AddInMemoryCollection([new("JWT_EXPIRES_MINUTES", minutes)]).Build(),
                db).CreateTokenAsync(await db.RefreshSessions.SingleAsync(item => item.UserId == id));
        });
        using var client = api.CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var profile = await client.GetAsync("/api/v1/users/me");

        await ApiAssert.StatusAsync(expected, profile);
    }

    [MariaDbTheory]
    [InlineData(SecurityAlgorithms.HmacSha256, HttpStatusCode.OK)]
    [InlineData(SecurityAlgorithms.HmacSha384, HttpStatusCode.Unauthorized)]
    public async Task OnlyTheOwnSignatureMethodCounts(string method, HttpStatusCode expected)
    {
        var (_, email) = await api.CreateExtraAccountAsync();
        using var client = await api.LoginAsync(email, SeededApiFixture.Password);
        var own = new JwtSecurityTokenHandler().ReadJwtToken(client.DefaultRequestHeaders.Authorization!.Parameter);
        var key = await api.WithScopeAsync(services => Task.FromResult(new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes(services.GetRequiredService<IConfiguration>()["JWT_SECRET"]!))));
        var signedAgain = new JwtSecurityToken(new JwtHeader(new SigningCredentials(key, method)), own.Payload);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(signedAgain));

        await AssertProfileAsync(expected, client);
    }

    [MariaDbFact]
    public async Task SessionCookieIsProtected()
    {
        var (_, email) = await api.CreateExtraAccountAsync();
        using var client = api.CreateAnonymousClient();

        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, SeededApiFixture.Password));

        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie")).ToLowerInvariant().Split("; ");
        // With this prefix the browser takes the cookie only over an encrypted connection.
        Assert.StartsWith("__secure-buergerbus_refresh=", cookie[0]);
        Assert.Contains("httponly", cookie);
        Assert.Contains("secure", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Contains("path=/api/v1/auth", cookie);
        Assert.Contains(cookie, part => part.StartsWith("expires=", StringComparison.Ordinal));
    }

    private Task<int> OpenSessionsAsync(int userId)
        => api.WithDbAsync(db => db.RefreshSessions.CountAsync(item => item.UserId == userId && item.RevokedAtUtc == null));

    private Task<int> LogInEarlierAsync(int userId, int days)
        => api.WithDbAsync(db => db.RefreshSessions.Where(item => item.UserId == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.CreatedAtUtc, item => item.CreatedAtUtc.AddDays(-days))));

    private async Task AssertNewestSessionEndsAsync(int userId, int daysLeft)
    {
        var end = await api.WithDbAsync(db => db.RefreshSessions.Where(item => item.UserId == userId).OrderByDescending(item => item.CreatedAtUtc).Select(item => item.ExpiresAtUtc).FirstAsync());
        Assert.InRange(end, DateTime.UtcNow.AddDays(daysLeft).AddMinutes(-5), DateTime.UtcNow.AddDays(daysLeft));
    }

    private static async Task AssertProfileAsync(HttpStatusCode expected, params HttpClient[] clients)
    {
        foreach (var client in clients)
            using (var profile = await client.GetAsync("/api/v1/users/me"))
                await ApiAssert.StatusAsync(expected, profile);
    }

    private async Task<string> LoginAsync(string email, string password = SeededApiFixture.Password)
    {
        using var client = api.CreateAnonymousClient();
        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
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

    private async Task LogoutAsync(string cookie)
    {
        using var client = CreateClient(cookie);
        using var response = await client.PostAsync("/api/v1/auth/logout", null);
        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, response);
    }

    private async Task ResetPasswordAsync(string email, string password)
    {
        using var client = api.CreateAnonymousClient();
        using (var requested = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(email)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, requested);
        var link = await api.ReadLatestLinkTokenAsync(email);
        using var reset = await client.PostAsJsonAsync("/api/v1/auth/reset-password", new ResetPasswordRequest(link, password));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, reset);
    }

    private HttpClient CreateClient(string cookie)
    {
        var client = api.CreateAnonymousClient();
        client.DefaultRequestHeaders.Add("Cookie", cookie);
        return client;
    }

    private static string ReadCookie(HttpResponseMessage response)
        => response.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith("__Secure-buergerbus_refresh=", StringComparison.Ordinal)).Split(';')[0];

    // The application reads the system clock, so the stored time moves instead.
    private Task<int> LetTimePassAsync(int userId, TimeSpan elapsed)
        => api.WithDbAsync(async db =>
        {
            var replaced = await db.RefreshSessions.Where(item => item.UserId == userId && item.RevokedAtUtc != null).ToListAsync();
            replaced.ForEach(item => item.RevokedAtUtc -= elapsed);
            return await db.SaveChangesAsync();
        });
}
