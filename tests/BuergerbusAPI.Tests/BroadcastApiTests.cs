using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "P6")]
public sealed class BroadcastApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string Path = "/api/v1/admin/broadcast-emails";

    // With only some of the mails in the outbox, sending again would reach these people twice.
    [MariaDbFact]
    public async Task ABroadcastIsQueuedForEverybodyOrForNobody()
    {
        var subject = NewSubject();

        using var response = await api.WithoutMailToAsync(TestAccounts.GastA.Email, () => SendAsync(subject));

        await ApiAssert.StatusAsync(HttpStatusCode.InternalServerError, response);
        Assert.Contains("keine E-Mail", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
        Assert.Equal(0, await CountMailsAsync(subject));
        Assert.False(await api.WithDbAsync(db => db.Notifications.AnyAsync(item => item.Subject == subject)));
    }

    // The entry about the failure is not part of what is taken back.
    [MariaDbFact]
    public async Task AFailedBroadcastAppearsInTheLog()
    {
        var type = $"Test {Guid.NewGuid():N}";

        using var failed = await api.WithoutMailToAsync(TestAccounts.GastA.Email, () => SendAsync(NewSubject(), type));
        using var refused = await SendAsync(NewSubject(), type, roles: ["Unbekannt"]);

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, refused);
        var entries = await api.WithDbAsync(db => db.AuditLogs
            .Where(entry => entry.EntityType == "EmailDelivery" && entry.MetadataJson!.Contains(type)).ToListAsync());
        Assert.Equal(["BroadcastEmailFailed", "BroadcastEmailFailed"], entries.Select(entry => entry.Action));
        Assert.All(entries, entry => Assert.Equal("failure", entry.Result));
    }

    [MariaDbFact]
    public async Task AnswerAndLogTellHowManyPeopleGetTheMail()
    {
        var subject = NewSubject();

        using var response = await SendAsync(subject);

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var expected = await CountMailsAsync(subject);
        Assert.InRange(expected, 2, 1_000);
        var answer = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(expected, answer.GetProperty("recipientCount").GetInt32());
        var id = answer.GetProperty("notificationId").GetGuid().ToString();
        var entry = await api.WithDbAsync(db => db.AuditLogs.SingleAsync(item => item.EntityId == id));
        Assert.Equal("BroadcastEmailQueued", entry.Action);
        Assert.Equal("success", entry.Result);
        Assert.Equal(expected, JsonDocument.Parse(entry.MetadataJson!).RootElement.GetProperty("RecipientCount").GetInt32());
    }

    // Without a usable initiative the mail would go to everybody.
    [MariaDbTheory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task AnImpossibleInitiativeIsRefused(int initiativeId)
    {
        var subject = NewSubject();

        using var alone = await SendAsync(subject, initiativeIds: [initiativeId]);
        using var together = await SendAsync(subject, initiativeIds: [api.Data.InitiativeA, initiativeId]);

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, alone);
        Assert.Equal("Initiative ist ungültig.", await alone.Content.ReadFromJsonAsync<string>());
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, together);
        Assert.Equal(0, await CountMailsAsync(subject));
    }

    [MariaDbTheory]
    [InlineData("Fahrer", "Fahrer")]
    [InlineData("Fahrer,Disponent", "Fahrer,Disponent")]
    [InlineData(null, "Fahrer,Disponent,Gast,Admin")]
    [Trait("Anforderung", "F12")]
    public async Task ABroadcastReachesOnlyActiveAccountsWithTheChosenRoles(string? chosen, string expected)
    {
        var accounts = new Dictionary<string, string>();
        foreach (var role in new[] { AuthUtils.FahrerRole, AuthUtils.DisponentRole, AuthUtils.GastRole, AuthUtils.AdminRole })
        {
            accounts[(await api.CreateExtraAccountAsync(role)).Email] = role;
            var blocked = await api.CreateExtraAccountAsync(role);
            await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == blocked.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.Aktiv, false)));
            accounts[blocked.Email] = $"{role}, gesperrt";
        }

        var subject = NewSubject();
        using var response = await SendAsync(subject, roles: chosen?.Split(','));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var reached = await api.WithDbAsync(db => db.EmailOutbox.Where(mail => mail.Subject == subject && accounts.Keys.Contains(mail.Recipient)).Select(mail => mail.Recipient).ToListAsync());
        Assert.Equal(expected.Split(',').Order(StringComparer.Ordinal), reached.Select(email => accounts[email]).Order(StringComparer.Ordinal));
    }

    // Whoever names single people expects the mail to reach only them.
    [MariaDbFact]
    public async Task UnknownRecipientFieldsAreRefused()
    {
        var subject = NewSubject();
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        using var response = await admin.PostAsJsonAsync(Path, new { subject, message = "Testtext", type = "GeneralInfo", recipientUserIds = new[] { 1 } });

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.Equal(0, await CountMailsAsync(subject));
    }

    // The outbox has less room for a name than the account, for example for accounts from before the limits.
    [MariaDbFact]
    public async Task ALongNameDoesNotStopTheMail()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        var name = $"{Guid.NewGuid():N}{new string('x', 300)}";
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.Nutzername, name)));
        try
        {
            var subject = NewSubject();

            using var response = await SendAsync(subject);

            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
            var stored = await api.WithDbAsync(db => db.EmailOutbox
                .Where(mail => mail.Subject == subject && mail.Recipient == email).Select(mail => mail.RecipientName).SingleAsync());
            Assert.Equal(name[..199] + "…", stored);
        }
        finally
        {
            await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id).ExecuteDeleteAsync());
        }
    }

    // Subjects of templates get longer once names and places are filled in.
    [MariaDbFact]
    public async Task ALongSubjectDoesNotStopTheMail()
    {
        var subject = $"{Guid.NewGuid():N}{new string('x', 300)}";

        var stored = await api.WithScopeAsync(services => services.GetRequiredService<EmailOutboxService>()
            .EnqueueAsync("Test", "probe@example.invalid", null, subject, "Test", isUrgent: false));

        Assert.Equal(subject[..249] + "…", stored.Subject);
    }

    private async Task<HttpResponseMessage> SendAsync(string subject, string type = "GeneralInfo", int[]? initiativeIds = null, string[]? roles = null)
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        return await admin.PostAsJsonAsync(Path, new { subject, message = "Testtext", type, initiativeIds = initiativeIds ?? [api.Data.InitiativeA], roles });
    }

    private Task<int> CountMailsAsync(string subject)
        => api.WithDbAsync(db => db.EmailOutbox.CountAsync(mail => mail.Subject == subject));

    private static string NewSubject() => $"Test {Guid.NewGuid():N}";
}
