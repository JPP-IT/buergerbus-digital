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

    private Task<int> QueueAsync(int count) => api.WithDbAsync(db =>
    {
        db.EmailOutbox.AddRange(Enumerable.Range(0, count).Select(_ => new EmailOutbox
        {
            Id = Guid.NewGuid(), Recipient = "test@example.invalid", Subject = "Test", EmailType = "Test", Status = "Pending",
            TemplateDataJson = """{"htmlBody":"Test"}""", CreatedAtUtc = DateTime.UtcNow, NextAttemptUtc = DateTime.UtcNow
        }));
        return db.SaveChangesAsync();
    });

    private Task<bool> SetMailsPerMinuteAsync(int count) => api.WithScopeAsync(async services =>
    {
        var settings = services.GetRequiredService<SystemSettingsService>();
        await settings.UpdateAsync(SystemSettingsService.ToDto(await settings.ReadAsync()) with { MaxEmailsPerMinute = count }, 0, CancellationToken.None);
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
}
