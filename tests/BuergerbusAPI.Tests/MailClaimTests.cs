using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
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
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>
/// Which mail is the next one, and when (F12.9): the limit per minute, several servers, and urgent mails during a broadcast.
/// How long an attempt lasts is different on every computer. So the limit is checked with the times in the database.
/// </summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F12")]
public sealed class MailClaimTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string Urgent = "dringend@example.invalid";

    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan Period = TimeSpan.FromSeconds(1.5);

    // Longer than any test, so nothing gets free again.
    private static readonly TimeSpan LongPeriod = TimeSpan.FromMinutes(10);

    [MariaDbFact]
    public async Task ARestartDoesNotBeginTheLimitAnew()
    {
        await PrepareAsync(limit: 3, mails: 2);
        var mailServer = new FakeMailServer();
        await using var server = ServerWith(mailServer);

        await RunAsync(Period, () => mailServer.Received.Count == 2, server);
        await QueueAsync(5);
        await RunAsync(Period, () => mailServer.Received.Count == 7, server);

        await AssertLimitAsync(api, 3, Period);
    }

    [MariaDbFact]
    public async Task SeveralServersShareTheLimitAndSendNoMailTwice()
    {
        var recipients = await PrepareAsync(limit: 5, mails: 24);
        var mailServer = new FakeMailServer();
        await using var first = ServerWith(mailServer);
        await using var second = ServerWith(mailServer);
        await using var third = ServerWith(mailServer);

        await RunAsync(Period, () => mailServer.Received.Distinct().Count() == 24, first, second, third);

        Assert.Equal(recipients.Order(), mailServer.Received.Order());
        await AssertLimitAsync(api, 5, Period);
    }

    // One more mail is allowed. If both servers counted before one of them has begun, each of them would send one.
    [MariaDbFact]
    public async Task WhileOneServerCountsTheOthersWait()
    {
        await PrepareAsync(limit: 100, mails: 2);
        await AddAttemptsAsync(99, DateTime.UtcNow);
        // As after the installation: there is no row for the settings until the administration saves them for the first time.
        await api.WithDbAsync(db => db.SystemSettings.ExecuteDeleteAsync());
        var mailServer = new FakeMailServer();
        var (hasCounted, goesOn, hasOvertaken) = (new TaskCompletionSource(), new TaskCompletionSource(), new TaskCompletionSource());
        var slowCount = new QueryWatch(QueryWatch.Count, async number =>
        {
            hasCounted.TrySetResult();
            if (number == 1) await goesOn.Task;
        });
        var otherCount = new QueryWatch(QueryWatch.Count, number =>
        {
            // The second time it has already sent a mail.
            if (number == 2) hasOvertaken.TrySetResult();
            return Task.CompletedTask;
        });
        await using var slow = ServerWith(mailServer, slowCount);
        await using var other = ServerWith(mailServer, otherCount);
        using var slowWorker = WorkerOf(slow, LongPeriod);
        using var otherWorker = WorkerOf(other, LongPeriod);

        try
        {
            await slowWorker.StartAsync(CancellationToken.None);
            await hasCounted.Task.WaitAsync(TimeSpan.FromSeconds(60));
            await otherWorker.StartAsync(CancellationToken.None);
            await await Task.WhenAny(hasOvertaken.Task, api.WithDbAsync(async db =>
            {
                await SeededApiFixture.SomebodyWaitsAsync(db);
                return true;
            }));
            goesOn.SetResult();
            await UntilAsync(() => slowCount.Times >= 3 && otherCount.Times >= 3);
        }
        finally
        {
            goesOn.TrySetResult();
            await Task.WhenAll(slowWorker.StopAsync(CancellationToken.None), otherWorker.StopAsync(CancellationToken.None));
        }

        Assert.Single(mailServer.Received);
    }

    // Between looking for the next mail and taking it, another server has taken it.
    [MariaDbFact]
    public async Task OnlyAMailThatIsStillWaitingIsTaken()
    {
        await PrepareAsync(limit: 100, mails: 1);
        var mailServer = new FakeMailServer();
        var choice = new QueryWatch(QueryWatch.Choice, async number =>
        {
            if (number > 1) return;
            var now = DateTime.UtcNow;
            await api.WithDbAsync(db => db.EmailOutbox.ExecuteUpdateAsync(set => set
                .SetProperty(mail => mail.Status, "Processing").SetProperty(mail => mail.ProcessingStartedAtUtc, now)));
        });
        await using var server = ServerWith(mailServer, choice);

        await RunAsync(LongPeriod, () => choice.Times >= 3, server);

        Assert.Empty(mailServer.Received);
        Assert.Equal(("Processing", 0), await api.WithDbAsync(async db =>
        {
            var mail = await db.EmailOutbox.AsNoTracking().SingleAsync();
            return (mail.Status, mail.Attempts);
        }));
    }

    // Otherwise nobody would get a mail until the clock has caught up.
    [MariaDbFact]
    public async Task AttemptsOfAClockThatWasFastDoNotStopTheSending()
    {
        await PrepareAsync(limit: 2, mails: 1);
        await AddAttemptsAsync(2, DateTime.UtcNow.AddHours(1));
        var mailServer = new FakeMailServer();
        await using var server = ServerWith(mailServer);

        await RunAsync(TimeSpan.FromMinutes(1), () => !mailServer.Received.IsEmpty, server);

        Assert.Single(mailServer.Received);
    }

    // The mail server counts them too, and a broadcast to many wrong addresses must not become faster than allowed.
    [MariaDbFact]
    public async Task RefusedMailsCountForTheLimitAsWell()
    {
        await PrepareAsync(limit: 2, mails: 6);
        var mailServer = new FakeMailServer(_ => throw new InvalidOperationException());
        await using var server = ServerWith(mailServer);

        await RunAsync(Period, () => mailServer.Received.Count == 6, server);

        Assert.Equal(6, await api.WithDbAsync(db => db.EmailOutbox.CountAsync(mail => mail.Status == "Pending" && mail.Attempts == 1)));
        await AssertLimitAsync(api, 2, Period);
    }

    // It is queued at the worst moment: the broadcast has just used up the limit, and most of it is still to come.
    [MariaDbFact]
    public async Task AnUrgentMailIsTheFirstOneAfterTheLimit()
    {
        await PrepareAsync(limit: 3, mails: 60);
        var mailServer = new FakeMailServer(number => number != 3 ? Task.CompletedTask : api.WithScopeAsync(services =>
            services.GetRequiredService<EmailOutboxService>().EnqueueAsync("PasswordReset", Urgent, null, "Test", "Test", isUrgent: true)));
        await using var server = ServerWith(mailServer);

        await RunAsync(Period, () => mailServer.Received.Contains(Urgent), server);

        Assert.Equal(3, mailServer.Received.ToList().IndexOf(Urgent));
        await AssertLimitAsync(api, 3, Period);
        var waited = await api.WithDbAsync(async db =>
        {
            var mail = await db.EmailOutbox.AsNoTracking().SingleAsync(item => item.IsUrgent);
            return mail.ProcessingStartedAtUtc!.Value - mail.CreatedAtUtc;
        });
        // The computer may be slow, but the whole broadcast would take half a minute.
        Assert.InRange(waited, TimeSpan.Zero, Period + Interval + TimeSpan.FromSeconds(15));
    }

    // It waits until the limit allows the next mail, or for one the mail server does not answer, and then for the next run.
    [Fact]
    public void WithTheUsualTimesAnUrgentMailBeginsWithinTwoMinutes()
    {
        using var worker = new EmailBackgroundWorker(null!, NullLogger<EmailBackgroundWorker>.Instance);
        var longest = Math.Max(worker.LimitPeriod.TotalSeconds, new SmtpEmailService(new EmailSettings()).MaxDuration.TotalSeconds);

        Assert.InRange(longest + worker.Interval.TotalSeconds, 1, 119);
    }

    // A broadcast without an end: each mail is followed by another one, and the limit is never reached.
    [MariaDbFact]
    public async Task WaitingNewsDoNotWaitForTheEndOfABroadcast()
    {
        await PrepareAsync(limit: 500, mails: 1);
        var driver = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var mailServer = new FakeMailServer(async number =>
        {
            await QueueAsync(1);
            // After the first look for news.
            if (number == 1) await AddNewsAsync(driver.Id);
        });
        await using var server = ServerWith(mailServer);

        await RunAsync(TimeSpan.FromSeconds(0.5), () => mailServer.Received.Contains(driver.Email), server);

        Assert.Single(mailServer.Received, driver.Email);
    }

    /// <summary>In any period there are no more attempts than allowed: the one after the next <paramref name="limit"/> begins a whole period later.</summary>
    internal static async Task AssertLimitAsync(SeededApiFixture api, int limit, TimeSpan period)
    {
        var begun = await api.WithDbAsync(db => db.EmailOutbox.Where(mail => mail.ProcessingStartedAtUtc != null)
            .OrderBy(mail => mail.ProcessingStartedAtUtc).Select(mail => mail.ProcessingStartedAtUtc!.Value).ToListAsync());
        Assert.True(begun.Count > limit, "Die Grenze wurde nicht erreicht.");
        // The database rounds the times.
        Assert.All(begun.Skip(limit).Zip(begun), pair => Assert.InRange(pair.First - pair.Second, period - TimeSpan.FromMilliseconds(1), TimeSpan.MaxValue));
    }

    /// <summary>Only these mails are waiting. Returns who gets them.</summary>
    private async Task<string[]> PrepareAsync(int limit, int mails)
    {
        await api.WithDbAsync(db => db.EmailOutbox.ExecuteDeleteAsync());
        await api.WithScopeAsync(services =>
        {
            var settings = services.GetRequiredService<SystemSettingsService>();
            return settings.UpdateAsync(SystemSettingsService.ToDto(new SystemSettings()) with { MaxEmailsPerMinute = limit }, 0, CancellationToken.None);
        });
        return await QueueAsync(mails);
    }

    private Task<string[]> QueueAsync(int count) => AddMailsAsync(count, "Pending", null);

    private Task<string[]> AddAttemptsAsync(int count, DateTime startedAtUtc) => AddMailsAsync(count, "Sent", startedAtUtc);

    private Task<string[]> AddMailsAsync(int count, string status, DateTime? startedAtUtc) => api.WithDbAsync(async db =>
    {
        var mails = Enumerable.Range(0, count).Select(_ => new EmailOutbox
        {
            Id = Guid.NewGuid(), Recipient = $"test-{Guid.NewGuid():N}@example.invalid", Subject = "Test", EmailType = "GeneralInfo", Status = status,
            TemplateDataJson = """{"htmlBody":"Test"}""", CreatedAtUtc = DateTime.UtcNow, NextAttemptUtc = DateTime.UtcNow, ProcessingStartedAtUtc = startedAtUtc
        }).ToArray();
        db.EmailOutbox.AddRange(mails);
        await db.SaveChangesAsync();
        return mails.Select(mail => mail.Recipient).ToArray();
    });

    // Of a ride that does not exist any more. It has waited long enough.
    private Task<int> AddNewsAsync(int user) => api.WithDbAsync(db =>
    {
        var start = RideTimes.LocalNow().Date.AddDays(10).AddHours(9);
        var ride = new RideFacts(9_000_001, api.Data.InitiativeA, RidePhase.Planned, "Zugewiesen", 9_000_001, start.Date, start, null, start.AddHours(1), "Testziel", "standard", false, null);
        var news = MailBundleService.About(new RideEvent(RideEvents.Cancelled, ride, 9_000_001), user, isUrgent: false);
        news.CreatedAtUtc -= MailBundleService.Interval;
        db.WaitingNews.Add(news);
        return db.SaveChangesAsync();
    });

    private WebApplicationFactory<AppDbContext> ServerWith(IEmailService mailServer, QueryWatch? watch = null)
        => api.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(mailServer);
            if (watch is not null)
                services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(watch));
        }));

    private static EmailBackgroundWorker WorkerOf(WebApplicationFactory<AppDbContext> server, TimeSpan period)
        => new(server.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<EmailBackgroundWorker>.Instance) { Interval = Interval, LimitPeriod = period };

    // Afterwards what has begun is finished and stored.
    private static async Task RunAsync(TimeSpan period, Func<bool> isDone, params WebApplicationFactory<AppDbContext>[] servers)
    {
        var workers = servers.Select(server => WorkerOf(server, period)).ToList();
        try
        {
            await Task.WhenAll(workers.Select(worker => worker.StartAsync(CancellationToken.None)));
            await UntilAsync(isDone);
        }
        finally
        {
            await Task.WhenAll(workers.Select(worker => worker.StopAsync(CancellationToken.None)));
            workers.ForEach(worker => worker.Dispose());
        }
    }

    private static async Task UntilAsync(Func<bool> isDone)
    {
        for (var watch = Stopwatch.StartNew(); !isDone(); await Task.Delay(50))
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), "Der Mailversand hat die Mails nicht bearbeitet.");
    }

    /// <param name="during">What happens while the mail with this number is handed over.</param>
    private sealed class FakeMailServer(Func<int, Task>? during = null) : IEmailService
    {
        public ConcurrentQueue<string> Received { get; } = [];

        public async Task SendEmailAsync(string to, string subject, string htmlBody, CancellationToken ct)
        {
            Received.Enqueue(to);
            if (during is not null)
                await during(Received.Count);
        }
    }

    /// <summary>Counts how often a server has asked the database for something, and can stop it right after the answer.</summary>
    private sealed class QueryWatch(string query, Func<int, Task> afterwards) : DbCommandInterceptor
    {
        public const string Count = "`ProcessingStartedAtUtc` > ";
        public const string Choice = "ORDER BY `e`.`IsUrgent` DESC";

        private int times;

        public int Times => Volatile.Read(ref times);

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains(query, StringComparison.Ordinal))
                await afterwards(Interlocked.Increment(ref times));
            return result;
        }
    }
}
