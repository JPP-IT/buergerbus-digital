using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>A broadcast to more than a thousand people (F17.4): quickly in the queue, for everybody or for nobody, and with one entry in the log.</summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F17")]
public sealed class LargeBroadcastApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string Path = "/api/v1/admin/broadcast-emails";
    private const int People = 1_700;

    // The answer comes after everything is saved, so the time until then is also the time until everybody is in the queue.
    [MariaDbFact]
    public async Task ABroadcastToManyPeopleIsQueuedWithinFiveSeconds()
    {
        var (initiative, addresses) = await CreateManyPeopleAsync(People);
        var database = new Database();
        await using var server = ServerWith(database);
        using var admin = await AdminOfAsync(server);
        var fastest = TimeSpan.MaxValue;

        // Any computer can be busy for a moment. One of three tries has to show what the server can do.
        for (var tries = 1; tries <= 3 && fastest > TimeSpan.FromSeconds(5); tries++)
        {
            var (subject, entries) = (NewSubject(), await CountLogAsync());
            database.Commands = 0;
            var watch = Stopwatch.StartNew();
            using var response = await SendAsync(admin, initiative, subject, "Liebe Fahrerinnen und Fahrer,\nab Januar gelten neue Zeiten. Bitte prüft euren Plan & meldet euch.");
            var (time, commands) = (watch.Elapsed, database.Commands);

            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
            fastest = time < fastest ? time : fastest;
            // Does not depend on the computer. It was more than two for each person.
            Assert.InRange(commands, 1, People / 10);
            Assert.Equal(People, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("recipientCount").GetInt32());
            Assert.Equal(entries + 1, await CountLogAsync());
            await AssertEverybodyOnceAsync(subject, addresses);
        }

        Assert.InRange(fastest, TimeSpan.Zero, TimeSpan.FromSeconds(5));
    }

    // As long as allowed, and each new line needs six characters in the mail. All mails together are more than the 16 MB that
    // MariaDB accepts at once.
    [MariaDbFact]
    public async Task TheLongestMessageReachesManyPeopleAsWell()
    {
        var (initiative, addresses) = await CreateManyPeopleAsync(800);
        var subject = NewSubject();

        using var response = await SendAsync(await api.ClientAsync(TestAccounts.AdminA), initiative, subject, $"a{new string('\n', InputRules.MessageLength - 2)}b");

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        await AssertEverybodyOnceAsync(subject, addresses);
        Assert.InRange(await api.WithDbAsync(db => db.EmailOutbox.Where(mail => mail.Subject == subject).SumAsync(mail => (long)mail.TemplateDataJson!.Length)), 16 * 1024 * 1024, long.MaxValue);
    }

    // As after a crash or a restart of the server: the database loses the connection when a part of the mails is saved.
    [MariaDbFact]
    public async Task AfterACrashInTheMiddleAnotherTryReachesEverybodyOnce()
    {
        var (initiative, addresses) = await CreateManyPeopleAsync(300);
        var database = new Database { BeforeMails = (number, connection) => number != 3 ? Task.CompletedTask : api.WithDbAsync(db => db.Database.ExecuteSqlAsync($"KILL {connection}")) };
        await using var server = ServerWith(database);
        using var admin = await AdminOfAsync(server);
        var (subject, id, entries) = (NewSubject(), Guid.NewGuid(), await CountLogAsync());

        using (var failed = await SendAsync(admin, initiative, subject, "Testtext", id))
        {
            await ApiAssert.StatusAsync(HttpStatusCode.InternalServerError, failed);
            Assert.Equal(3, database.MailCommands);
            Assert.Equal((0, 0, 0), await CountAsync(subject));
            Assert.Equal(entries + 1, await CountLogAsync());
            Assert.Equal("BroadcastEmailFailed", await api.WithDbAsync(db => db.AuditLogs.OrderByDescending(entry => entry.Id).Select(entry => entry.Action).FirstAsync()));
        }

        using var again = await SendAsync(admin, initiative, subject, "Testtext", id);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, again);
        await AssertEverybodyOnceAsync(subject, addresses);
    }

    // Who has got the mail and when is told by the history. Only what goes wrong is worth another entry.
    [MariaDbFact]
    public async Task TheLogHasOneEntryForTheBroadcastAndOneForEachFailure()
    {
        var (initiative, addresses) = await CreateManyPeopleAsync(6);
        var (refused, givenUp, deleted) = (addresses[0], addresses[1], addresses[2]);
        var mailServer = new MailServer(refused, givenUp);
        await using var server = ServerWith(mailServer: mailServer);
        using var admin = await AdminOfAsync(server);
        var subject = NewSubject();
        await api.WithDbAsync(db => db.EmailOutbox.ExecuteDeleteAsync());
        using var response = await SendAsync(admin, initiative, subject, "Testtext");
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        await api.WithDbAsync(async db =>
        {
            await db.EmailOutbox.Where(mail => mail.Recipient == givenUp).ExecuteUpdateAsync(set => set.SetProperty(mail => mail.Attempts, 4));
            // As if the history was deleted before the administration has sent this mail once more. Then only the log can tell that it left.
            return await db.NotificationRecipients.Where(recipient => recipient.Email == deleted).ExecuteDeleteAsync();
        });
        // Not a part of the broadcast, and also for somebody who does not drive.
        await api.WithScopeAsync(async services =>
        {
            var person = await services.GetRequiredService<AppDbContext>().Benutzer.SingleAsync(user => user.Email == addresses[3]);
            await services.GetRequiredService<EmailOutboxService>().EnqueueAsync("TripCancelled", new RenderedEmail("Test", "Test", "Test"), person, initiative, isUrgent: false);
            return person.Id;
        });
        var number = await api.WithDbAsync(db => db.EmailOutbox.ToDictionaryAsync(mail => mail.Id.ToString(), mail => $"{mail.EmailType} {Array.IndexOf(addresses, mail.Recipient)}"));

        using (var worker = new EmailBackgroundWorker(server.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<EmailBackgroundWorker>.Instance) { Interval = TimeSpan.FromMilliseconds(50) })
        {
            await worker.StartAsync(CancellationToken.None);
            for (var watch = Stopwatch.StartNew(); mailServer.Tried.Count < 7; await Task.Delay(50))
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), "Der Mailversand hat die Mails nicht bearbeitet.");
            await worker.StopAsync(CancellationToken.None);
        }

        var log = await api.WithDbAsync(db => db.AuditLogs.Where(entry => entry.EntityType == "EmailOutbox").ToListAsync());
        Assert.Equal(["EMAIL_FAILED GeneralInfo 1", "EMAIL_QUEUED TripCancelled 3", "EMAIL_RETRY GeneralInfo 0", "EMAIL_SENT GeneralInfo 2", "EMAIL_SENT TripCancelled 3"],
            log.Where(entry => number.ContainsKey(entry.EntityId!)).Select(entry => $"{entry.Action} {number[entry.EntityId!]}").Order(StringComparer.Ordinal));
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("notificationId").GetString();
        Assert.Equal("BroadcastEmailQueued", await api.WithDbAsync(db => db.AuditLogs.Where(entry => entry.EntityId == id).Select(entry => entry.Action).SingleAsync()));
        var recipients = await api.WithDbAsync(db => db.Notifications.Where(item => item.Subject == subject).SelectMany(item => item.Recipients).ToListAsync());
        Assert.Equal(["Failed", "Pending", "Sent", "Sent", "Sent"], recipients.Select(recipient => recipient.Status).Order());
        Assert.All(recipients, recipient => Assert.Equal(recipient.Status == "Sent", recipient.SentAt.HasValue));
    }

    private static string NewSubject() => $"Test {Guid.NewGuid():N}";

    private Task<int> CountLogAsync() => api.WithDbAsync(db => db.AuditLogs.CountAsync());

    private Task<(int Broadcasts, int Recipients, int Mails)> CountAsync(string subject) => api.WithDbAsync(async db => (
        await db.Notifications.CountAsync(item => item.Subject == subject),
        await db.Notifications.Where(item => item.Subject == subject).SelectMany(item => item.Recipients).CountAsync(),
        await db.EmailOutbox.CountAsync(mail => mail.Subject == subject)));

    private async Task AssertEverybodyOnceAsync(string subject, string[] addresses)
    {
        var (mails, recipients) = await api.WithDbAsync(async db => (
            await db.EmailOutbox.Where(mail => mail.Subject == subject).Select(mail => new { mail.Recipient, mail.NotificationRecipientId, mail.Status, mail.IsUrgent }).ToListAsync(),
            await db.Notifications.Where(item => item.Subject == subject).SelectMany(item => item.Recipients).Select(recipient => new { recipient.Email, recipient.Id }).ToListAsync()));
        Assert.Equal(addresses.Order(), mails.Select(mail => mail.Recipient).Order());
        // The history has to find the person that belongs to a mail.
        Assert.Equal(recipients.Select(recipient => (recipient.Email, (Guid?)recipient.Id)).Order(), mails.Select(mail => (mail.Recipient, mail.NotificationRecipientId)).Order());
        Assert.All(mails, mail => Assert.Equal(("Pending", false), (mail.Status, mail.IsUrgent)));
    }

    /// <summary>In an initiative of their own, so that nobody else gets the broadcast.</summary>
    private Task<(int Initiative, string[] Addresses)> CreateManyPeopleAsync(int count) => api.WithDbAsync(async db =>
    {
        var name = $"{Guid.NewGuid():N}";
        var initiative = new Initiativen { Name = $"Test {name}", AngelegtAm = DateTime.UtcNow };
        db.Initiativen.Add(initiative);
        await db.SaveChangesAsync();
        // Nobody signs in with these accounts.
        db.Benutzer.AddRange(Enumerable.Range(1, count).Select(number => new Benutzer
        {
            Nutzername = $"Test Person {number}", Email = $"person-{number}-{name}@example.invalid", PasswortHash = "x", Aktiv = true, AngelegtAm = DateTime.UtcNow, InitiativeId = initiative.Id
        }));
        await db.SaveChangesAsync();
        return (initiative.Id, await db.Benutzer.Where(user => user.InitiativeId == initiative.Id).Select(user => user.Email).ToArrayAsync());
    });

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, int initiative, string subject, string message, Guid? id = null)
        => client.PostAsJsonAsync(Path, new { id, subject, message, type = "GeneralInfo", everybody = true, initiativeIds = new[] { initiative } });

    private WebApplicationFactory<AppDbContext> ServerWith(Database? database = null, IEmailService? mailServer = null)
        => api.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            if (mailServer is not null) services.AddSingleton(mailServer);
            if (database is not null) services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(database));
        }));

    private async Task<HttpClient> AdminOfAsync(WebApplicationFactory<AppDbContext> server)
    {
        var client = server.CreateClient();
        client.DefaultRequestHeaders.Authorization = (await api.ClientAsync(TestAccounts.AdminA)).DefaultRequestHeaders.Authorization;
        return client;
    }

    private sealed class MailServer(params string[] refused) : IEmailService
    {
        public ConcurrentQueue<string> Tried { get; } = [];

        public Task SendEmailAsync(string to, string subject, string htmlBody, CancellationToken ct)
        {
            Tried.Enqueue(to);
            return refused.Contains(to) ? throw new InvalidOperationException() : Task.CompletedTask;
        }
    }

    /// <summary>Counts what a server asks the database for.</summary>
    private sealed class Database : DbCommandInterceptor
    {
        private int commands, mailCommands;

        public int Commands { get => Volatile.Read(ref commands); set => Volatile.Write(ref commands, value); }

        public int MailCommands => Volatile.Read(ref mailCommands);

        /// <summary>Gets the number of the command that saves mails, and the number of the connection in the database.</summary>
        public Func<int, int, Task>? BeforeMails { get; init; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref commands);
            if (command.CommandText.Contains("INSERT INTO `EmailOutbox`", StringComparison.Ordinal) && Interlocked.Increment(ref mailCommands) is var number && BeforeMails is not null)
                await BeforeMails(number, ((MySqlConnection)command.Connection!).ServerThread);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref commands);
            return ValueTask.FromResult(result);
        }
    }
}
