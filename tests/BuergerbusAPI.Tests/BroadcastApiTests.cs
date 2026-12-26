using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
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
    private const string Recipients = $"{Path}/recipients";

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
        var sender = await api.CreateExtraAccountAsync(AuthUtils.AdminRole);
        var client = await api.LoginAsync(sender.Email, SeededApiFixture.Password);

        using var failed = await api.WithoutMailToAsync(TestAccounts.GastA.Email, () => SendAsync(NewSubject(), client: client));
        using var refused = await SendAsync(NewSubject(), roles: ["Unbekannt"], client: client);

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, refused);
        var entries = await api.WithDbAsync(db => db.AuditLogs
            .Where(entry => entry.EntityType == "EmailDelivery" && entry.UserId == sender.Id).ToListAsync());
        Assert.Equal(["BroadcastEmailFailed", "BroadcastEmailFailed"], entries.Select(entry => entry.Action));
        Assert.All(entries, entry => Assert.Equal(("failure", "GeneralInfo"), (entry.Result, TypeOf(entry))));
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
        Assert.Equal(("success", "GeneralInfo"), (entry.Result, TypeOf(entry)));
        Assert.Equal(expected, JsonDocument.Parse(entry.MetadataJson!).RootElement.GetProperty("RecipientCount").GetInt32());
    }

    // Without a usable initiative the mail would go to everybody.
    [MariaDbTheory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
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

    // Whoever names single people in a way the server does not know expects the mail to reach only them.
    [MariaDbFact]
    public async Task UnknownRecipientFieldsAreRefused()
    {
        var subject = NewSubject();
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        using var response = await admin.PostAsJsonAsync(Path, new { subject, message = "Testtext", type = "GeneralInfo", everybody = true, recipientEmails = new[] { TestAccounts.GastA.Email } });

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.Equal(0, await CountMailsAsync(subject));
    }

    // F17: one rule for all of them. A choice that names nobody, or more than one thing, must not turn into "everybody".
    public static TheoryData<string, string> UnclearChoices => new()
    {
        { "{}", "alle, bestimmte Rollen oder einzelne Personen" },
        { """{"everybody":false}""", "alle, bestimmte Rollen oder einzelne Personen" },
        { """{"initiativeIds":[A]}""", "alle, bestimmte Rollen oder einzelne Personen" },
        { """{"everybody":true,"roles":["Fahrer"]}""", "alle, bestimmte Rollen oder einzelne Personen" },
        { """{"everybody":true,"roles":[]}""", "alle, bestimmte Rollen oder einzelne Personen" },
        { """{"everybody":true,"userIds":[]}""", "alle, bestimmte Rollen oder einzelne Personen" },
        { """{"roles":["Fahrer"],"userIds":[OWN]}""", "alle, bestimmte Rollen oder einzelne Personen" },
        { """{"roles":[]}""", "mindestens eine Rolle" },
        { """{"roles":["Fahrer",""]}""", "Rolle ist ungültig." },
        { """{"userIds":[]}""", "mindestens eine Person" },
        { """{"userIds":[OWN],"initiativeIds":[A]}""", "einzelne Personen oder eine Initiative" },
        { """{"userIds":[OWN,0]}""", "Bitte prüfe die Auswahl." },
        { """{"userIds":[OWN,2147483647]}""", "Bitte prüfe die Auswahl." },
        { """{"userIds":[OWN,BLOCKED]}""", "Bitte prüfe die Auswahl." },
        { """{"everybody":true,"initiativeIds":[]}""", "Initiative ist ungültig." }
    };

    [MariaDbTheory]
    [MemberData(nameof(UnclearChoices))]
    [Trait("Anforderung", "F17")]
    public async Task AnUnclearChoiceReachesNobody(string choice, string reason)
    {
        var ids = await IdsAsync();
        foreach (var sender in new[] { TestAccounts.AdminA, TestAccounts.DisponentA })
        {
            var (subject, response) = await SendAsWrittenAsync(sender, choice.Replace("OWN", $"{ids[TestAccounts.FahrerA]}").Replace("BLOCKED", $"{ids[TestAccounts.InaktivA]}"));
            using var _ = response;

            await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
            Assert.Contains(reason, await response.Content.ReadFromJsonAsync<string>());
            Assert.Equal(0, await CountMailsAsync(subject));
            Assert.False(await api.WithDbAsync(db => db.Notifications.AnyAsync(item => item.Subject == subject)));
        }
    }

    // The page names no initiative for the disposition. The server must not take that for all of them.
    [MariaDbTheory]
    [InlineData("""{"everybody":true}""", "Alle aktiven Nutzer (Testinitiative A)")]
    [InlineData("""{"everybody":true,"initiativeIds":[A]}""", "Alle aktiven Nutzer (Testinitiative A)")]
    [InlineData("""{"roles":["Fahrer"]}""", "Fahrer (Testinitiative A)")]
    [InlineData("""{"roles":["Admin","Disponent","Fahrer","Gast"]}""", "Administratoren, Disponenten, Fahrer, Gäste (Testinitiative A)")]
    [Trait("Anforderung", "F17")]
    public async Task TheDispositionReachesOnlyItsOwnInitiative(string choice, string label)
    {
        var (subject, response) = await SendAsWrittenAsync(TestAccounts.DisponentA, choice);
        using (response)
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);

        var onlyDrivers = label.StartsWith("Fahrer", StringComparison.Ordinal);
        var expected = await api.WithDbAsync(db => db.Benutzer
            .Where(user => user.Aktiv && user.InitiativeId == api.Data.InitiativeA && (!onlyDrivers || user.BenutzerRollen.Any(role => role.Rolle!.Rollenname == "Fahrer")))
            .Select(user => user.Email).ToListAsync());
        var reached = await ReachedAsync(subject);
        Assert.Contains(TestAccounts.FahrerA.Email, reached);
        Assert.Equal(expected.Order(StringComparer.Ordinal), reached);
        Assert.Equal(label, await api.WithDbAsync(db => db.Notifications.Where(item => item.Subject == subject).Select(item => item.RecipientGroup).SingleAsync()));
    }

    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task TheAdministrationReachesAllInitiatives()
    {
        var (subject, response) = await SendAsWrittenAsync(TestAccounts.AdminA, """{"everybody":true}""");
        using (response)
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);

        var reached = await ReachedAsync(subject);
        Assert.Contains(TestAccounts.FahrerB.Email, reached);
        Assert.Equal((await api.WithDbAsync(db => db.Benutzer.Where(user => user.Aktiv).Select(user => user.Email).ToListAsync())).Order(StringComparer.Ordinal), reached);
    }

    // The answer got lost on its way, and the page asks to try again.
    [MariaDbTheory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Anforderung", "F17")]
    public async Task AnotherTryWithTheSameIdSendsNothingTwice(bool atTheSameTime)
    {
        var (subject, id) = (NewSubject(), Guid.NewGuid());
        var people = new[] { (await IdsAsync())[TestAccounts.FahrerA] };
        var client = await api.ClientAsync(TestAccounts.DisponentA);
        Task<HttpResponseMessage> TryAsync() => SendAsync(subject, userIds: people, client: client, id: id);

        HttpResponseMessage[] answers = atTheSameTime ? await Task.WhenAll(TryAsync(), TryAsync(), TryAsync()) : [await TryAsync(), await TryAsync()];

        foreach (var answer in answers)
            using (answer)
            {
                await ApiAssert.StatusAsync(HttpStatusCode.OK, answer);
                var result = (await answer.Content.ReadFromJsonAsync<NotificationResultDto>())!;
                Assert.Equal((id, 1), (result.NotificationId, result.RecipientCount));
            }
        Assert.Equal([TestAccounts.FahrerA.Email], await ReachedAsync(subject));
        Assert.Equal(["BroadcastEmailQueued"], await api.WithDbAsync(db => db.AuditLogs.Where(entry => entry.EntityId == id.ToString()).Select(entry => entry.Action).ToListAsync()));
    }

    // The first try is still writing its mails. "Nothing was sent" would turn out wrong a moment later.
    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task ATryBesideOneThatIsStillRunningIsNotCalledAFailure()
    {
        var (subject, id) = (NewSubject(), Guid.NewGuid());
        var people = new[] { (await IdsAsync())[TestAccounts.FahrerA] };
        await using var server = api.CreateImpatientHost();
        using var client = server.CreateApiClient(IPAddress.Parse("198.51.100.77"));
        client.DefaultRequestHeaders.Authorization = (await api.ClientAsync(TestAccounts.DisponentA)).DefaultRequestHeaders.Authorization;

        Task<int> CountFailuresAsync() => api.WithDbAsync(db => db.AuditLogs.CountAsync(entry => entry.Action == "BroadcastEmailFailed"));
        var failures = await CountFailuresAsync();

        using var second = await api.WithDbAsync(async db =>
        {
            await using var first = await db.Database.BeginTransactionAsync();
            db.Notifications.Add(new Notification { Id = id, Type = "GeneralInfo", Subject = subject, Message = "Testtext", RecipientGroup = "Einzelne Personen", Status = "Sending", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            return await SendAsync(subject, userIds: people, client: client, id: id);
        });

        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, second);
        Assert.Contains("wird vielleicht noch eingereiht", await second.Content.ReadFromJsonAsync<string>());
        Assert.Equal(failures, await CountFailuresAsync());
        // The first try was given up after all. Now the same mail goes out, once.
        using var third = await SendAsync(subject, userIds: people, client: client, id: id);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, third);
        Assert.Equal([TestAccounts.FahrerA.Email], await ReachedAsync(subject));
    }

    // The database itself can give up waiting as well, with an error of its own.
    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task ATryThatHasToWaitTooLongIsNotCalledAFailure()
    {
        var subject = NewSubject();
        var sender = await api.CreateExtraAccountAsync(AuthUtils.AdminRole);
        var client = await api.LoginAsync(sender.Email, SeededApiFixture.Password);

        using var response = await api.WithBlockedBroadcastsAsync(() => SendAsync(subject, client: client, id: Guid.NewGuid()));

        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, response);
        Assert.Contains("wird vielleicht noch eingereiht", await response.Content.ReadFromJsonAsync<string>());
        Assert.False(await api.WithDbAsync(db => db.AuditLogs.AnyAsync(entry => entry.EntityType == "EmailDelivery" && entry.UserId == sender.Id)));
        Assert.Equal(0, await CountMailsAsync(subject));
    }

    // Otherwise the page would call a mail sent that nobody gets.
    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task AnIdThatIsTakenIsNoSuccessForAnotherMail()
    {
        var (subject, id) = (NewSubject(), Guid.NewGuid());
        using var first = await SendAsync(subject, client: await api.ClientAsync(TestAccounts.DisponentA), id: id);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, first);
        var sent = await CountMailsAsync(subject);

        var other = NewSubject();
        using var anotherText = await SendAsync(other, client: await api.ClientAsync(TestAccounts.DisponentA), id: id);
        using var anotherSender = await SendAsync(subject, client: await api.ClientAsync(TestAccounts.AdminA), id: id);
        using var withoutId = await SendAsync(other, id: Guid.Empty);

        await ApiAssert.StatusAsync(HttpStatusCode.InternalServerError, anotherText);
        await ApiAssert.StatusAsync(HttpStatusCode.InternalServerError, anotherSender);
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, withoutId);
        Assert.Equal((sent, 0), (await CountMailsAsync(subject), await CountMailsAsync(other)));
    }

    // An account may carry its own address as its name, for example the first admin.
    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task ANameThatIsAnAddressIsHiddenInTheHistory()
    {
        var person = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == person.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.Nutzername, person.Email)));
        string history;
        try
        {
            using var response = await SendAsync(NewSubject(), userIds: [person.Id]);
            var id = (await response.Content.ReadFromJsonAsync<NotificationResultDto>())!.NotificationId;
            history = await (await api.ClientAsync(TestAccounts.AdminA)).GetStringAsync($"{Path}/{id}");
        }
        finally
        {
            // The other tests expect names without an address.
            await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == person.Id).ExecuteDeleteAsync());
        }

        Assert.DoesNotContain(person.Email, history);
        Assert.Contains($"\"displayName\":\"{person.Email[0]}***@", history);
    }

    // Neither alone nor among others, and the answer does not tell whether there is such an account.
    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task TheDispositionCannotChooseSomebodyOfAnotherInitiative()
    {
        var ids = await IdsAsync();
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var answers = new List<string?>();
        foreach (var choice in new int[][] { [ids[TestAccounts.FahrerB]], [ids[TestAccounts.FahrerA], ids[TestAccounts.FahrerB]], [int.MaxValue] })
        {
            var subject = NewSubject();
            using var response = await SendAsync(subject, userIds: choice, client: disposition);

            await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
            answers.Add(await response.Content.ReadFromJsonAsync<string>());
            Assert.Equal(0, await CountMailsAsync(subject));
        }

        Assert.Single(answers.Distinct());
        // For the administration it is an ordinary choice.
        var both = NewSubject();
        using var allowed = await SendAsync(both, userIds: [ids[TestAccounts.FahrerA], ids[TestAccounts.FahrerB]]);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, allowed);
        Assert.Equal([TestAccounts.FahrerA.Email, TestAccounts.FahrerB.Email], await ReachedAsync(both));
    }

    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task OnlyTheChosenPeopleGetTheMailAndEachOfThemOnce()
    {
        var ids = await IdsAsync();
        var subject = NewSubject();

        using var response = await SendAsync(subject, userIds: [ids[TestAccounts.GastA], ids[TestAccounts.FahrerA], ids[TestAccounts.GastA]], client: await api.ClientAsync(TestAccounts.DisponentA));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.Equal([TestAccounts.FahrerA.Email, TestAccounts.GastA.Email], await ReachedAsync(subject));
        Assert.Equal(2, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("recipientCount").GetInt32());
    }

    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task TheChoiceOffersWhoeverCanBeReached()
    {
        using var ofDisposition = await (await api.ClientAsync(TestAccounts.DisponentA)).GetAsync(Recipients);
        using var ofAdmin = await (await api.ClientAsync(TestAccounts.AdminA)).GetAsync(Recipients);

        // The addresses are not needed for the choice.
        Assert.DoesNotContain("@", await ofDisposition.Content.ReadAsStringAsync());
        var own = (await ofDisposition.Content.ReadFromJsonAsync<List<BroadcastRecipientDto>>())!;
        var all = (await ofAdmin.Content.ReadFromJsonAsync<List<BroadcastRecipientDto>>())!;
        var active = await api.WithDbAsync(db => db.Benutzer.Where(user => user.Aktiv).Select(user => new { user.Id, user.InitiativeId }).ToListAsync());
        Assert.Equal(active.Where(user => user.InitiativeId == api.Data.InitiativeA).Select(user => user.Id).Order(), own.Select(person => person.Id).Order());
        Assert.Equal(active.Select(user => user.Id).Order(), all.Select(person => person.Id).Order());
        var both = Assert.Single(own, person => person.Name == TestAccounts.DisponentFahrerA.Name);
        Assert.Equal(["Disponent", "Fahrer"], both.Roles.Order());
        Assert.Equal("Testinitiative B", Assert.Single(all, person => person.Name == TestAccounts.FahrerB.Name).InitiativeName);
    }

    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task TheDispositionSeesOnlyTheBroadcastsOfItsInitiative()
    {
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var own = await QueueAsync(TestAccounts.DisponentA, [TestAccounts.FahrerA]);
        var ofAdmin = await QueueAsync(TestAccounts.AdminA, [TestAccounts.FahrerA]);
        var ofOthers = await QueueAsync(TestAccounts.DisponentB, [TestAccounts.FahrerB]);
        await api.InviteAsync(TestAccounts.InitiativeA);
        var invitation = await api.WithDbAsync(db => db.Notifications.Where(item => item.Type == "UserCreated").Select(item => item.Id).FirstAsync());

        var visible = await AllIdsAsync(disposition);
        Assert.Contains(own, visible);
        Assert.Equal(visible.Order(), await api.WithDbAsync(db => db.Notifications.Where(item => item.InitiativeId == api.Data.InitiativeA).Select(item => item.Id).Order().ToListAsync()));
        // Whoever plans together sees it as well, and the administration sees all of them.
        Assert.Contains(own, await AllIdsAsync(await api.ClientAsync(TestAccounts.DisponentFahrerA)));
        Assert.Empty(new[] { own, ofAdmin, ofOthers, invitation }.Except(await AllIdsAsync(await api.ClientAsync(TestAccounts.AdminA))));

        foreach (var hidden in new[] { ofAdmin, ofOthers, invitation })
            using (var response = await disposition.GetAsync($"{Path}/{hidden}"))
                await ApiAssert.StatusAsync(HttpStatusCode.NotFound, response);

        var details = (await disposition.GetFromJsonAsync<NotificationDetailsDto>($"{Path}/{own}"))!;
        Assert.Equal((TestAccounts.DisponentA.Name, "Einzelne Personen"), (details.CreatedByName, details.RecipientGroup));
        var recipient = Assert.Single(details.Recipients);
        Assert.Equal((TestAccounts.FahrerA.Name, "f***@example.invalid"), (recipient.DisplayName, recipient.Email));
        var entry = await api.WithDbAsync(db => db.AuditLogs.SingleAsync(item => item.EntityId == own.ToString()));
        Assert.Equal(api.Data.InitiativeA, entry.InitiativeId);
    }

    // The outbox treats the kind of a mail as what it is, for example an invitation.
    [MariaDbTheory]
    [InlineData("UserCreated")]
    [InlineData("TripCancelled")]
    [InlineData("Info")]
    [Trait("Anforderung", "F17")]
    public async Task AnotherKindOfMailIsRefused(string type)
    {
        foreach (var sender in new[] { TestAccounts.AdminA, TestAccounts.DisponentA })
        {
            var subject = NewSubject();
            using var response = await SendAsync(subject, type, client: await api.ClientAsync(sender));

            await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
            Assert.Equal(0, await CountMailsAsync(subject));
        }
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

    // Without another choice it goes to the whole initiative A.
    private async Task<HttpResponseMessage> SendAsync(string subject, string type = "GeneralInfo", int[]? initiativeIds = null, string[]? roles = null, int[]? userIds = null, HttpClient? client = null, Guid? id = null)
    {
        client ??= await api.ClientAsync(TestAccounts.AdminA);
        return await client.PostAsJsonAsync(Path, new
        {
            id, subject, message = "Testtext", type, roles, userIds, everybody = roles is null && userIds is null,
            initiativeIds = userIds is null ? initiativeIds ?? [api.Data.InitiativeA] : null
        });
    }

    // Nothing is added to the choice, unlike above.
    private async Task<(string Subject, HttpResponseMessage Response)> SendAsWrittenAsync(TestAccount sender, string choice)
    {
        var subject = NewSubject();
        var body = JsonNode.Parse(choice.Replace("[A]", $"[{api.Data.InitiativeA}]"))!.AsObject();
        (body["subject"], body["message"], body["type"]) = (subject, "Testtext", "GeneralInfo");
        return (subject, await (await api.ClientAsync(sender)).PostAsJsonAsync(Path, body));
    }

    private static string? TypeOf(AuditLog entry) => JsonDocument.Parse(entry.MetadataJson!).RootElement.GetProperty("Type").GetString();

    private async Task<Guid> QueueAsync(TestAccount sender, TestAccount[] people)
    {
        var ids = await IdsAsync();
        using var response = await SendAsync(NewSubject(), userIds: [.. people.Select(person => ids[person])], client: await api.ClientAsync(sender));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<NotificationResultDto>())!.NotificationId;
    }

    private static async Task<List<Guid>> AllIdsAsync(HttpClient client)
        => [.. (await client.GetFromJsonAsync<PagedNotificationResultDto>($"{Path}?pageSize=100"))!.Items.Select(item => item.Id)];

    private Task<Dictionary<TestAccount, int>> IdsAsync() => api.WithDbAsync(async db =>
    {
        var ids = await db.Benutzer.ToDictionaryAsync(user => user.Email, user => user.Id);
        return TestAccounts.All.ToDictionary(account => account, account => ids[account.Email]);
    });

    private Task<List<string>> ReachedAsync(string subject) => api.WithDbAsync(async db =>
        (await db.EmailOutbox.Where(mail => mail.Subject == subject).Select(mail => mail.Recipient).ToListAsync()).Order(StringComparer.Ordinal).ToList());

    private Task<int> CountMailsAsync(string subject)
        => api.WithDbAsync(db => db.EmailOutbox.CountAsync(mail => mail.Subject == subject));

    private static string NewSubject() => $"Test {Guid.NewGuid():N}";
}
