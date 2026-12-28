using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using MailKit.Net.Smtp;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>
/// Something comes between while a mail is being sent or its result is being stored. It still arrives only once, and the
/// administration reads what is true (F12.9).
/// </summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F12")]
public sealed class MailInterruptionTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>, IAsyncLifetime
{
    private const string Subject = "Geheimer Betreff", Text = "Geheimer Inhalt", LastMail = "schluss";
    private const string Unclear = "Unklar, ob die E-Mail angekommen ist: Der Versand wurde unterbrochen.";

    // Only a test that fails waits this long.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly FullLog log = new();

    public Task InitializeAsync() => api.WithDbAsync(db => db.EmailOutbox.ExecuteDeleteAsync());

    // In every one of these cases. The mail servers here repeat the address and the text in their errors, as real ones do.
    public Task DisposeAsync()
    {
        Assert.NotEmpty(log.Messages);
        Assert.DoesNotContain(log.Messages, message => message.Contains("@example.invalid") || message.Contains(Subject) || message.Contains(Text));
        return Task.CompletedTask;
    }

    [MariaDbFact]
    public async Task AMailTheMailServerHasNotTakenYetLeavesOnceAfterTheNextStart()
    {
        var mail = await QueueAsync(item => item.Attempts = 2);
        var connecting = Signal();
        await using (var host = Application(new FakeMailServer((_, ct) => { connecting.TrySetResult(); return Task.Delay(Timeout.Infinite, ct); })))
        {
            using var worker = Worker(host);
            await worker.StartAsync(CancellationToken.None);
            await connecting.Task.WaitAsync(Limit);
            Assert.Equal("Processing", (await ReadAsync(mail)).Status);

            await worker.StopAsync(CancellationToken.None).WaitAsync(Limit);
        }

        var stopped = await ReadAsync(mail);
        Assert.Equal(("Pending", 2, null), (stopped.Status, stopped.Attempts, stopped.LastError));

        var server = new FakeMailServer();
        await using var next = Application(server);
        await RunAsync(next);
        Assert.Equal(("Sent", 1), ((await ReadAsync(mail)).Status, server.TriedFor(mail)));
    }

    // Also if the database fails a few times just then. There is no time to wait for the next attempt.
    [MariaDbTheory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task WhoeverStopsWaitsForTheResultOfAMailThatIsBeingHandedOver(int failures)
    {
        var mail = await QueueAsync();
        var (handedOver, accepted, database) = (Signal(), Signal(), new FailingDatabase(isStored: false));
        var server = new FakeMailServer((_, _) => { handedOver.TrySetResult(); return accepted.Task; });
        await using var host = Application(server, database);
        using var worker = Worker(host, interval: TimeSpan.FromHours(1));
        await worker.StartAsync(CancellationToken.None);
        await handedOver.Task.WaitAsync(Limit);

        var stopping = worker.StopAsync(CancellationToken.None);
        Assert.False(stopping.IsCompleted);
        database.Failures = failures;
        accepted.SetResult();
        await stopping.WaitAsync(Limit);

        Assert.Equal(("Sent", 1, 0), ((await ReadAsync(mail)).Status, server.TriedFor(mail), database.Failures));
    }

    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task AMailWithoutAnAnswerIsNotSentAgainAndTheBroadcastTellsWhy()
    {
        var (broadcast, mails) = await QueueBroadcastAsync(1);
        var server = new FakeMailServer(NoAnswer);
        await using var host = Application(server);

        await RunAsync(host);

        var mail = await ReadAsync(mails[0]);
        Assert.Equal(("Failed", 1, Unclear, 1), (mail.Status, mail.Attempts, mail.LastError, server.TriedFor(mails[0])));
        // The administration can still decide to send it again.
        Assert.Contains(Text, mail.TemplateDataJson);
        var told = await ReadBroadcastAsync(broadcast);
        Assert.Equal(("Failed", "Failed", Unclear), (told.Status, told.Recipients[0].Status, told.Recipients[0].ErrorMessage));
    }

    // It contains a link that sets a password, and is only sent again with a new one.
    [MariaDbFact]
    public async Task TheTextOfAnInvitationWithoutAnAnswerIsNotKept()
    {
        var (_, invited, _) = await api.InviteAsync();
        var queued = await api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().SingleAsync(item => item.Recipient == invited));
        Assert.Equal("UserCreated", queued.EmailType);
        await using var host = Application(new FakeMailServer(NoAnswer));

        await RunAsync(host);

        var mail = await ReadAsync(queued);
        Assert.Equal(("Failed", Unclear, null), (mail.Status, mail.LastError, mail.TemplateDataJson));
    }

