using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Anmeldung")]
[Trait("Anforderung", "F01")]
public sealed class AccountActivationApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string LoginPath = "/api/v1/auth/login";
    private const string ForgotPasswordPath = "/api/v1/auth/forgot-password";
    private const string ResetPasswordPath = "/api/v1/auth/reset-password";
    private const string OwnPassword = "Own new password 1!";

    [MariaDbFact]
    public async Task InvitedAccountBecomesActiveWithItsOwnPassword()
    {
        var (_, email, invitation) = await api.InviteAsync();
        Assert.Equal("invited", await ReadStatusAsync(email));
        using var client = api.CreateAnonymousClient();
        using (var tooEarly = await client.PostAsJsonAsync(LoginPath, new LoginRequest(email, OwnPassword)))
            Assert.Equal(HttpStatusCode.Unauthorized, tooEarly.StatusCode);

        using (var accepted = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(invitation, OwnPassword)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, accepted);

        Assert.Equal("active", await ReadStatusAsync(email));
        using var login = await client.PostAsJsonAsync(LoginPath, new LoginRequest(email, OwnPassword));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [MariaDbFact]
    public async Task InvitedAccountAlsoBecomesActiveThroughPasswordReset()
    {
        var (_, email, _) = await api.InviteAsync();
        using var client = api.CreateAnonymousClient();
        using (var requested = await client.PostAsJsonAsync(ForgotPasswordPath, new ForgotPasswordRequest(email)))
            Assert.Equal(HttpStatusCode.OK, requested.StatusCode);
        var reset = await api.ReadLatestLinkTokenAsync(email);

        using (var accepted = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(reset, OwnPassword)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, accepted);

        Assert.Equal("active", await ReadStatusAsync(email));
    }

    [MariaDbTheory]
    [InlineData("disponent.a", "active")]
    [InlineData("inaktiv.a", "inactive")]
    public async Task DispatcherSeesTheAccountStatus(string accountKey, string expected)
        => Assert.Equal(expected, await ReadStatusAsync(TestAccounts.ByKey(accountKey).Email));

    [MariaDbFact]
    public async Task InvitationCanBeSentAgainAfterItExpired()
    {
        var (id, email, expired) = await api.InviteAsync();
        await api.WithDbAsync(db => db.PasswordResetTokens.Where(item => item.UserId == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ExpiresAt, DateTime.UtcNow.AddMinutes(-1))));

        await SendInvitationAgainAsync(id);

        var invitation = await api.ReadLatestLinkTokenAsync(email);
        Assert.NotEqual(expired, invitation);
        Assert.Contains("7 Tage", await api.ReadLatestMailAsync(email));
        await SetPasswordAsync(expired, HttpStatusCode.BadRequest);
        await SetPasswordAsync(invitation, HttpStatusCode.OK);
        Assert.Equal("active", await ReadStatusAsync(email));
    }

    // The address may belong to somebody who never asked for the account.
    [MariaDbFact]
    public async Task OneAccountGetsOnlyAFewInvitationsInARow()
    {
        var (id, email, _) = await api.InviteAsync();
        for (var round = 0; round < 3; round++)
            await SendInvitationAgainAsync(id);
        var latest = await api.ReadLatestLinkTokenAsync(email);

        using var refused = await (await api.ClientAsync(TestAccounts.AdminA)).PostAsync(InvitationPath(id), null);

        await ApiAssert.StatusAsync(HttpStatusCode.TooManyRequests, refused);
        Assert.StartsWith("Zu viele Versuche. Bitte warte", await refused.Content.ReadFromJsonAsync<string>());
        Assert.Equal(latest, await api.ReadLatestLinkTokenAsync(email));
        await SendInvitationAgainAsync((await api.InviteAsync()).Id);
    }

    // New accounts count as well. Nobody creates that many by hand, but a stolen login could.
    [MariaDbFact]
    public async Task OnePersonSendsOnlySoManyInvitationsInARow()
    {
        var (_, sender) = await api.CreateExtraAccountAsync(AuthUtils.DisponentRole);
        using var dispatcher = await api.LoginAsync(sender, SeededApiFixture.Password);
        Task<HttpResponseMessage> CreateAsync() => dispatcher.PostAsJsonAsync("/api/v1/users", new CreateBenutzerRequest(
            $"Test {Guid.NewGuid():N}", $"{Guid.NewGuid():N}@example.invalid", api.Data.RoleIds[AuthUtils.GastRole], api.Data.InitiativeA));
        var invited = (await api.InviteAsync()).Id;
        for (var count = 0; count < 60; count++)
        {
            using var created = await CreateAsync();
            await ApiAssert.StatusAsync(HttpStatusCode.Created, created);
        }

        var accounts = await api.WithDbAsync(db => db.Benutzer.CountAsync());
        using (var refused = await CreateAsync())
            await ApiAssert.StatusAsync(HttpStatusCode.TooManyRequests, refused);
        using (var refused = await dispatcher.PostAsync(InvitationPath(invited), null))
            await ApiAssert.StatusAsync(HttpStatusCode.TooManyRequests, refused);

        Assert.Equal(accounts, await api.WithDbAsync(db => db.Benutzer.CountAsync()));
        // Everybody else goes on.
        await SendInvitationAgainAsync(invited);
    }

    // Both mails may lie in the mailbox; whichever is opened first has to work, the other one ends with it.
    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EitherInvitationWorksUntilTheAccountIsActive(bool useFirstMail)
    {
        var (id, email, first) = await api.InviteAsync();
        await SendInvitationAgainAsync(id);
        var second = await api.ReadLatestLinkTokenAsync(email);

        await SetPasswordAsync(useFirstMail ? first : second, HttpStatusCode.OK);

        await SetPasswordAsync(useFirstMail ? second : first, HttpStatusCode.BadRequest);
    }

    [MariaDbTheory]
    [InlineData("disponent.a")]
    [InlineData("inaktiv.a")]
    public async Task ActiveAndDeactivatedAccountsGetNoInvitation(string accountKey)
    {
        var email = TestAccounts.ByKey(accountKey).Email;
        var id = await api.WithDbAsync(db => db.Benutzer.Where(item => item.Email == email).Select(item => item.Id).SingleAsync());
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        using var response = await admin.PostAsync(InvitationPath(id), null);

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.False(await HasMailAsync(email));
    }

    [MariaDbFact]
    public async Task DeactivatedInvitedAccountGetsNoFurtherInvitation()
    {
        var (id, email, _) = await api.InviteAsync();
        await SetActiveAsync(id, false);
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        using var response = await admin.PostAsync(InvitationPath(id), null);

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.Equal(1, await api.WithDbAsync(db => db.EmailOutbox.CountAsync(item => item.Recipient == email)));
    }

    [MariaDbFact]
    public async Task AdminSendsInvitationsAgainInOtherInitiatives()
    {
        var (id, email, _) = await api.InviteAsync(TestAccounts.InitiativeB);
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        using var response = await admin.PostAsync(InvitationPath(id), null);

        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, response);
        Assert.Equal(2, await api.WithDbAsync(db => db.EmailOutbox.CountAsync(item => item.Recipient == email)));
    }

    // An older release running against this database sets passwords without an activation date.
    [MariaDbFact]
    public async Task AccountWithPasswordIsActiveEvenWithoutActivationDate()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        await api.WithDbAsync(db => db.Benutzer.Where(item => item.Id == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.AktiviertAm, (DateTime?)null)));
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        Assert.Equal("active", await ReadStatusAsync(email));
        using var response = await admin.PostAsync(InvitationPath(id), null);
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
    }

    [MariaDbTheory]
    [InlineData("admin.a", HttpStatusCode.NoContent)]
    [InlineData("disponent.a", HttpStatusCode.NoContent)]
    [InlineData("disponent.b", HttpStatusCode.NotFound)]
    [InlineData("fahrer.a", HttpStatusCode.Forbidden)]
    [InlineData("gast.a", HttpStatusCode.Forbidden)]
    public async Task OnlyAdminsAndTheOwnDispatcherSendInvitationsAgain(string accountKey, HttpStatusCode expected)
    {
        var (id, email, _) = await api.InviteAsync();
        var client = await api.ClientAsync(TestAccounts.ByKey(accountKey));

        using var response = await client.PostAsync(InvitationPath(id), null);

        await ApiAssert.StatusAsync(expected, response);
        var mails = await api.WithDbAsync(db => db.EmailOutbox.CountAsync(item => item.Recipient == email));
        Assert.Equal(expected == HttpStatusCode.NoContent ? 2 : 1, mails);
    }

    [MariaDbFact]
    public async Task FailedInvitationMailIsNotSentAgainWithItsOldLink()
    {
        var (_, email, _) = await api.InviteAsync();
        var mailId = await api.WithDbAsync(async db =>
        {
            var mail = await db.EmailOutbox.SingleAsync(item => item.Recipient == email);
            mail.Status = "Failed";
            await db.SaveChangesAsync();
            return mail.Id;
        });
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        using var response = await admin.PostAsync($"/api/v1/admin/email/outbox/{mailId}/retry", null);

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.Contains("Einladung erneut senden", await response.Content.ReadAsStringAsync());
    }

    [MariaDbFact]
    public async Task OtherFailedMailsCanStillBeSentAgain()
    {
        var (_, email) = await api.CreateExtraAccountAsync();
        using (var client = api.CreateAnonymousClient())
        using (var requested = await client.PostAsJsonAsync(ForgotPasswordPath, new ForgotPasswordRequest(email)))
            Assert.Equal(HttpStatusCode.OK, requested.StatusCode);
        var mailId = await api.WithDbAsync(async db =>
        {
            var mail = await db.EmailOutbox.SingleAsync(item => item.Recipient == email);
            mail.Status = "Failed";
            await db.SaveChangesAsync();
            return mail.Id;
        });
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        using var response = await admin.PostAsync($"/api/v1/admin/email/outbox/{mailId}/retry", null);

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.Equal("Pending", await api.WithDbAsync(db =>
            db.EmailOutbox.Where(item => item.Id == mailId).Select(item => item.Status).SingleAsync()));
    }

    [MariaDbFact]
    public async Task DeactivatedAccountCannotUseItsInvitation()
    {
        var (id, email, invitation) = await api.InviteAsync();
        await SetActiveAsync(id, false);

        await SetPasswordAsync(invitation, HttpStatusCode.BadRequest);

        Assert.Equal("inactive", await ReadStatusAsync(email));
        await SetActiveAsync(id, true);
        Assert.Equal("invited", await ReadStatusAsync(email));
        await SetPasswordAsync(invitation, HttpStatusCode.OK);
    }

    [MariaDbFact]
    public async Task DeactivatedAccountGetsNoResetMail()
    {
        var account = await api.CreateExtraAccountAsync();
        await SetActiveAsync(account.Id, false);
        using var client = api.CreateAnonymousClient();

        using var requested = await client.PostAsJsonAsync(ForgotPasswordPath, new ForgotPasswordRequest(account.Email));

        // Same neutral answer as for every other address.
        Assert.Equal(HttpStatusCode.OK, requested.StatusCode);
        Assert.False(await HasMailAsync(account.Email));
    }

    [MariaDbFact]
    public async Task NoAccountIsCreatedWithoutItsInvitation()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        const string email = "ohne-einladung@example.invalid";

        using var response = await api.WithoutMailToAsync(email, () => admin.PostAsJsonAsync("/api/v1/users", new CreateBenutzerRequest(
            "Test Ohne Einladung", email, api.Data.RoleIds[AuthUtils.FahrerRole], api.Data.InitiativeA)));

        await ApiAssert.StatusAsync(HttpStatusCode.InternalServerError, response);
        Assert.Contains("nicht angelegt", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
        Assert.False(await api.WithDbAsync(db => db.Benutzer.AnyAsync(item => item.Email == email)));
    }

    [MariaDbFact]
    public async Task FailedInvitationLeavesNothingBehind()
    {
        var (id, email, _) = await api.InviteAsync();
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        using var response = await api.WithoutMailToAsync(email, () => admin.PostAsync(InvitationPath(id), null));

        await ApiAssert.StatusAsync(HttpStatusCode.InternalServerError, response);
        Assert.Contains("nicht erzeugt", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
        Assert.Equal(1, await api.WithDbAsync(db => db.PasswordResetTokens.CountAsync(item => item.UserId == id)));
        Assert.Equal(1, await api.WithDbAsync(db => db.NotificationRecipients.CountAsync(item => item.UserId == id)));
    }

    private static string InvitationPath(int id) => $"/api/v1/users/{id}/invitation";

    private async Task SendInvitationAgainAsync(int id)
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        using var response = await dispatcher.PostAsync(InvitationPath(id), null);
        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, response);
    }

    private async Task SetPasswordAsync(string token, HttpStatusCode expected)
    {
        using var client = api.CreateAnonymousClient();
        using var response = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(token, OwnPassword));
        await ApiAssert.StatusAsync(expected, response);
    }

    private Task<int> SetActiveAsync(int id, bool active)
        => api.WithDbAsync(db => db.Benutzer.Where(item => item.Id == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Aktiv, active)));

    private Task<bool> HasMailAsync(string email)
        => api.WithDbAsync(db => db.EmailOutbox.AnyAsync(item => item.Recipient == email));

    private async Task<string?> ReadStatusAsync(string email)
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var page = await dispatcher.GetFromJsonAsync<JsonElement>($"/api/v1/users?page=1&pageSize=25&search={email}");
        var user = Assert.Single(page.GetProperty("items").EnumerateArray());
        var status = user.GetProperty("accountStatus").GetString();

        // List and profile have to agree.
        var profile = await dispatcher.GetFromJsonAsync<JsonElement>($"/api/v1/users/{user.GetProperty("id").GetInt32()}");
        Assert.Equal(status, profile.TryGetProperty("accountStatus", out var shown) ? shown.GetString() : null);
        return status;
    }
}
