using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using MailKit.Net.Smtp;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;

namespace BuergerbusAPI.Services;

/// <summary>
/// Sends what is in the outbox. The status of a mail decides who may send it: only what is "Pending" can be claimed, and only
/// once. A mail is sent again if it is certain that it has not arrived, but not if nobody knows (F12.9).
/// </summary>
public sealed class EmailBackgroundWorker(IServiceScopeFactory scopeFactory, ILogger<EmailBackgroundWorker> logger) : BackgroundService
{
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.Zero, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2)];

    // Sending takes a minute at most (SmtpEmailService.MaxDuration). Whoever has not stored the result by then has crashed or has no database.
    private static readonly TimeSpan GivenUpAfter = TimeSpan.FromMinutes(5);

    private const int TriesToStore = 20;

    private const string Unclear = "Unklar, ob die E-Mail angekommen ist: Der Versand wurde unterbrochen.";

    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(10);

    // MaxEmailsPerMinute counts for this period and not for each run, whether a mail was accepted or not.
    public TimeSpan LimitPeriod { get; init; } = TimeSpan.FromMinutes(1);

    private enum Outcome { Sent, Failed, Unknown, NotTried }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await ProcessBatchAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested) { logger.LogError(ex, "Fehler im E-Mail-Outbox-Worker."); }
            await Task.Delay(Interval, stoppingToken);
        }
    }

    private async Task ProcessBatchAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        // The mails that are already prepared do not depend on it.
        try { await scope.ServiceProvider.GetRequiredService<MailBundleService>().SendDueAsync(DateTime.UtcNow, ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested) { logger.LogError(ex, "Die vorgemerkten Meldungen konnten nicht gelesen werden."); }
        try { await scope.ServiceProvider.GetRequiredService<DailyOverviewService>().SendDueAsync(DateTime.UtcNow, ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested) { logger.LogError(ex, "Die Tagesübersichten konnten nicht vorbereitet werden."); }

        var settings = await scope.ServiceProvider.GetRequiredService<SystemSettingsService>().GetAsync(ct);
        var givenUp = DateTime.UtcNow - GivenUpAfter;
        foreach (var interrupted in await scope.ServiceProvider.GetRequiredService<AppDbContext>().EmailOutbox
            .AsNoTracking().Where(item => item.Status == "Processing" && item.ProcessingStartedAtUtc < givenUp).ToListAsync(ct))
        {
            logger.LogWarning("E-Mail-Outbox-Eintrag {EmailId}: Der Versand wurde unterbrochen. Er wird nicht wiederholt, weil die E-Mail angekommen sein kann.", interrupted.Id);
            // The next run tries again. Until then the mails that are waiting must not be held up.
            try { await StoreOnceAsync(interrupted, Outcome.Unknown, settings.MaxEmailAttempts); }
            catch (Exception ex) { LogNotStored(ex, interrupted.Id); }
        }

        // One at a time: an urgent mail that is queued while a broadcast is being sent is the next one (F12.5). From time to
        // time the news above get their turn as well, however long the broadcast is.
        for (var watch = Stopwatch.StartNew(); watch.Elapsed < LimitPeriod && await ClaimNextAsync(settings.MaxEmailsPerMinute, ct) is { } email;)
            await StoreAsync(email, await SendAsync(email, ct), settings.MaxEmailAttempts, ct);
        // The mail history is deleted by the daily retention cleanup.
    }

    /// <summary>The next mail, which belongs to this server from now on. None if nothing is waiting or the limit is reached.</summary>
    private async Task<EmailOutbox?> ClaimNextAsync(int limit, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        // Several servers share the limit. Otherwise each of them could count before the others have begun. The roles are only
        // the lock, as for the last administrator: they always exist, the settings only after they have been saved once.
        await db.Database.SqlQuery<int>($"SELECT Id FROM Rollen ORDER BY Id FOR UPDATE").ToListAsync(ct);
        var now = DateTime.UtcNow;
        // Counted in the database, so a restart does not begin anew. Attempts of a clock that was fast do not count for hours.
        var (from, to) = (now - LimitPeriod, now + LimitPeriod);
        if (await db.EmailOutbox.CountAsync(item => item.ProcessingStartedAtUtc > from && item.ProcessingStartedAtUtc < to, ct) >= Math.Clamp(limit, 1, 500))
            return null;

        var next = await db.EmailOutbox.AsNoTracking().Where(item => item.Status == "Pending" && item.NextAttemptUtc <= now)
            .OrderByDescending(item => item.IsUrgent).ThenBy(item => item.CreatedAtUtc).FirstOrDefaultAsync(ct);
        // From here on it is not stopped any more, so that no mail is left behind that nobody has sent.
        if (next is null || await db.EmailOutbox.Where(item => item.Id == next.Id && item.Status == "Pending").ExecuteUpdateAsync(set => set
            .SetProperty(item => item.Status, "Processing").SetProperty(item => item.ProcessingStartedAtUtc, now), CancellationToken.None) == 0)
            return null;

        await transaction.CommitAsync(CancellationToken.None);
        next.ProcessingStartedAtUtc = now;
        return next;
    }

    private async Task<Outcome> SendAsync(EmailOutbox email, CancellationToken ct)
    {
        try
        {
            var document = JsonDocument.Parse(email.TemplateDataJson ?? "{}");
            var body = document.RootElement.TryGetProperty("htmlBody", out var html) ? html.GetString() : null;
            if (string.IsNullOrWhiteSpace(body)) throw new InvalidOperationException("E-Mail-Inhalt fehlt.");
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IEmailService>().SendEmailAsync(email.Recipient, email.Subject, body, ct);
            return Outcome.Sent;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Outcome.NotTried;
        }
        catch (MailMayHaveArrivedException ex)
        {
            logger.LogWarning("E-Mail-Outbox-Eintrag {EmailId}: Der Mailserver hat die E-Mail bekommen, aber nicht bestätigt ({Failure}). Sie wird nicht noch einmal versendet.", email.Id, DescribeFailure(ex.InnerException!));
            return Outcome.Unknown;
        }
        catch (Exception ex)
        {
            logger.LogWarning("E-Mail-Outbox-Eintrag {EmailId} konnte nicht versendet werden: {Failure}", email.Id, DescribeFailure(ex));
            return Outcome.Failed;
        }
    }

    // The mail server has decided. If the database is away just now, that must not be forgotten: the mail would be unclear.
    private async Task StoreAsync(EmailOutbox claimed, Outcome outcome, int maxAttempts, CancellationToken ct)
    {
        for (var tries = 1; ; tries++)
        {
            try
            {
                await StoreOnceAsync(claimed, outcome, maxAttempts);
                return;
            }
            catch (Exception ex) when (tries < TriesToStore)
            {
                LogNotStored(ex, claimed.Id);
                // When the application is stopped, it tries again without waiting.
                await Task.Delay(Interval, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private void LogNotStored(Exception ex, Guid id)
        => logger.LogError(ex, "E-Mail-Outbox-Eintrag {EmailId}: Das Ergebnis des Versands konnte nicht gespeichert werden.", id);

    private async Task StoreOnceAsync(EmailOutbox claimed, Outcome outcome, int maxAttempts)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<AuditService>();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        // Otherwise it is stored already: only the answer of the database was lost, or another server has given it up. Then
        // somebody may have sent it again, and this result says nothing about that attempt.
        if (await db.EmailOutbox.FromSql($"SELECT * FROM EmailOutbox WHERE Id = {claimed.Id} AND Status = 'Processing' AND ProcessingStartedAtUtc = {claimed.ProcessingStartedAtUtc} FOR UPDATE").ToListAsync() is not [var email])
            return;

        var initiative = await audit.ExistingInitiativeAsync(email.InitiativeId);
        switch (outcome)
        {
            case Outcome.Sent:
                email.Status = "Sent"; email.SentAtUtc = DateTime.UtcNow; email.LastError = null; email.TemplateDataJson = null; email.Recipient = MaskEmail(email.Recipient);
                var isInHistory = await UpdateNotificationAsync(db, email, null);
                // A broadcast has one entry for all its mails (F17), because its history tells when each of them has left. The
                // history can be deleted before a mail that is sent once more.
                if (!isInHistory || !NotificationService.BroadcastTypes.Contains(email.EmailType)) Audit("EMAIL_SENT", "success");
                break;
            case Outcome.NotTried:
                email.Status = "Pending";
                break;
            default:
                email.Attempts++;
                email.LastError = outcome == Outcome.Unknown ? Unclear : "SMTP-Versand fehlgeschlagen.";
                if (outcome == Outcome.Unknown || email.Attempts >= Math.Clamp(maxAttempts, 1, 5))
                {
                    email.Status = "Failed";
                    // Invitations are only sent again with a new link, so the old one is not kept.
                    if (email.EmailType == "UserCreated") email.TemplateDataJson = null;
                    await UpdateNotificationAsync(db, email, outcome == Outcome.Unknown ? Unclear : "E-Mail konnte nicht versendet werden.");
                    Audit("EMAIL_FAILED", "failure");
                }
                else
                {
                    email.Status = "Pending"; email.NextAttemptUtc = DateTime.UtcNow.Add(RetryDelays[Math.Min(email.Attempts, RetryDelays.Length - 1)]);
                    Audit("EMAIL_RETRY", "retry");
                }
                break;
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        void Audit(string action, string result)
            => audit.Add(action, "EmailOutbox", result, entityId: email.Id.ToString(), initiativeId: initiative, metadata: new { email.EmailType, email.Attempts });
    }

    // Without the text of the exception, because mail servers repeat the address in their answer.
    private static string DescribeFailure(Exception ex) => ex switch
    {
        SmtpCommandException command => $"{nameof(SmtpCommandException)} {(int)command.StatusCode}",
        SocketException socket => $"{nameof(SocketException)} {socket.SocketErrorCode}",
        _ => ex.GetType().Name
    };

    /// <param name="error">Missing if the mail was sent.</param>
    /// <returns>Whether the history has the recipient of this mail.</returns>
    private static async Task<bool> UpdateNotificationAsync(AppDbContext db, EmailOutbox email, string? error)
    {
        if (!email.NotificationId.HasValue || !email.NotificationRecipientId.HasValue) return false;
        // Two servers that finish the last two mails of a broadcast would each still see the other one waiting.
        await db.Database.SqlQuery<Guid>($"SELECT Id FROM Notifications WHERE Id = {email.NotificationId.Value} FOR UPDATE").ToListAsync();
        var notification = await db.Notifications.Include(item => item.Recipients).FirstOrDefaultAsync(item => item.Id == email.NotificationId.Value);
        if (notification?.Recipients.FirstOrDefault(item => item.Id == email.NotificationRecipientId.Value) is not { } recipient) return false;
        recipient.Status = error is null ? "Sent" : "Failed"; recipient.SentAt = error is null ? DateTime.UtcNow : null; recipient.ErrorMessage = error; recipient.Email = MaskEmail(recipient.Email);
        var statuses = notification.Recipients.Select(item => item.Status).ToList();
        notification.Status = statuses.All(item => item == "Sent") ? "Sent" : statuses.All(item => item == "Failed") ? "Failed" : statuses.Any(item => item == "Failed") ? "PartiallyFailed" : "Pending";
        if (statuses.All(item => item is "Sent" or "Failed")) notification.SentAt = DateTime.UtcNow;
        return true;
    }

    private static string MaskEmail(string email) { var at = email.IndexOf('@'); return at <= 1 ? "***" : $"{email[0]}***{email[at..]}"; }
}