    // Sending and storing can take some minutes, so another server may still be at it.
    [MariaDbFact]
    public async Task OnlyAMailThatWasBegunLongAgoCountsAsInterrupted()
    {
        var now = DateTime.UtcNow;
        var crashed = await QueueAsync(item => (item.Status, item.ProcessingStartedAtUtc) = ("Processing", now.AddMinutes(-6)));
        var begun = await QueueAsync(item => (item.Status, item.ProcessingStartedAtUtc) = ("Processing", now.AddMinutes(-4)));
        var server = new FakeMailServer();
        await using var host = Application(server);

        await RunAsync(host);

        var (given, left) = (await ReadAsync(crashed), await ReadAsync(begun));
        Assert.Equal(("Failed", 1, Unclear, 0), (given.Status, given.Attempts, given.LastError, server.TriedFor(crashed)));
        Assert.Equal(("Processing", 0, null, 0), (left.Status, left.Attempts, left.LastError, server.TriedFor(begun)));
    }

    // The outbox keeps the number of an initiative that has been deleted since. The change log only accepts one that exists.
    [MariaDbFact]
    public async Task MailsOfADeletedInitiativeDoNotStopTheOthers()
    {
        const int Deleted = 9_000_001;
        var waiting = await QueueAsync(item => item.InitiativeId = Deleted);
        var longAgo = DateTime.UtcNow.AddMinutes(-6);
        var crashed = await QueueAsync(item => (item.InitiativeId, item.Status, item.ProcessingStartedAtUtc) = (Deleted, "Processing", longAgo));
        var failed = await QueueFailedAsync(Deleted);
        var existing = await QueueFailedAsync(api.Data.InitiativeA);
        var server = new FakeMailServer();
        await using var host = Application(server);
        using var admin = ClientOf(host, await api.ClientAsync(TestAccounts.AdminA));

        foreach (var mail in new[] { failed, existing })
        {
            using var answer = await ClickAsync(admin, mail);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, answer);
        }
        await RunAsync(host);

