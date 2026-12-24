using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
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

    private static string Lines(string text) => text.ReplaceLineEndings("\n").Trim();

    private Task<(string, int)[]> StatesAsync(string[] recipients) => api.WithDbAsync(async db
        => (await db.EmailOutbox.AsNoTracking().Where(mail => recipients.Contains(mail.Recipient)).ToListAsync()).Select(mail => (mail.Status, mail.Attempts)).ToArray());

    // The worker of the application, until nothing is left to send at the moment. The last mail is always one more, so the
    // worker has also passed by what it must not send now or not again.
    private async Task SendAllAsync()
    {
        await api.WithScopeAsync(services => services.GetRequiredService<EmailOutboxService>()
            .EnqueueAsync("Test", $"schluss-{Guid.NewGuid():N}@example.invalid", null, "Schluss", "<p>Schluss</p>", isUrgent: false));
        using var worker = new EmailBackgroundWorker(api.Host.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<EmailBackgroundWorker>.Instance)
        {
            Interval = TimeSpan.FromMilliseconds(50)
        };
        await worker.StartAsync(CancellationToken.None);
        for (var watch = Stopwatch.StartNew(); await IsSomethingLeftAsync(DateTime.UtcNow); await Task.Delay(50))
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), "Der Mailversand ist nicht fertig geworden.");
        await worker.StopAsync(CancellationToken.None);
    }

    // With the time of this computer, as in the worker. Inside the query it would be the one of the database, which can be another.
    private Task<bool> IsSomethingLeftAsync(DateTime nowUtc)
        => api.WithDbAsync(db => db.EmailOutbox.AnyAsync(mail => mail.Status == "Processing" || (mail.Status == "Pending" && mail.NextAttemptUtc <= nowUtc)));
}
