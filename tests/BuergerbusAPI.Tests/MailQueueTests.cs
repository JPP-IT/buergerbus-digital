using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using MailKit.Net.Smtp;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using Xunit;

namespace BuergerbusAPI.Tests;

// Runs the mail worker itself. The test host has no mail server, so every attempt fails.
[Trait("Bereich", "Anmeldung")]
[Trait("Anforderung", "F01")]
public sealed class MailQueueTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const int LastAttempt = 5;

    [MariaDbFact]
    public async Task InvitationLinkIsDeletedAfterTheLastFailedAttempt()
    {
        var (_, email, _) = await api.InviteAsync();

        var mail = await FailAttemptAsync(email, LastAttempt);

        Assert.Equal("Failed", mail.Status);
        Assert.Null(mail.TemplateDataJson);
    }

    [MariaDbFact]
    public async Task InvitationKeepsItsTextWhileAttemptsRemain()
    {
        var (_, email, _) = await api.InviteAsync();

        var mail = await FailAttemptAsync(email, LastAttempt - 1);

        Assert.Equal("Pending", mail.Status);
        Assert.Contains("konto-aktivieren", mail.TemplateDataJson);
    }

    [MariaDbFact]
    public async Task OtherMailsKeepTheirTextForSendingAgain()
    {
        var (_, email) = await api.CreateExtraAccountAsync();
        using (var client = api.CreateAnonymousClient())
        using (var requested = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(email)))
            Assert.Equal(HttpStatusCode.OK, requested.StatusCode);

        var mail = await FailAttemptAsync(email, LastAttempt);

        Assert.Equal("Failed", mail.Status);
        Assert.Contains("reset-password", mail.TemplateDataJson);
    }

    // The worker looks for new mails several times a minute, the limit of the mail server counts per minute.
    [MariaDbFact]
    [Trait("Anforderung", "P6")]
    public async Task TheLimitCountsForTheWholePeriodAndNotForEachRun()
    {
        await api.WithDbAsync(db => db.EmailOutbox.ExecuteDeleteAsync());
        await QueueAsync(7);
        await SetMailsPerMinuteAsync(3);
        try
        {
            var period = TimeSpan.FromSeconds(1.5);
            using var worker = new EmailBackgroundWorker(
                api.Host.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<EmailBackgroundWorker>.Instance)
            {
                Interval = TimeSpan.FromMilliseconds(20), LimitPeriod = period
            };

            var watch = Stopwatch.StartNew();
            await worker.StartAsync(CancellationToken.None);
            await UntilAttemptedAsync(3, watch);
            await UntilAttemptedAsync(4, watch);
            var fourth = watch.Elapsed;
            await UntilAttemptedAsync(7, watch);
            var seventh = watch.Elapsed;
            await worker.StopAsync(CancellationToken.None);

            Assert.True(fourth >= period, $"Die vierte Mail kam schon nach {fourth}.");
            Assert.True(seventh >= 2 * period, $"Die siebte Mail kam schon nach {seventh}.");
        }
        finally
        {
            await SetMailsPerMinuteAsync(100);
        }
    }

    // The answer of a mail server repeats the address it refuses.
    [MariaDbFact]
    [Trait("Anforderung", "P6")]
    public async Task TheLogTellsTheKindOfFailureButNoAddress()
    {
        await api.WithDbAsync(db => db.EmailOutbox.ExecuteDeleteAsync());
        await QueueAsync(1);
        var log = new FullLog();
        await using var host = api.Host.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services => services.AddScoped<IEmailService, RefusingMailServer>());
            builder.ConfigureLogging(logging => logging.AddProvider(log).AddFilter<FullLog>(null, LogLevel.Trace));
        });
        using var worker = new EmailBackgroundWorker(
            host.Services.GetRequiredService<IServiceScopeFactory>(), host.Services.GetRequiredService<ILogger<EmailBackgroundWorker>>());

        await worker.StartAsync(CancellationToken.None);
        await UntilAttemptedAsync(1, Stopwatch.StartNew());
        await worker.StopAsync(CancellationToken.None);

        var mail = await api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().SingleAsync());
        var failure = Assert.Single(log.Messages, message => message.Contains(mail.Id.ToString()));
        Assert.Contains("SmtpCommandException 550", failure);
        Assert.DoesNotContain(log.Messages, message => message.Contains("example.invalid") || message.Contains("unbekanntes Postfach"));
        Assert.DoesNotContain("example.invalid", mail.LastError);
    }

    // The administration sends a mail again while the others are still on their way. It begins with its first attempt.
    [MariaDbFact]
    [Trait("Anforderung", "F12")]
    public async Task AMailSentAgainDuringARunGetsAllItsAttempts()
    {
        await api.WithDbAsync(db => db.EmailOutbox.ExecuteDeleteAsync());
        await QueueAsync(3);
        var refused = await api.WithDbAsync(async db =>
        {
            var mail = await db.EmailOutbox.OrderBy(item => item.CreatedAtUtc).FirstAsync();
            (mail.Recipient, mail.Attempts, mail.CreatedAtUtc) = (RefusingOneMailServer.Refused, 4, mail.CreatedAtUtc.AddMinutes(-1));
            await db.SaveChangesAsync();
            return mail.Id;
        });
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var server = new RefusingOneMailServer(async () =>
        {
            using var response = await admin.PostAsync($"/api/v1/admin/email/outbox/{refused}/retry", null);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        });
        await using var host = api.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<IEmailService>(server)));
        using var worker = new EmailBackgroundWorker(host.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<EmailBackgroundWorker>.Instance);

        await worker.StartAsync(CancellationToken.None);
        for (var watch = Stopwatch.StartNew(); await api.WithDbAsync(db => db.EmailOutbox.CountAsync(item => item.Status == "Sent")) < 2; await Task.Delay(50))
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), "Der Mailversand hat die Mails nicht verschickt.");
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal([RefusingOneMailServer.Refused, "test@example.invalid", RefusingOneMailServer.Refused, "test@example.invalid"], server.Tried);
        var mail = await api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().SingleAsync(item => item.Id == refused));
        Assert.Equal(("Pending", 1, "SMTP-Versand fehlgeschlagen."), (mail.Status, mail.Attempts, mail.LastError));
    }

    // An outage of the mail server can last for hours. With short pauses every mail would be given up by then.
    [MariaDbFact]
    [Trait("Anforderung", "F12")]
    public async Task EachFailedAttemptIsFollowedByALongerPause()
    {
        await api.WithDbAsync(db => db.EmailOutbox.ExecuteDeleteAsync());
        await QueueAsync(4);
        await api.WithDbAsync(async db =>
        {
            var attempts = 0;
            foreach (var mail in await db.EmailOutbox.ToListAsync())
                mail.Attempts = attempts++;
            return await db.SaveChangesAsync();
        });
        var before = DateTime.UtcNow;

        await RunAsync(new RefusingMailServer(), db => db.EmailOutbox.AllAsync(mail => mail.NextAttemptUtc > before));

        var mails = await api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().OrderBy(mail => mail.Attempts).ToListAsync());
        Assert.Equal([("Pending", 1), ("Pending", 2), ("Pending", 3), ("Pending", 4)], mails.Select(mail => (mail.Status, mail.Attempts)));
        var elapsed = DateTime.UtcNow - before;
        Assert.All(mails.Zip([1, 5, 30, 120]), pair => Assert.InRange(pair.First.NextAttemptUtc!.Value - before, TimeSpan.FromMinutes(pair.Second), TimeSpan.FromMinutes(pair.Second) + elapsed));
    }

    [MariaDbFact]
    [Trait("Anforderung", "F12")]
    public async Task TheAdministrationDecidesHowOftenAMailIsTried()
    {
        await api.WithDbAsync(db => db.EmailOutbox.ExecuteDeleteAsync());
        await QueueAsync(2);
        await api.WithDbAsync(async db =>
        {
            (await db.EmailOutbox.FirstAsync()).Attempts = 1;
            return await db.SaveChangesAsync();
        });
        await ChangeSettingsAsync(settings => settings with { MaxEmailAttempts = 2 });
        try
        {
            var before = DateTime.UtcNow;
            await RunAsync(new RefusingMailServer(), db => db.EmailOutbox.AllAsync(mail => mail.Status == "Failed" || mail.NextAttemptUtc > before));
        }
        finally
        {
            await ChangeSettingsAsync(settings => settings with { MaxEmailAttempts = 5 });
        }

        Assert.Equal([("Pending", 1), ("Failed", 2)], await api.WithDbAsync(async db =>
            (await db.EmailOutbox.AsNoTracking().OrderBy(mail => mail.Attempts).ToListAsync()).Select(mail => (mail.Status, mail.Attempts)).ToArray()));
    }

    // The page can be older than the mail. While it is being sent it would be sent twice.
    [MariaDbTheory]
    [InlineData("Pending")]
    [InlineData("Processing")]
    [InlineData("Sent")]
    [Trait("Anforderung", "F12")]
    public async Task OnlyAFailedMailCanBeSentAgain(string status)
    {
        await api.WithDbAsync(db => db.EmailOutbox.ExecuteDeleteAsync());
        await QueueAsync(1);
        await api.WithDbAsync(db => db.EmailOutbox.ExecuteUpdateAsync(set => set.SetProperty(mail => mail.Status, status).SetProperty(mail => mail.Attempts, 2)
            .SetProperty(mail => mail.ProcessingStartedAtUtc, DateTime.UtcNow).SetProperty(mail => mail.NextAttemptUtc, DateTime.UtcNow.AddMinutes(30))));
        var before = await ReadAsync();

        using var refused = await (await api.ClientAsync(TestAccounts.AdminA)).PostAsync($"/api/v1/admin/email/outbox/{before.Id}/retry", null);

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, refused);
        Assert.Equal("Nur fehlgeschlagene E-Mails können erneut versendet werden.", await refused.Content.ReadFromJsonAsync<string>());
        Assert.Equivalent(before, await ReadAsync());

        Task<EmailOutbox> ReadAsync() => api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().SingleAsync());
    }

    // Invitations and links for a new password must not wait until somebody has found the mistake.
    [MariaDbFact]
    [Trait("Anforderung", "F12")]
    public async Task WhatIsPreparedLeavesAlthoughBundlesAndOverviewsFail()
    {
        await api.WithDbAsync(db => db.EmailOutbox.ExecuteDeleteAsync());
        await QueueAsync(1);
        var broken = new BrokenScopes();

        await RunAsync(new RefusingOneMailServer(() => Task.CompletedTask), db => db.EmailOutbox.AllAsync(mail => mail.Status == "Sent"), services => services
            .AddSingleton(new MailBundleService(broken, NullLogger<MailBundleService>.Instance)).AddSingleton(new DailyOverviewService(broken, NullLogger<DailyOverviewService>.Instance)));

        Assert.True(broken.Asked >= 2);
    }

    // What the administration reads about a broadcast, and that the addresses do not stay in it.
    [MariaDbFact]
    [Trait("Anforderung", "F12")]
    public async Task ABroadcastTellsWhoHasGotIt()
    {
        await api.WithDbAsync(db => db.EmailOutbox.ExecuteDeleteAsync());
        var initiative = await api.WithDbAsync(async db =>
        {
            var added = new Initiativen { Name = $"Testinitiative {Guid.NewGuid():N}", AngelegtAm = DateTime.UtcNow };
            db.Initiativen.Add(added);
            await db.SaveChangesAsync();
            return added.Id;
        });
        for (var number = 0; number < 3; number++)
        {
            var (id, email) = await api.CreateExtraAccountAsync();
            await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id).ExecuteUpdateAsync(set => set
                .SetProperty(user => user.InitiativeId, initiative).SetProperty(user => user.Email, number == 2 ? RefusingOneMailServer.Refused : email)));
        }

        var admin = await api.ClientAsync(TestAccounts.AdminA);
        using var queued = await admin.PostAsJsonAsync("/api/v1/admin/broadcast-emails", new { subject = "Rundmail", message = "Test", type = "GeneralInfo", initiativeIds = new[] { initiative } });
        await ApiAssert.StatusAsync(HttpStatusCode.OK, queued);
        var broadcast = (await queued.Content.ReadFromJsonAsync<NotificationResultDto>())!.NotificationId;
        // It is refused for the last time, and after the others.
        await api.WithDbAsync(db => db.EmailOutbox.Where(mail => mail.Recipient == RefusingOneMailServer.Refused)
            .ExecuteUpdateAsync(set => set.SetProperty(mail => mail.Attempts, 4).SetProperty(mail => mail.CreatedAtUtc, DateTime.UtcNow.AddMinutes(1))));

        Assert.Equal("Pending: Pending Pending Pending", await StateAsync());
        await SetMailsPerMinuteAsync(1);
        try
        {
            await RunAsync(new RefusingOneMailServer(() => Task.CompletedTask), db => db.EmailOutbox.AnyAsync(mail => mail.Status == "Sent"));
        }
        finally
        {
            await SetMailsPerMinuteAsync(100);
        }

        Assert.Equal("Pending: Pending Pending Sent", await StateAsync());
        await RunAsync(new RefusingOneMailServer(() => Task.CompletedTask), db => db.EmailOutbox.AnyAsync(mail => mail.Status == "Failed"));
        Assert.Equal("PartiallyFailed: Failed Sent Sent", await StateAsync());
        Assert.All(await api.WithDbAsync(db => db.NotificationRecipients.Where(item => item.NotificationId == broadcast).Select(item => item.Email).ToListAsync()),
            address => Assert.Matches(@"^.\*\*\*@example\.invalid$", address));

        var failed = await api.WithDbAsync(db => db.EmailOutbox.Where(mail => mail.Status == "Failed").Select(mail => mail.Id).SingleAsync());
        using (var again = await admin.PostAsync($"/api/v1/admin/email/outbox/{failed}/retry", null))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, again);
        await RunAsync(new AcceptingMailServer(), db => db.EmailOutbox.AllAsync(mail => mail.Status == "Sent"));
        Assert.Equal("Sent: Sent Sent Sent", await StateAsync());

        async Task<string> StateAsync()
        {
            var details = (await admin.GetFromJsonAsync<NotificationDetailsDto>($"/api/v1/admin/broadcast-emails/{broadcast}"))!;
            return $"{details.Status}: {string.Join(" ", details.Recipients.Select(item => item.Status).Order(StringComparer.Ordinal))}";
        }
    }

    private async Task RunAsync(IEmailService server, Func<AppDbContext, Task<bool>> isDone, Action<IServiceCollection>? change = null)
    {
        await using var host = api.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(server);
            change?.Invoke(services);
        }));
        using var worker = new EmailBackgroundWorker(host.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<EmailBackgroundWorker>.Instance) { Interval = TimeSpan.FromMilliseconds(50) };
        await worker.StartAsync(CancellationToken.None);
        for (var watch = Stopwatch.StartNew(); !await api.WithDbAsync(isDone); await Task.Delay(50))
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), "Der Mailversand hat die Mails nicht bearbeitet.");
        await worker.StopAsync(CancellationToken.None);
    }

    private Task<int> QueueAsync(int count) => api.WithDbAsync(db =>
    {
        db.EmailOutbox.AddRange(Enumerable.Range(0, count).Select(_ => new EmailOutbox
        {
            Id = Guid.NewGuid(), Recipient = "test@example.invalid", Subject = "Test", EmailType = "Test", Status = "Pending",
            TemplateDataJson = """{"htmlBody":"Test"}""", CreatedAtUtc = DateTime.UtcNow, NextAttemptUtc = DateTime.UtcNow
        }));
        return db.SaveChangesAsync();
    });

    private Task<bool> SetMailsPerMinuteAsync(int count) => ChangeSettingsAsync(settings => settings with { MaxEmailsPerMinute = count });

    private Task<bool> ChangeSettingsAsync(Func<SystemSettingsDto, SystemSettingsDto> change) => api.WithScopeAsync(async services =>
    {
        var settings = services.GetRequiredService<SystemSettingsService>();
        await settings.UpdateAsync(change(SystemSettingsService.ToDto(await settings.ReadAsync())), 0, CancellationToken.None);
        return true;
    });

    // There is no mail server in the tests, so the attempt itself is what counts.
    private async Task UntilAttemptedAsync(int count, Stopwatch watch)
    {
        while (await api.WithDbAsync(db => db.EmailOutbox.CountAsync(item => item.Attempts > 0)) < count)
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"Es fehlt der Versuch für Mail {count}.");
            await Task.Delay(20);
        }
    }

    private async Task<EmailOutbox> FailAttemptAsync(string recipient, int attempt)
    {
        var id = await api.WithDbAsync(async db =>
        {
            var mail = await db.EmailOutbox.SingleAsync(item => item.Recipient == recipient);
            mail.Attempts = attempt - 1;
            mail.NextAttemptUtc = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
            return mail.Id;
        });

        using var worker = new EmailBackgroundWorker(
            api.Host.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<EmailBackgroundWorker>.Instance);
        await worker.StartAsync(CancellationToken.None);
        try
        {
            var watch = Stopwatch.StartNew();
            while (true)
            {
                var mail = await api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().SingleAsync(item => item.Id == id));
                if (mail.Attempts == attempt)
                    return mail;

                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), "Der Mailversand hat den Eintrag nicht bearbeitet.");
                await Task.Delay(100);
            }
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    private sealed class RefusingOneMailServer(Func<Task> duringTheSecond) : IEmailService
    {
        public const string Refused = "abgelehnt@example.invalid";
        public ConcurrentQueue<string> Tried { get; } = [];

        public async Task SendEmailAsync(string to, string subject, string htmlBody)
        {
            Tried.Enqueue(to);
            if (to == Refused)
                throw new InvalidOperationException();
            if (Tried.Count == 2)
                await duringTheSecond();
        }
    }

    private sealed class AcceptingMailServer : IEmailService
    {
        public Task SendEmailAsync(string to, string subject, string htmlBody) => Task.CompletedTask;
    }

    private sealed class BrokenScopes : IServiceScopeFactory
    {
        public int Asked { get; private set; }

        public IServiceScope CreateScope()
        {
            Asked++;
            throw new InvalidOperationException();
        }
    }

    private sealed class RefusingMailServer : IEmailService
    {
        public Task SendEmailAsync(string to, string subject, string htmlBody)
            => throw new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable,
                new MailboxAddress(null, to), $"5.1.1 <{to}>: unbekanntes Postfach");
    }

    private sealed class FullLog : ILoggerProvider, ILogger
    {
        public ConcurrentBag<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Dispose() { }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add($"{formatter(state, exception)} {exception}");
    }
}
