using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BuergerbusAPI.Tests;

// The whole way of a mail: from what happens in the application through the outbox and the mail server into the mailbox.
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F12")]
public sealed class MailDeliveryTests : MailApiTests
{
    private readonly EmailSettings settings;

    public MailDeliveryTests(SeededApiFixture fixture) : base(fixture)
    {
        settings = api.Host.Services.GetRequiredService<EmailSettings>();
        settings.FromName = "Bürgerbus Süd";
        TestMailServer.Use(settings);
    }

    [MailServerFact]
    public async Task AMailAboutARideArrivesOnce()
    {
        var driver = await AddDriverWithMailAsync();
        var ride = await PlanAsync(NextStart(), driver.Driver);
        var id = await api.WithDbAsync(db => db.EmailOutbox.Where(mail => mail.Recipient == driver.Email).Select(mail => mail.Id).SingleAsync());

        await SendAllAsync();
        await SendAllAsync();

        var mail = Assert.Single(await TestMailServer.ReceivedAsync(driver.Email));
        Assert.Equal(("Bürgerbus Süd", "buergerbus@example.invalid"), (mail.From.Name, mail.From.Address));
        Assert.Equal(driver.Email, Assert.Single(mail.To).Address);
        Assert.Equal($"Neue Fahrt am {ride.Datum:dd.MM.yyyy}", mail.Subject);
        foreach (var text in new[] { mail.Text, mail.Html })
        {
            Assert.Contains($"{ride.Datum:dd.MM.yyyy}", text);
            Assert.DoesNotContain("Anna", text);
        }
        // Neither the address nor the text is kept.
        var sent = await api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().SingleAsync(item => item.Id == id));
        Assert.Equal(("Sent", null, $"{driver.Email[0]}***@example.invalid"), (sent.Status, sent.TemplateDataJson, sent.Recipient));
    }

    [MailServerFact]
    public async Task EveryKindOfMailArrivesAsItWasWritten()
    {
        // The link of the example for a new password. Without it that mail would be kept back.
        var (account, _) = await api.CreateExtraAccountAsync();
        await api.WithDbAsync(db =>
        {
            db.PasswordResetTokens.Add(new PasswordResetToken { UserId = account, TokenHash = PasswordResetTokenHelper.HashToken("test-token"), CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddHours(1) });
            return db.SaveChangesAsync();
        });
        var expected = new Dictionary<string, RenderedEmail>();
        foreach (var type in EmailTemplateService.Types)
        {
            var address = $"{type.ToLowerInvariant()}-{Guid.NewGuid():N}@example.invalid";
            expected[address] = await api.WithScopeAsync(async services =>
            {
                var mail = await services.GetRequiredService<EmailTemplateService>().RenderAsync(type, EmailTemplateService.SampleContext(type));
                await services.GetRequiredService<EmailOutboxService>().EnqueueAsync(type, address, "Jörg Größe", mail.Subject, mail.Html, isUrgent: false);
                return mail;
            });
        }

        await SendAllAsync();

        foreach (var (address, mail) in expected)
        {
            var received = Assert.Single(await TestMailServer.ReceivedAsync(address));
            Assert.Equal((mail.Subject, Lines(mail.Html)), (received.Subject, Lines(received.Html)));
            Assert.DoesNotContain("{{", received.Subject + received.Html);
            // For mail programs that show no HTML.
            Assert.NotEmpty(received.Text.Trim());
            Assert.DoesNotContain("<", received.Text);
        }
    }

    [MailServerFact]
    public async Task WhatIsNotUrgentArrivesTogetherAndWhatIsDeselectedNotAtAll()
    {
        var (driver, colleague) = (await AddDriverWithMailAsync(), await AddDriverWithMailAsync());
        using (var saved = await (await api.LoginAsync(colleague.Email, SeededApiFixture.Password))
            .PutAsJsonAsync("/api/v1/users/me/mail-settings", new UpdateMailEinstellungenRequest(new() { ["NeueFahrten"] = false })))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);

        api.Host.SendsNewsAtOnce = false;
        try
        {
            var days = new List<DateTime>();
            foreach (var who in new[] { driver, driver, colleague })
                days.Add((await PlanAsync(NextStart(), who.Driver)).Datum);
            await SendAllAsync();
            Assert.Empty(await TestMailServer.ReceivedAsync(driver.Email));

            // The hour is over.
            await api.WithScopeAsync(async services =>
            {
                await services.GetRequiredService<MailBundleService>().SendDueAsync(DateTime.UtcNow + MailBundleService.Interval);
                return true;
            });
            await SendAllAsync();

            var mail = Assert.Single(await TestMailServer.ReceivedAsync(driver.Email));
            AssertInOrder(mail.Text, $"{days[0]:dd.MM.yyyy}", $"{days[1]:dd.MM.yyyy}");
            Assert.DoesNotContain($"{days[2]:dd.MM.yyyy}", mail.Text);
            Assert.Empty(await TestMailServer.ReceivedAsync(colleague.Email));
        }
        finally
        {
            api.Host.SendsNewsAtOnce = true;
        }
    }

    [MailServerFact]
    public async Task AfterAnOutageOfTheMailServerEveryMailArrivesOnce()
    {
        var (_, invited, token) = await api.InviteAsync();
        var driver = await AddDriverWithMailAsync();
        await PlanAsync(NextStart(), driver.Driver);
        string[] everybody = [invited, driver.Email];

        // Nobody answers at this port.
        settings.SmtpPort = 1;
        await SendAllAsync();
        Assert.Equal([("Pending", 1), ("Pending", 1)], await StatesAsync(everybody));

        TestMailServer.Use(settings);
        // Not before the pause is over.
        await SendAllAsync();
        Assert.Empty(await TestMailServer.ReceivedAsync(invited));
        await api.WithDbAsync(db => db.EmailOutbox.Where(mail => everybody.Contains(mail.Recipient)).ExecuteUpdateAsync(set => set.SetProperty(mail => mail.NextAttemptUtc, DateTime.UtcNow)));
        await SendAllAsync();
        await SendAllAsync();

        Assert.Equal(token, SeededApiFixture.ReadLinkToken(Assert.Single(await TestMailServer.ReceivedAsync(invited)).Text));
        Assert.Single(await TestMailServer.ReceivedAsync(driver.Email));
    }

    // From the page to the mailbox and back into the history, as the disposition uses it (F17).
    [MailServerFact]
    [Trait("Anforderung", "F17")]
    public async Task ABroadcastOfTheDispositionArrivesAndItsHistoryTellsSo()
    {
        var people = new[] { await api.CreateExtraAccountAsync(AuthUtils.FahrerRole), await api.CreateExtraAccountAsync(AuthUtils.GastRole) };
        var notChosen = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        using var queued = await disposition.PostAsJsonAsync("/api/v1/admin/broadcast-emails",
            new { subject = "Sommerfest <2027>", message = "Am 3. Juli.\nKaffee & Kuchen", type = "GeneralInfo", userIds = people.Select(person => person.Id) });
        await ApiAssert.StatusAsync(HttpStatusCode.OK, queued);
        var broadcast = (await queued.Content.ReadFromJsonAsync<NotificationResultDto>())!.NotificationId;

        await SendAllAsync();
        await SendAllAsync();

        foreach (var (id, email) in people)
        {
            var name = await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id).Select(user => user.Nutzername).SingleAsync());
            var mail = Assert.Single(await TestMailServer.ReceivedAsync(email));
            Assert.Equal("Sommerfest <2027>", mail.Subject);
            Assert.Equal(email, Assert.Single(mail.To).Address);
            AssertInOrder(mail.Text, "Sommerfest <2027>", $"Hallo {name},", "Am 3. Juli.", "Kaffee & Kuchen");
        }
        Assert.Empty(await TestMailServer.ReceivedAsync(notChosen.Email));
        var history = (await disposition.GetFromJsonAsync<NotificationDetailsDto>($"/api/v1/admin/broadcast-emails/{broadcast}"))!;
        Assert.Equal(("Sent", 2), (history.Status, history.Recipients.Count(person => person.Status == "Sent")));
    }

    // As when a new version is started while the old one is still sending.
    [MailServerFact]
    [Trait("Anforderung", "F17")]
    public async Task ABroadcastArrivesOnceForEverybodyAlthoughOneOfTwoWorkersIsReplaced()
    {
        var everybody = await BroadcastAsync(12);
        var begun = new ConcurrentQueue<string>();
        using var held = new SemaphoreSlim(0);
        var goOn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // After four mails each worker is held with one that it has claimed and not handed over yet.
        await using var host = HostWith(new ObservedMailServer(settings)
        {
            Before = async to =>
            {
                begun.Enqueue(to);
                if (begun.Count <= 4) return;
                held.Release();
                await goOn.Task;
            }
        });
        using var stopped = CreateWorker(host.Services);
        using var other = CreateWorker(host.Services);
        using var replacement = CreateWorker(host.Services);

        await stopped.StartAsync(CancellationToken.None);
        await other.StartAsync(CancellationToken.None);
        for (var worker = 0; worker < 2; worker++)
            Assert.True(await held.WaitAsync(TimeSpan.FromSeconds(60)), "Es versenden nicht beide zugleich.");
        var stopping = stopped.StopAsync(CancellationToken.None);
        goOn.SetResult();
        await stopping;
        await replacement.StartAsync(CancellationToken.None);
        await UntilNothingIsLeftAsync();
        await other.StopAsync(CancellationToken.None);
        await replacement.StopAsync(CancellationToken.None);

        foreach (var address in everybody)
            Assert.Single(await TestMailServer.ReceivedAsync(address));
        // Only the mail that was interrupted has been begun a second time.
        Assert.Equal(everybody.Length + 1, begun.Count(everybody.Contains));
    }

    [MailServerFact]
    [Trait("Anforderung", "F17")]
    public async Task AnUrgentMailArrivesBeforeTheRestOfABroadcast()
    {
        var everybody = await BroadcastAsync(6);
        var period = TimeSpan.FromSeconds(3);
        var sent = 0;
        var invited = (Email: "", Token: "");
        var arrivedBefore = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        await SetMailsPerMinuteAsync(2);
        try
        {
            // The worker sends one after the other, so nothing else is under way while this runs.
            await using var host = HostWith(new ObservedMailServer(settings)
            {
                After = async to =>
                {
                    // With this one the limit is used up.
                    if (++sent == 2)
                        (_, invited.Email, invited.Token) = await api.InviteAsync();
                    else if (to == invited.Email)
                        arrivedBefore.TrySetResult((await Task.WhenAll(everybody.Select(TestMailServer.ReceivedAsync))).Sum(mails => mails.Count));
                }
            });
            using var worker = CreateWorker(host.Services, period);
            await worker.StartAsync(CancellationToken.None);
            var arrived = await arrivedBefore.Task.WaitAsync(TimeSpan.FromSeconds(60));
            await worker.StopAsync(CancellationToken.None);

            Assert.Equal(2, arrived);
        }
        finally
        {
            await SetMailsPerMinuteAsync(100);
        }

        Assert.Equal(invited.Token, SeededApiFixture.ReadLinkToken(Assert.Single(await TestMailServer.ReceivedAsync(invited.Email)).Text));
        // It has waited for the limit like all others. The database rounds the times.
        var started = await api.WithDbAsync(db => db.EmailOutbox.Where(mail => mail.ProcessingStartedAtUtc != null)
            .OrderBy(mail => mail.ProcessingStartedAtUtc).Select(mail => mail.ProcessingStartedAtUtc!.Value).Take(3).ToListAsync());
        Assert.True(started[2] - started[0] >= period - TimeSpan.FromMilliseconds(1), $"Die dritte E-Mail folgte schon nach {started[2] - started[0]}.");

        await SendAllAsync();
        foreach (var address in everybody)
            Assert.Single(await TestMailServer.ReceivedAsync(address));
    }

    private static string Lines(string text) => text.ReplaceLineEndings("\n").Trim();

    private Task<(string, int)[]> StatesAsync(string[] recipients) => api.WithDbAsync(async db
        => (await db.EmailOutbox.AsNoTracking().Where(mail => recipients.Contains(mail.Recipient)).ToListAsync()).Select(mail => (mail.Status, mail.Attempts)).ToArray());

    // The only mails in the outbox, one for each member of a new initiative.
    private async Task<string[]> BroadcastAsync(int count)
    {
        var (initiative, _) = await AddInitiativeAsync();
        var members = new List<string>();
        while (members.Count < count)
            members.Add((await AddMemberAsync(initiative, AuthUtils.DisponentRole)).Email);
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        await api.WithDbAsync(db => db.EmailOutbox.ExecuteDeleteAsync());
        using var queued = await admin.PostAsJsonAsync("/api/v1/admin/broadcast-emails",
            new { subject = "Rundmail", message = "Test", type = "GeneralInfo", everybody = true, initiativeIds = new[] { initiative } });
        await ApiAssert.StatusAsync(HttpStatusCode.OK, queued);
        Assert.Equal(members.Order(), await api.WithDbAsync(db => db.EmailOutbox.Select(mail => mail.Recipient).Order().ToListAsync()));
        return [.. members];
    }

    private Task<bool> SetMailsPerMinuteAsync(int count) => api.WithScopeAsync(async services =>
    {
        var system = services.GetRequiredService<SystemSettingsService>();
        await system.UpdateAsync(SystemSettingsService.ToDto(await system.ReadAsync()) with { MaxEmailsPerMinute = count }, 0, CancellationToken.None);
        return true;
    });

    private WebApplicationFactory<AppDbContext> HostWith(IEmailService server)
        => api.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton(server)));

    private static EmailBackgroundWorker CreateWorker(IServiceProvider services, TimeSpan? limitPeriod = null)
        => new(services.GetRequiredService<IServiceScopeFactory>(), NullLogger<EmailBackgroundWorker>.Instance)
        {
            Interval = TimeSpan.FromMilliseconds(50), LimitPeriod = limitPeriod ?? TimeSpan.FromMinutes(1)
        };

    // The worker of the application, until nothing is left to send at the moment. The last mail is always one more, so the
    // worker has also passed by what it must not send now or not again.
    private async Task SendAllAsync()
    {
        await api.WithScopeAsync(services => services.GetRequiredService<EmailOutboxService>()
            .EnqueueAsync("Test", $"schluss-{Guid.NewGuid():N}@example.invalid", null, "Schluss", "<p>Schluss</p>", isUrgent: false));
        using var worker = CreateWorker(api.Host.Services);
        await worker.StartAsync(CancellationToken.None);
        await UntilNothingIsLeftAsync();
        await worker.StopAsync(CancellationToken.None);
    }

    private async Task UntilNothingIsLeftAsync()
    {
        for (var watch = Stopwatch.StartNew(); await IsSomethingLeftAsync(DateTime.UtcNow); await Task.Delay(50))
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), "Der Mailversand ist nicht fertig geworden.");
    }

    // With the time of this computer, as in the worker. Inside the query it would be the one of the database, which can be another.
    private Task<bool> IsSomethingLeftAsync(DateTime nowUtc)
        => api.WithDbAsync(db => db.EmailOutbox.AnyAsync(mail => mail.Status == "Processing" || (mail.Status == "Pending" && mail.NextAttemptUtc <= nowUtc)));

    /// <summary>The real way into the mailbox. The test can do something before and after it, while the worker is busy with this mail.</summary>
    private sealed class ObservedMailServer(EmailSettings settings) : IEmailService
    {
        public Func<string, Task> Before { get; init; } = _ => Task.CompletedTask;
        public Func<string, Task> After { get; init; } = _ => Task.CompletedTask;

        public async Task SendEmailAsync(string to, string subject, string htmlBody, CancellationToken ct)
        {
            await Before(to);
            await new SmtpEmailService(settings).SendEmailAsync(to, subject, htmlBody, ct);
            await After(to);
        }
    }
}