        Assert.Equal(("Sent", "Failed", "Sent"), ((await ReadAsync(waiting)).Status, (await ReadAsync(crashed)).Status, (await ReadAsync(failed)).Status));
        Assert.Equal((1, 0, 1), (server.TriedFor(waiting), server.TriedFor(crashed), server.TriedFor(failed)));
        string[] ids = [waiting.Id.ToString(), crashed.Id.ToString(), failed.Id.ToString()];
        Assert.Equal(["EMAIL_FAILED", "EMAIL_RETRY_MANUAL", "EMAIL_SENT", "EMAIL_SENT"],
            await api.WithDbAsync(db => db.AuditLogs.Where(entry => ids.Contains(entry.EntityId)).Select(entry => entry.Action).Order().ToListAsync()));
        // The entries of all other mails still tell the initiative.
        var known = existing.Id.ToString();
        Assert.Equal([api.Data.InitiativeA, api.Data.InitiativeA],
            await api.WithDbAsync(db => db.AuditLogs.Where(entry => entry.EntityId == known).Select(entry => entry.InitiativeId).ToListAsync()));
    }

    // Whatever the reason is: all other mails still leave.
    [MariaDbFact]
    public async Task AnInterruptedMailThatCannotBeStoredDoesNotStopTheOthers()
    {
        var longAgo = DateTime.UtcNow.AddMinutes(-6);
        var crashed = await QueueAsync(item => (item.Status, item.ProcessingStartedAtUtc) = ("Processing", longAgo));
        var server = new FakeMailServer();
        await using var host = Application(server, new BrokenDatabase(command => command.CommandText.Contains("FOR UPDATE", StringComparison.Ordinal)
            && command.Parameters.Cast<DbParameter>().Any(parameter => $"{parameter.Value}" == $"{crashed.Id}")));

        await RunAsync(host);

        Assert.Equal(("Processing", 0), ((await ReadAsync(crashed)).Status, server.TriedFor(crashed)));
    }

    // The worker gives up storing after 20 attempts and goes on. The mail has left, so it must not be sent again.
    [MariaDbFact]
    public async Task AResultThatCannotBeStoredIsNoReasonToSendAgain()
    {
        var mail = await QueueAsync();
        var database = new FailingDatabase(isStored: false);
        var server = new FakeMailServer((_, _) => { database.Failures = 20; return Task.CompletedTask; });
        await using var host = Application(server, database);

        await RunAsync(host);

        Assert.Equal(("Processing", 1, 0), ((await ReadAsync(mail)).Status, server.TriedFor(mail), database.Failures));
    }

    // Another server has given the mail up in the meantime, somebody has sent it again, and that is what is going on now.
    [MariaDbFact]
    public async Task ALateResultDoesNotCountForANewAttempt()
    {
        var mail = await QueueAsync();
        var server = new FakeMailServer(async (_, _) =>
        {
            var again = DateTime.UtcNow.AddSeconds(1);
            await api.WithDbAsync(db => db.EmailOutbox.Where(item => item.Id == mail.Id).ExecuteUpdateAsync(set => set.SetProperty(item => item.ProcessingStartedAtUtc, again)));
            throw new InvalidOperationException();
        });
        await using var host = Application(server);

        await RunAsync(host);

        var current = await ReadAsync(mail);
        Assert.Equal(("Processing", 0, null, 1), (current.Status, current.Attempts, current.LastError, server.TriedFor(mail)));
    }

    // Either nothing is stored, or only the answer of the database gets lost.
    [MariaDbTheory]
    [InlineData(3, false)]
    [InlineData(1, true)]
    public async Task AnAcceptedMailIsStoredExactlyOnceAfterTheDatabaseFailed(int failures, bool isStored)
    {
        var mail = await QueueAsync();
        var database = new FailingDatabase(isStored);
        var server = new FakeMailServer((_, _) => { database.Failures = failures; return Task.CompletedTask; });
        await using var host = Application(server, database);

        await RunAsync(host);

        Assert.Equal(("Sent", 1, 0), ((await ReadAsync(mail)).Status, server.TriedFor(mail), database.Failures));
        var id = mail.Id.ToString();
        Assert.Equal(1, await api.WithDbAsync(db => db.AuditLogs.CountAsync(entry => entry.Action == "EMAIL_SENT" && entry.EntityId == id)));
    }

    [MariaDbFact]
    public async Task OfManyClicksOnSendAgainAtTheSameTimeOneCounts()
    {
        var mail = await QueueFailedAsync();
        var (_, email) = await api.CreateExtraAccountAsync(AuthUtils.AdminRole);
        var server = new FakeMailServer();
        await using var host = Application(server);
        using var first = ClientOf(host, await api.ClientAsync(TestAccounts.AdminA));
        using var second = ClientOf(host, await api.LoginAsync(email, SeededApiFixture.Password));

        // All of them have read that the mail has failed before the first one can change it.
        var clicks = await api.WithDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.SqlQuery<Guid>($"SELECT Id FROM EmailOutbox WHERE Id = {mail.Id} FOR UPDATE").ToListAsync();
            Task<HttpResponseMessage>[] started = [.. Enumerable.Range(0, 8).Select(number => ClickAsync(number % 2 == 0 ? first : second, mail))];
            await UntilAsync(async () => await api.WithDbAsync(SeededApiFixture.CountWaitingAsync) == started.Length, "Nicht alle Klicks warten auf die E-Mail.");
            return started;
        });

        var answers = await Task.WhenAll(clicks).WaitAsync(Limit);
        Assert.Equal([HttpStatusCode.OK, .. Enumerable.Repeat(HttpStatusCode.BadRequest, 7)], answers.Select(answer => answer.StatusCode).Order());
        await RunAsync(host);
        Assert.Equal(("Sent", 1), ((await ReadAsync(mail)).Status, server.TriedFor(mail)));
    }

    // One of the two has read that it has failed. Until they go on, the mail has left because of the other one.
    [MariaDbFact]
    public async Task AClickThatIsOvertakenDoesNotSendAMailThatHasLeft()
    {
        var mail = await QueueFailedAsync();
        var (server, held) = (new FakeMailServer(), new HeldChange());
        await using var host = Application(server, held);
        using var admin = ClientOf(host, await api.ClientAsync(TestAccounts.AdminA));

        var overtaken = ClickAsync(admin, mail);
        await held.Arrived.WaitAsync(Limit);
        using (var other = await ClickAsync(admin, mail))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, other);
        await RunAsync(host);
        held.GoOn();

        using var answer = await overtaken.WaitAsync(Limit);
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, answer);
        Assert.Equal("Nur fehlgeschlagene E-Mails können erneut versendet werden.", await answer.Content.ReadFromJsonAsync<string>());
        await RunAsync(host);
        Assert.Equal(("Sent", 1), ((await ReadAsync(mail)).Status, server.TriedFor(mail)));
    }

    // Otherwise the page would report an error, although the mail leaves and nobody can see later who has sent it again.
    [MariaDbFact]
    public async Task AClickThatCannotBeLoggedChangesNothing()
    {
        var mail = await QueueFailedAsync();
        var isBroken = true;
        await using var host = Application(new FakeMailServer(), new BrokenDatabase(command => isBroken && command.CommandText.Contains("INSERT INTO `AuditLogs`", StringComparison.Ordinal)));
        using var admin = ClientOf(host, await api.ClientAsync(TestAccounts.AdminA));

        using (var answer = await ClickAsync(admin, mail))
            await ApiAssert.StatusAsync(HttpStatusCode.InternalServerError, answer);
        Assert.Equal(("Failed", Unclear), ((await ReadAsync(mail)).Status, (await ReadAsync(mail)).LastError));

        isBroken = false;
        using (var answer = await ClickAsync(admin, mail))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, answer);
        Assert.Equal("Pending", (await ReadAsync(mail)).Status);
    }

    // Each of the two servers would still see the mail of the other one waiting, and nobody would complete the broadcast.
    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task ABroadcastIsCompleteWhenTwoServersFinishItsLastMailsAtTheSameTime()
    {
        var (broadcast, mails) = await QueueBroadcastAsync(2);
        var (sending, both, database) = (0, Signal(), new MeetingBeforeStoring(async () => await api.WithDbAsync(SeededApiFixture.CountWaitingAsync) > 0));
        var server = new FakeMailServer((_, _) =>
        {
            if (Interlocked.Increment(ref sending) == 2)
            {
                database.IsActive = true;
                both.SetResult();
            }
            return both.Task;
        });
        await using var one = Application(server, database);
        await using var two = Application(server, database);
        using var workerOne = Worker(one);
        using var workerTwo = Worker(two);

        await Task.WhenAll(workerOne.StartAsync(CancellationToken.None), workerTwo.StartAsync(CancellationToken.None));
        await UntilAsync(async () => (await ReadAsync(mails[0])).Status == "Sent" && (await ReadAsync(mails[1])).Status == "Sent", "Die Rundmail wurde nicht verschickt.");
        await Task.WhenAll(workerOne.StopAsync(CancellationToken.None), workerTwo.StopAsync(CancellationToken.None)).WaitAsync(Limit);

        Assert.True(database.Met, "Die beiden Server waren nicht gleichzeitig fertig.");
        var told = await ReadBroadcastAsync(broadcast);
        Assert.Equal(("Sent", "Sent", "Sent"), (told.Status, told.Recipients[0].Status, told.Recipients[1].Status));
        Assert.NotNull(told.SentAt);
    }

    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task WhoeverIsSentAMailAgainWaitsInTheHistory()
    {
        var (broadcast, mails) = await QueueBroadcastAsync(3);
        await FinishAsync(broadcast, mails, "Failed", "Failed", "Sent");
        await using var host = Application(new FakeMailServer());
        using var admin = ClientOf(host, await api.ClientAsync(TestAccounts.AdminA));

        foreach (var (mail, status, states) in new[] { (mails[0], "PartiallyFailed", "Pending Failed Sent"), (mails[1], "Pending", "Pending Pending Sent") })
        {
            using var response = await ClickAsync(admin, mail);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);

            var told = await ReadBroadcastAsync(broadcast);
            var people = mails.Select(item => told.Recipients.Single(person => person.Id == item.NotificationRecipientId)).ToList();
            Assert.Equal((status, states), (told.Status, string.Join(" ", people.Select(person => person.Status))));
            Assert.All(people, person => Assert.Equal(person.Status == "Failed" ? Unclear : null, person.ErrorMessage));
            Assert.Equal([false, false, true], people.Select(person => person.SentAt.HasValue));
            // It is not finished any more.
            Assert.Null(told.SentAt);
        }
    }

    // Each of the two would still see the other one as it was, whoever comes first: all have failed, or all are waiting.
    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task TheHistoryIsRightWhenAMailIsSentAgainWhileTheLastOneIsFinished()
    {
        var (broadcast, mails) = await QueueBroadcastAsync(2);
        await FinishAsync(broadcast, mails[..1], "Failed");
        var database = new MeetingBeforeStoring(async () => await api.WithDbAsync(SeededApiFixture.CountWaitingAsync) > 0);
        HttpClient? admin = null;
        Task<HttpResponseMessage>? click = null;
        var server = new FakeMailServer((to, ct) =>
        {
            // This one is refused again and waits for its next attempt.
            if (to == mails[0].Recipient) throw new InvalidOperationException("Test");
            database.IsActive = true;
            click = Task.Run(() => ClickAsync(admin!, mails[0]));
            return NoAnswer(to, ct);
        });
        await using var host = Application(server, database);
        using var client = admin = ClientOf(host, await api.ClientAsync(TestAccounts.AdminA));

        await RunAsync(host);

        using var response = await click!.WaitAsync(Limit);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.True(database.Met, "Versand und Klick waren nicht gleichzeitig fertig.");
        var told = await ReadBroadcastAsync(broadcast);
        Assert.Equal(("PartiallyFailed", "Pending Failed"), (told.Status, string.Join(" ", mails.Select(mail => told.Recipients.Single(person => person.Id == mail.NotificationRecipientId).Status))));
        Assert.Null(told.SentAt);
    }

    private static Task NoAnswer(string to, CancellationToken ct) => throw new MailMayHaveArrivedException(new SmtpProtocolException($"<{to}> {Subject} {Text}"));

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static Task<HttpResponseMessage> ClickAsync(HttpClient admin, EmailOutbox mail) => admin.PostAsync($"/api/v1/admin/email/outbox/{mail.Id}/retry", null);

    // As on a server of its own.
    private WebApplicationFactory<AppDbContext> Application(FakeMailServer server, params IInterceptor[] database) => api.Host.WithWebHostBuilder(builder =>
    {
        builder.ConfigureTestServices(services => services.AddSingleton<IEmailService>(server)
            .ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(database)));
        builder.ConfigureLogging(logging => logging.AddProvider(log).AddFilter<FullLog>(null, LogLevel.Trace));
    });

    private static EmailBackgroundWorker Worker(WebApplicationFactory<AppDbContext> host, TimeSpan? interval = null)
        => new(host.Services.GetRequiredService<IServiceScopeFactory>(), host.Services.GetRequiredService<ILogger<EmailBackgroundWorker>>())
        {
            Interval = interval ?? TimeSpan.FromMilliseconds(50)
        };

    private static HttpClient ClientOf(WebApplicationFactory<AppDbContext> host, HttpClient signedIn)
    {
        var client = host.CreateClient();
        client.BaseAddress = new Uri("https://localhost");
        client.DefaultRequestHeaders.Authorization = signedIn.DefaultRequestHeaders.Authorization;
        return client;
    }

    // Until one more mail has left. It is the newest, so the worker has also passed by what it must not send now or not again.
    private async Task RunAsync(WebApplicationFactory<AppDbContext> host)
    {
        var last = await QueueAsync(item => (item.Recipient, item.CreatedAtUtc) = ($"{LastMail}@example.invalid", DateTime.UtcNow));
        using var worker = Worker(host);
        await worker.StartAsync(CancellationToken.None);
        await UntilAsync(async () => (await ReadAsync(last)).Status == "Sent", "Der Mailversand ist nicht fertig geworden.");
        await worker.StopAsync(CancellationToken.None).WaitAsync(Limit);
    }

    // Not more often: the database only renews its list of waiting transactions if nobody has read it for a tenth of a second.
    private static async Task UntilAsync(Func<Task<bool>> isDone, string message)
    {
        for (var watch = Stopwatch.StartNew(); !await isDone(); await Task.Delay(150))
            Assert.True(watch.Elapsed < Limit, message);
    }

    private Task<EmailOutbox> QueueFailedAsync(int? initiative = null)
        => QueueAsync(item => (item.Status, item.Attempts, item.LastError, item.InitiativeId) = ("Failed", 1, Unclear, initiative));

    private Task<EmailOutbox> QueueAsync(Action<EmailOutbox>? change = null) => api.WithDbAsync(async db =>
    {
        var mail = NewMail();
        change?.Invoke(mail);
        db.EmailOutbox.Add(mail);
        await db.SaveChangesAsync();
        return mail;
    });

    private Task<(Guid Broadcast, EmailOutbox[] Mails)> QueueBroadcastAsync(int recipients) => api.WithDbAsync(async db =>
    {
        var broadcast = new Notification { Id = Guid.NewGuid(), Type = "GeneralInfo", Subject = Subject, Message = Text, CreatedAt = DateTime.UtcNow, Status = "Pending", RecipientGroup = "Test" };
        var mails = new List<EmailOutbox>();
        for (var number = 1; number <= recipients; number++)
        {
            var mail = NewMail();
            (mail.NotificationId, mail.NotificationRecipientId) = (broadcast.Id, Guid.NewGuid());
            broadcast.Recipients.Add(new NotificationRecipient { Id = mail.NotificationRecipientId.Value, UserId = number, Email = mail.Recipient, DisplayName = "Test", Status = "Pending", CreatedAt = DateTime.UtcNow });
            mails.Add(mail);
        }
        db.Notifications.Add(broadcast);
        db.EmailOutbox.AddRange(mails);
        await db.SaveChangesAsync();
        return (broadcast.Id, mails.ToArray());
    });

    // As the worker leaves them.
    private Task FinishAsync(Guid broadcast, EmailOutbox[] mails, params string[] states) => api.WithDbAsync(async db =>
    {
        foreach (var (mail, state) in mails.Zip(states))
        {
            var error = state == "Failed" ? Unclear : null;
            await db.EmailOutbox.Where(item => item.Id == mail.Id).ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, state).SetProperty(item => item.Attempts, 1).SetProperty(item => item.LastError, error));
            await db.NotificationRecipients.Where(item => item.Id == mail.NotificationRecipientId).ExecuteUpdateAsync(set => set
                .SetProperty(item => item.Status, state).SetProperty(item => item.ErrorMessage, error).SetProperty(item => item.SentAt, state == "Sent" ? DateTime.UtcNow : null));
        }

        return await db.Notifications.Where(item => item.Id == broadcast).ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, "PartiallyFailed").SetProperty(item => item.SentAt, DateTime.UtcNow));
    });

    private static EmailOutbox NewMail() => new()
    {
        Id = Guid.NewGuid(), Recipient = $"empfang-{Guid.NewGuid():N}@example.invalid", Subject = Subject, EmailType = "Test", Status = "Pending",
        TemplateDataJson = $$"""{"htmlBody":"{{Text}}"}""", CreatedAtUtc = DateTime.UtcNow.AddMinutes(-1), NextAttemptUtc = DateTime.UtcNow.AddMinutes(-1)
    };

    private Task<EmailOutbox> ReadAsync(EmailOutbox mail) => api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().SingleAsync(item => item.Id == mail.Id));

    private Task<Notification> ReadBroadcastAsync(Guid id) => api.WithDbAsync(db => db.Notifications.AsNoTracking().Include(item => item.Recipients).SingleAsync(item => item.Id == id));

    // The last mail of a run is always accepted.
    private sealed class FakeMailServer(Func<string, CancellationToken, Task>? answer = null) : IEmailService
    {
        private readonly ConcurrentQueue<string> tried = [];

        public int TriedFor(EmailOutbox mail) => tried.Count(address => address == mail.Recipient);

        public Task SendEmailAsync(string to, string subject, string htmlBody, CancellationToken ct)
        {
            tried.Enqueue(to);
            return answer is null || to.StartsWith(LastMail, StringComparison.Ordinal) ? Task.CompletedTask : answer(to, ct);
        }
    }

    // Fails when something is to be stored for good, or right after it.
    private sealed class FailingDatabase(bool isStored) : DbTransactionInterceptor
    {
        public int Failures;

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (!isStored) Fail();
            return ValueTask.FromResult(result);
        }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (isStored) Fail();
            return Task.CompletedTask;
        }

        private void Fail()
        {
            if (Failures == 0) return;
            Failures--;
            throw new TimeoutException("Test");
        }
    }

    private sealed class BrokenDatabase(Func<DbCommand, bool> isBroken) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
            => isBroken(command) ? throw new TimeoutException("Test") : ValueTask.FromResult(result);
    }

    // Nobody stores before the other one is as far, or waits until the first one has finished.
    private sealed class MeetingBeforeStoring(Func<Task<bool>> isSomebodyWaiting) : DbTransactionInterceptor
    {
        private int arrived;

        public volatile bool IsActive;
        public volatile bool Met;

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (IsActive && Interlocked.Increment(ref arrived) == 1)
            {
                await UntilAsync(async () => Volatile.Read(ref arrived) > 1 || await isSomebodyWaiting(), "Der zweite Server ist nicht so weit gekommen.");
                Met = true;
            }
            return result;
        }
    }

    // Holds the first change of a mail in the outbox.
    private sealed class HeldChange : DbCommandInterceptor
    {
        private readonly TaskCompletionSource arrived = Signal(), goOn = Signal();

        public Task Arrived => arrived.Task;

        public void GoOn() => goOn.SetResult();

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await HoldAsync(command);
            return result;
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            await HoldAsync(command);
            return result;
        }

        private Task HoldAsync(DbCommand command)
            => command.CommandText.Contains("UPDATE `EmailOutbox`", StringComparison.Ordinal) && arrived.TrySetResult() ? goOn.Task : Task.CompletedTask;
    }
}
