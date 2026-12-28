using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuergerbusAPI.Data;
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
[Trait("Anforderung", "F17")]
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

    // It would be the only place that tells who wrote to all these people.
    [MariaDbFact]
    public async Task ABroadcastThatCannotBeLoggedIsNotSent()
    {
        var subject = NewSubject();
        var sender = await api.CreateExtraAccountAsync(AuthUtils.DisponentRole);
        var client = await api.LoginAsync(sender.Email, SeededApiFixture.Password);

        using var response = await api.WithoutLogEntryAsync("BroadcastEmailQueued", () => SendAsync(subject, client: client));

        await ApiAssert.StatusAsync(HttpStatusCode.InternalServerError, response);
        Assert.Equal(0, await CountMailsAsync(subject));
        Assert.False(await api.WithDbAsync(db => db.Notifications.AnyAsync(item => item.Subject == subject)));
        Assert.Equal(["BroadcastEmailFailed"], await api.WithDbAsync(db => db.AuditLogs.Where(entry => entry.EntityType == "EmailDelivery" && entry.UserId == sender.Id).Select(entry => entry.Action).ToListAsync()));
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
        Assert.All(entries, entry => Assert.Equal(("failure", "GeneralInfo", (int?)null, "Type"), (entry.Result, TypeOf(entry), entry.InitiativeId, FieldsOf(entry))));
    }

    // The administration can narrow down the log to one initiative.
    [MariaDbFact]
    public async Task AFailureOfTheDispositionBelongsToItsInitiative()
    {
        var sender = await api.CreateExtraAccountAsync(AuthUtils.DisponentRole);

        using var refused = await SendAsync(NewSubject(), userIds: [int.MaxValue], client: await api.LoginAsync(sender.Email, SeededApiFixture.Password));

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, refused);
        var entry = await api.WithDbAsync(db => db.AuditLogs.SingleAsync(item => item.EntityType == "EmailDelivery" && item.UserId == sender.Id));
        Assert.Equal(("BroadcastEmailFailed", api.Data.InitiativeA), (entry.Action, entry.InitiativeId));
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
        Assert.Equal(("success", "GeneralInfo", (await IdsAsync())[TestAccounts.AdminA], (int?)null), (entry.Result, TypeOf(entry), entry.UserId, entry.InitiativeId));
        // Neither names nor addresses. They stay in the history, where they are hidden.
        Assert.Equal("Type RecipientCount", FieldsOf(entry));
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
    [InlineData("""{"roles":["Fahrer","fahrer"]}""", "Fahrer (Testinitiative A)")]
    [InlineData("""{"roles":["Admin","Disponent","Fahrer","Gast"]}""", "Administratoren, Disponenten, Fahrer, Gäste (Testinitiative A)")]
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
        Assert.Equal(label, await LabelAsync(subject));
    }

    [MariaDbFact]
    public async Task TheAdministrationReachesAllInitiatives()
    {
        var (subject, response) = await SendAsWrittenAsync(TestAccounts.AdminA, """{"everybody":true}""");
        using (response)
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);

        var reached = await ReachedAsync(subject);
        Assert.Contains(TestAccounts.FahrerB.Email, reached);
        Assert.Equal((await api.WithDbAsync(db => db.Benutzer.Where(user => user.Aktiv).Select(user => user.Email).ToListAsync())).Order(StringComparer.Ordinal), reached);
        Assert.Equal("Alle aktiven Nutzer (Alle Initiativen)", await LabelAsync(subject));
    }

    // There is a third initiative, so that two of them are not all.
    [MariaDbTheory]
    [InlineData("A", null, "Alle aktiven Nutzer (Testinitiative A)")]
    [InlineData("A,A", null, "Alle aktiven Nutzer (Testinitiative A)")]
    [InlineData("B,A", null, "Alle aktiven Nutzer (Testinitiative A, Testinitiative B)")]
    [InlineData("B,A", "Fahrer", "Fahrer (Testinitiative A, Testinitiative B)")]
    public async Task TheAdministrationReachesOnlyTheChosenInitiatives(string chosen, string? role, string label)
    {
        await AddToAnotherInitiativeAsync();
        var initiatives = chosen.Split(',').Select(name => name == "A" ? api.Data.InitiativeA : api.Data.InitiativeB).ToArray();
        var subject = NewSubject();

        using var response = await SendAsync(subject, initiativeIds: initiatives, roles: role is null ? null : [role]);

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var expected = await api.WithDbAsync(db => db.Benutzer
            .Where(user => user.Aktiv && initiatives.Contains(user.InitiativeId) && (role == null || user.BenutzerRollen.Any(item => item.Rolle!.Rollenname == role)))
            .Select(user => user.Email).ToListAsync());
        Assert.Equal(expected.Order(StringComparer.Ordinal), await ReachedAsync(subject));
        Assert.Equal(label, await LabelAsync(subject));
    }

    // Even together with the own one. The page does not offer it, so somebody has changed the request.
    [MariaDbTheory]
    [InlineData("""{"everybody":true,"initiativeIds":[B]}""")]
    [InlineData("""{"everybody":true,"initiativeIds":[A,B]}""")]
    [InlineData("""{"roles":["Fahrer"],"initiativeIds":[B]}""")]
    public async Task TheDispositionMayNotNameAnotherInitiative(string choice)
    {
        var (subject, response) = await SendAsWrittenAsync(TestAccounts.DisponentA, choice);
        using (response)
            await ApiAssert.StatusAsync(HttpStatusCode.Forbidden, response);

        Assert.Equal(0, await CountMailsAsync(subject));
        Assert.False(await api.WithDbAsync(db => db.Notifications.AnyAsync(item => item.Subject == subject)));
    }

    // The filter of the context limits the disposition as well. Without a signed-in account, as here, it limits nothing.
    [MariaDbFact]
    public async Task TheLimitOfTheDispositionHoldsWithoutTheFilter()
    {
        var (stranger, subject) = ((await IdsAsync())[TestAccounts.FahrerB], NewSubject());
        await api.WithScopeAsync(async services =>
        {
            var service = services.GetRequiredService<INotificationService>();

            Assert.Equal([api.Data.InitiativeA], (await service.GetBroadcastRecipientsAsync(api.Data.InitiativeA)).Select(person => person.InitiativeId).Distinct());
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.SendBroadcastAsync(new(subject, "Testtext", "GeneralInfo", UserIds: [stranger]), 0, api.Data.InitiativeA));
            await service.SendBroadcastAsync(new(subject, "Testtext", "GeneralInfo", InitiativeIds: [api.Data.InitiativeB], Everybody: true), 0, api.Data.InitiativeA);
            return true;
        });

        var reached = await ReachedAsync(subject);
        Assert.Contains(TestAccounts.FahrerA.Email, reached);
        Assert.Equal((await api.WithDbAsync(db => db.Benutzer.Where(user => user.Aktiv && user.InitiativeId == api.Data.InitiativeA).Select(user => user.Email).ToListAsync())).Order(StringComparer.Ordinal), reached);
    }

    // The page would call it sent, although nobody gets it.
    [MariaDbFact]
    public async Task ABroadcastForNobodyIsRefused()
    {
        // Admins belong to initiative A.
        var (subject, response) = await SendAsWrittenAsync(TestAccounts.DisponentB, """{"roles":["Admin"]}""");
        using var _ = response;

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.Equal("Keine Empfänger gefunden.", await response.Content.ReadFromJsonAsync<string>());
        Assert.False(await api.WithDbAsync(db => db.Notifications.AnyAsync(item => item.Subject == subject)));
    }

    // The worker takes what is in the queue as it is, and tells the history through the entry of the recipient.
    [MariaDbTheory]
    [InlineData("GeneralInfo", null)]
    [InlineData("SystemMaintenance", "Geplante Wartung")]
    [InlineData("VehicleMaintenance", "Fahrzeugwartung")]
    public async Task EveryMailInTheQueueIsForOnePerson(string type, string? heading)
    {
        var ids = await IdsAsync();
        var people = new[] { TestAccounts.FahrerA, TestAccounts.GastA };
        foreach (var (sender, initiative) in new[] { (TestAccounts.AdminA, (int?)null), (TestAccounts.DisponentA, api.Data.InitiativeA) })
        {
            var subject = NewSubject();
            using var response = await SendAsync(subject, type, userIds: [.. people.Select(person => ids[person])], client: await api.ClientAsync(sender));
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);

            var broadcast = await api.WithDbAsync(db => db.Notifications.AsNoTracking().Include(item => item.Recipients).SingleAsync(item => item.Subject == subject));
            var mails = await api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().Where(mail => mail.NotificationId == broadcast.Id).OrderBy(mail => mail.Recipient).ToListAsync());
            Assert.Equal((type, "Testtext", ids[sender], initiative, "Pending"), (broadcast.Type, broadcast.Message, broadcast.CreatedByUserId, broadcast.InitiativeId, broadcast.Status));
            Assert.Equal(people.Select(person => (person.Email, person.Name)), mails.Select(mail => (mail.Recipient, mail.RecipientName!)));
            Assert.All(mails, mail => Assert.Equal((type, subject, "Pending", false, 0, initiative), (mail.EmailType, mail.Subject, mail.Status, mail.IsUrgent, mail.Attempts, mail.InitiativeId)));
            // It does not have to wait for anything.
            Assert.All(mails, mail => Assert.True(mail.NextAttemptUtc <= DateTime.UtcNow.AddSeconds(1)));
            Assert.Equal(people.Select(person => (ids[person], person.Email, person.Name, "Pending")), mails
                .Select(mail => broadcast.Recipients.Single(item => item.Id == mail.NotificationRecipientId)).Select(item => (item.UserId, item.Email, item.DisplayName, item.Status)));
            foreach (var (mail, person, other) in mails.Zip(people, people.Reverse()))
            {
                Assert.Contains($"<h2>{heading ?? subject}</h2>", HtmlOf(mail));
                Assert.Contains($"Hallo {person.Name},", HtmlOf(mail));
                Assert.DoesNotContain(other.Name, HtmlOf(mail));
            }
        }
    }

    // Neither the text nor a name can add something to the mail, for example a link.
    [MariaDbFact]
    public async Task TheTextStaysText()
    {
        var person = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == person.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.Nutzername, "Test <i>Extra</i>")));
        var subject = $"<u>{Guid.NewGuid():N}</u>";

        using var response = await SendAsync(subject, userIds: [person.Id], message: "Erste Zeile\n<a href='x'>Zweite</a> & dritte");

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var mail = await api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().SingleAsync(item => item.Recipient == person.Email));
        // The subject is no part of the page and stays as it is.
        Assert.Equal(subject, mail.Subject);
        Assert.Contains($"<h2>&lt;u&gt;{subject[3..^4]}&lt;/u&gt;</h2>", HtmlOf(mail));
        Assert.Contains("Hallo Test &lt;i&gt;Extra&lt;/i&gt;,", HtmlOf(mail));
        Assert.Contains("<p>Erste Zeile<br />&lt;a href=&#39;x&#39;&gt;Zweite&lt;/a&gt; &amp; dritte</p>", HtmlOf(mail));
    }

    // The page asks for one kind of mail and reads it in pages. The state and the time can be asked for as well.
    [MariaDbFact]
    public async Task TheHistoryIsReadInPagesAndCanBeNarrowedDown()
    {
        var (type, first) = ($"Test{Guid.NewGuid():N}", new DateTime(2026, 1, 5, 8, 0, 0, DateTimeKind.Utc));
        string[] states = ["Sent", "Sent", "Failed", "Pending"];
        // 27 of initiative A, one each day, a later one of initiative B, and another kind of mail that never appears.
        await api.WithDbAsync(async db =>
        {
            db.Notifications.AddRange(Enumerable.Range(1, 28).Select(day => new Notification
            {
                Id = Guid.NewGuid(), Type = type, Subject = $"{day}", Message = "Testtext", RecipientGroup = "Test", Status = day == 3 ? "PartiallyFailed" : "Sent", CreatedAt = first.AddDays(day),
                InitiativeId = day == 28 ? api.Data.InitiativeB : api.Data.InitiativeA,
                Recipients = [.. (day == 3 ? states : []).Select((state, number) => new NotificationRecipient { Id = Guid.NewGuid(), UserId = number, Email = "a@example.invalid", DisplayName = "Test", Status = state, CreatedAt = first })]
            }));
            db.Notifications.Add(new Notification { Id = Guid.NewGuid(), Type = $"{type}x", Subject = "x", Message = "Testtext", RecipientGroup = "Test", Status = "PartiallyFailed", CreatedAt = first.AddDays(29), InitiativeId = api.Data.InitiativeA });
            return await db.SaveChangesAsync();
        });
        try
        {
            var disposition = await api.ClientAsync(TestAccounts.DisponentA);
            Assert.Equal((27, "27 26 25 24 23 22 21 20 19 18 17 16 15 14 13 12 11 10 9 8 7 6 5 4 3"), await ReadAsync(disposition, ""));
            Assert.Equal((27, "2 1"), await ReadAsync(disposition, "&page=2"));
            Assert.Equal((3, "27 26 25"), await ReadAsync(disposition, $"&fromUtc={first.AddDays(25):yyyy-MM-ddTHH:mm:ssZ}"));
            Assert.Equal((1, "3"), await ReadAsync(disposition, "&status=PartiallyFailed"));
            Assert.Equal((28, "3 2 1"), await ReadAsync(await api.ClientAsync(TestAccounts.AdminA), "&page=2"));

            var partly = Assert.Single((await disposition.GetFromJsonAsync<PagedNotificationResultDto>($"{Path}?type={type}&status=PartiallyFailed"))!.Items);
            Assert.Equal((4, 2, 1), (partly.RecipientCount, partly.SentCount, partly.FailedCount));
            // With only one letter before the @ the usual way of hiding would show all of it.
            Assert.All((await disposition.GetFromJsonAsync<NotificationDetailsDto>($"{Path}/{partly.Id}"))!.Recipients, item => Assert.Equal("***", item.Email));
        }
        finally
        {
            await api.WithDbAsync(db => db.Notifications.Where(item => item.Type.StartsWith(type)).ExecuteDeleteAsync());
        }

        async Task<(int, string)> ReadAsync(HttpClient client, string query)
        {
            var page = (await client.GetFromJsonAsync<PagedNotificationResultDto>($"{Path}?type={type}{query}"))!;
            return (page.TotalCount, string.Join(" ", page.Items.Select(item => item.Subject)));
        }
    }

    // The answer got lost on its way, and the page asks to try again.
    [MariaDbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnotherTryWithTheSameIdSendsNothingTwice(bool atTheSameTime)
    {
        var (subject, id) = (NewSubject(), Guid.NewGuid());
        var people = new[] { (await IdsAsync())[TestAccounts.FahrerA] };
        var client = await api.ClientAsync(TestAccounts.DisponentA);
        // The spaces around it are not kept, and it is the same mail with them.
        Task<HttpResponseMessage> TryAsync() => SendAsync($" {subject} ", userIds: people, client: client, id: id, message: "Testtext\n");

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
    public async Task AnIdThatIsTakenIsNoSuccessForAnotherMail()
    {
        var (subject, id) = (NewSubject(), Guid.NewGuid());
        using var first = await SendAsync(subject, client: await api.ClientAsync(TestAccounts.DisponentA), id: id);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, first);
        var sent = await CountMailsAsync(subject);

        var other = NewSubject();
        using var anotherText = await SendAsync(other, client: await api.ClientAsync(TestAccounts.DisponentA), id: id);
        using var anotherMessage = await SendAsync(subject, client: await api.ClientAsync(TestAccounts.DisponentA), id: id, message: "Ein anderer Text");
        using var anotherType = await SendAsync(subject, "SystemMaintenance", client: await api.ClientAsync(TestAccounts.DisponentA), id: id);
        using var anotherSender = await SendAsync(subject, client: await api.ClientAsync(TestAccounts.AdminA), id: id);
        using var withoutId = await SendAsync(other, id: Guid.Empty);

        foreach (var another in new[] { anotherText, anotherMessage, anotherType, anotherSender })
            await ApiAssert.StatusAsync(HttpStatusCode.InternalServerError, another);
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, withoutId);
        Assert.Equal((sent, 0), (await CountMailsAsync(subject), await CountMailsAsync(other)));
    }

    // Who is called "ebeispiel70" is known to others as Erika Beispiel. An account may also carry its own address as its name, for
    // example the first admin. Nobody gets to see that, neither in the choice nor in the history.
    [MariaDbTheory]
    [InlineData("Erika", "Beispiel", "ebeispiel70", "Erika Beispiel (ebeispiel70)")]
    [InlineData(" Erika ", " ", "ebeispiel70", "Erika (ebeispiel70)")]
    [InlineData(null, "Beispiel", "ebeispiel70", "Beispiel (ebeispiel70)")]
    [InlineData("erika", "beispiel", "Erika Beispiel", "erika beispiel")]
    [InlineData(null, null, "ebeispiel70", "ebeispiel70")]
    [InlineData("Erika", "Beispiel", "{address}", "Erika Beispiel")]
    [InlineData("", "", "{address}", "{hidden}")]
    [InlineData("Erika", "{address}", "ebeispiel70", "Erika {hidden} (ebeispiel70)")]
    [InlineData("{address}/{address}", " ", "ebeispiel70", "{hidden}/***{domain} (ebeispiel70)")]
    public async Task PeopleAreFoundByTheirFullNameAndNoAddressIsShown(string? firstName, string? lastName, string userName, string expected)
    {
        var person = await api.CreateExtraAccountAsync(AuthUtils.DisponentRole);
        string? Fill(string? text) => text?.Replace("{address}", person.Email).Replace("{hidden}", $"{person.Email[0]}***{{domain}}").Replace("{domain}", person.Email[person.Email.IndexOf('@')..]);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == person.Id).ExecuteUpdateAsync(set => set
            .SetProperty(user => user.Vorname, Fill(firstName)).SetProperty(user => user.Nachname, Fill(lastName)).SetProperty(user => user.Nutzername, Fill(userName)!)));
        try
        {
            var client = await api.LoginAsync(person.Email, SeededApiFixture.Password);
            var choice = await client.GetStringAsync(Recipients);
            var subject = NewSubject();
            using var response = await SendAsync(subject, userIds: [person.Id], client: client);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
            var history = await client.GetStringAsync($"{Path}/{(await response.Content.ReadFromJsonAsync<NotificationResultDto>())!.NotificationId}");

            Assert.All([choice, history], answer => Assert.DoesNotContain(person.Email, answer));
            var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            Assert.Equal(Fill(expected), JsonSerializer.Deserialize<List<BroadcastRecipientDto>>(choice, web)!.Single(item => item.Id == person.Id).Name);
            var details = JsonSerializer.Deserialize<NotificationDetailsDto>(history, web)!;
            Assert.Equal((Fill(expected), Fill(expected)), (Assert.Single(details.Recipients).DisplayName, details.CreatedByName));
            // The mail itself greets as all others do. It goes to this person only.
            var mail = await api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().SingleAsync(item => item.Subject == subject));
            Assert.Equal(Fill(userName), mail.RecipientName);
            Assert.Contains($"Hallo {Fill(userName)},", HtmlOf(mail));
        }
        finally
        {
            // The other tests expect names without an address.
            await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == person.Id).ExecuteDeleteAsync());
        }
    }

    // Entries from before were stored with the user name as it is.
    [MariaDbFact]
    public async Task AnAddressInAnOldEntryStaysHiddenInTheHistory()
    {
        var id = await QueueAsync(TestAccounts.DisponentA, [TestAccounts.DisponentA]);
        const string address = "fritz.frueher@example.invalid";
        await api.WithDbAsync(db => db.NotificationRecipients.Where(item => item.NotificationId == id).ExecuteUpdateAsync(set => set.SetProperty(item => item.DisplayName, address)));

        var history = await (await api.ClientAsync(TestAccounts.DisponentA)).GetStringAsync($"{Path}/{id}");

        Assert.DoesNotContain(address, history);
        Assert.Contains("\"displayName\":\"f***@example.invalid\"", history);
    }

    // The disposition must not learn who works for another initiative. The administration sees all, so there a missing name means that
    // the account is gone. The page says so in both cases.
    [MariaDbFact]
    public async Task OnlyTheAdministrationSeesASenderWhoBelongsToAnotherInitiativeByNow()
    {
        var sender = await api.CreateExtraAccountAsync(AuthUtils.DisponentRole);
        Task<int> RemoveAsync() => api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == sender.Id).ExecuteDeleteAsync());
        try
        {
            var client = await api.LoginAsync(sender.Email, SeededApiFixture.Password);
            var name = (await client.GetFromJsonAsync<List<BroadcastRecipientDto>>(Recipients))!.Single(person => person.Id == sender.Id).Name;
            using var response = await SendAsync(NewSubject(), userIds: [sender.Id], client: client);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
            var id = (await response.Content.ReadFromJsonAsync<NotificationResultDto>())!.NotificationId;
            async Task<string> SenderForAsync(TestAccount account)
                => (await (await api.ClientAsync(account)).GetFromJsonAsync<NotificationDetailsDto>($"{Path}/{id}"))!.CreatedByName ?? "nobody";
            async Task<string> SenderForBothAsync() => $"{await SenderForAsync(TestAccounts.DisponentA)}, {await SenderForAsync(TestAccounts.AdminA)}";
            Assert.Equal($"{name}, {name}", await SenderForBothAsync());

            await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == sender.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.InitiativeId, api.Data.InitiativeB)));
            Assert.Equal($"nobody, {name}", await SenderForBothAsync());

            await RemoveAsync();
            Assert.Equal("nobody, nobody", await SenderForBothAsync());
        }
        finally
        {
            await RemoveAsync();
        }
    }

    // Neither alone nor among others, and the answer does not tell whether there is such an account.
    [MariaDbFact]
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
    public async Task TheChoiceOffersWhoeverCanBeReached()
    {
        // They have an account, although they have not chosen a password yet.
        var invited = await api.InviteAsync();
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

        Assert.Contains(invited.Id, own.Select(person => person.Id));
        var subject = NewSubject();
        using var response = await SendAsync(subject, userIds: [invited.Id], client: await api.ClientAsync(TestAccounts.DisponentA));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.Equal([invited.Email], await ReachedAsync(subject));
    }

    [MariaDbFact]
    public async Task TheDispositionSeesOnlyTheBroadcastsOfItsInitiative()
    {
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var own = await QueueAsync(TestAccounts.DisponentA, [TestAccounts.FahrerA]);
        var ofAdmin = await QueueAsync(TestAccounts.AdminA, [TestAccounts.FahrerA]);
        // It counts who has written it, not to whom.
        using var toOneInitiative = await SendAsync(NewSubject());
        var ofAdminToThem = (await toOneInitiative.Content.ReadFromJsonAsync<NotificationResultDto>())!.NotificationId;
        var ofOthers = await QueueAsync(TestAccounts.DisponentB, [TestAccounts.FahrerB]);
        await api.InviteAsync(TestAccounts.InitiativeA);
        var invitation = await api.WithDbAsync(db => db.Notifications.Where(item => item.Type == "UserCreated").Select(item => item.Id).FirstAsync());
        // As for a ride or a rental of the initiative.
        var ofSystem = await api.WithScopeAsync(async services =>
        {
            var driver = await services.GetRequiredService<AppDbContext>().Benutzer.SingleAsync(user => user.Email == TestAccounts.FahrerA.Email);
            var subject = NewSubject();
            await services.GetRequiredService<EmailOutboxService>().EnqueueAsync("TripUpdated", new RenderedEmail(subject, "Test", "Test"), driver, api.Data.InitiativeA, isUrgent: false);
            return await services.GetRequiredService<AppDbContext>().Notifications.Where(item => item.Subject == subject).Select(item => item.Id).SingleAsync();
        });
        Guid[] others = [ofAdmin, ofAdminToThem, ofOthers, invitation, ofSystem];

        var visible = await AllIdsAsync(disposition);
        Assert.Contains(own, visible);
        Assert.Empty(visible.Intersect(others));
        Assert.Equal(visible.Order(), await api.WithDbAsync(db => db.Notifications.Where(item => item.InitiativeId == api.Data.InitiativeA).Select(item => item.Id).Order().ToListAsync()));
        // Whoever plans together sees it as well, and the administration sees all of them.
        Assert.Contains(own, await AllIdsAsync(await api.ClientAsync(TestAccounts.DisponentFahrerA)));
        Assert.Empty(others.Append(own).Except(await AllIdsAsync(await api.ClientAsync(TestAccounts.AdminA))));

        foreach (var hidden in others)
            using (var response = await disposition.GetAsync($"{Path}/{hidden}"))
                await ApiAssert.StatusAsync(HttpStatusCode.NotFound, response);

        var details = (await disposition.GetFromJsonAsync<NotificationDetailsDto>($"{Path}/{own}"))!;
        Assert.Equal((TestAccounts.DisponentA.Name, "Einzelne Personen"), (details.CreatedByName, details.RecipientGroup));
        var recipient = Assert.Single(details.Recipients);
        Assert.Equal((TestAccounts.FahrerA.Name, "f***@example.invalid"), (recipient.DisplayName, recipient.Email));
        var entry = await api.WithDbAsync(db => db.AuditLogs.SingleAsync(item => item.EntityId == own.ToString()));
        Assert.Equal((api.Data.InitiativeA, (await IdsAsync())[TestAccounts.DisponentA]), (entry.InitiativeId, entry.UserId));
    }

    // The outbox treats the kind of a mail as what it is, for example an invitation.
    [MariaDbTheory]
    [InlineData("UserCreated")]
    [InlineData("TripCancelled")]
    [InlineData("Info")]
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
    private async Task<HttpResponseMessage> SendAsync(string subject, string type = "GeneralInfo", int[]? initiativeIds = null, string[]? roles = null, int[]? userIds = null, HttpClient? client = null, Guid? id = null, string message = "Testtext")
    {
        client ??= await api.ClientAsync(TestAccounts.AdminA);
        return await client.PostAsJsonAsync(Path, new
        {
            id, subject, message, type, roles, userIds, everybody = roles is null && userIds is null,
            initiativeIds = userIds is null ? initiativeIds ?? [api.Data.InitiativeA] : null
        });
    }

    // Nothing is added to the choice, unlike above.
    private async Task<(string Subject, HttpResponseMessage Response)> SendAsWrittenAsync(TestAccount sender, string choice)
    {
        var subject = NewSubject();
        var body = JsonNode.Parse(choice.Replace("[A", $"[{api.Data.InitiativeA}").Replace("B]", $"{api.Data.InitiativeB}]"))!.AsObject();
        (body["subject"], body["message"], body["type"]) = (subject, "Testtext", "GeneralInfo");
        return (subject, await (await api.ClientAsync(sender)).PostAsJsonAsync(Path, body));
    }

    private static string? TypeOf(AuditLog entry) => JsonDocument.Parse(entry.MetadataJson!).RootElement.GetProperty("Type").GetString();

    private static string FieldsOf(AuditLog entry) => string.Join(" ", JsonDocument.Parse(entry.MetadataJson!).RootElement.EnumerateObject().Select(field => field.Name));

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

    private Task<string> LabelAsync(string subject)
        => api.WithDbAsync(db => db.Notifications.Where(item => item.Subject == subject).Select(item => item.RecipientGroup).SingleAsync());

    private static string HtmlOf(EmailOutbox mail) => JsonDocument.Parse(mail.TemplateDataJson!).RootElement.GetProperty("htmlBody").GetString()!;

    private async Task AddToAnotherInitiativeAsync()
    {
        var (id, _) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        await api.WithDbAsync(async db =>
        {
            var initiative = new Initiativen { Name = $"Testinitiative {Guid.NewGuid():N}", AngelegtAm = DateTime.UtcNow };
            db.Initiativen.Add(initiative);
            await db.SaveChangesAsync();
            return await db.Benutzer.Where(user => user.Id == id).ExecuteUpdateAsync(set => set.SetProperty(user => user.InitiativeId, initiative.Id));
        });
    }

    private Task<int> CountMailsAsync(string subject)
        => api.WithDbAsync(db => db.EmailOutbox.CountAsync(mail => mail.Subject == subject));

    private static string NewSubject() => $"Test {Guid.NewGuid():N}";
}
