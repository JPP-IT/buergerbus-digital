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
