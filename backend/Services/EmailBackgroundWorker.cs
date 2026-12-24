using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using MailKit.Net.Smtp;
using Microsoft.EntityFrameworkCore;
using System.Net.Sockets;
using System.Text.Json;

namespace BuergerbusAPI.Services;

public sealed class EmailBackgroundWorker(IServiceScopeFactory scopeFactory, ILogger<EmailBackgroundWorker> logger) : BackgroundService
{
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.Zero, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2)];

    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(10);

    // MaxEmailsPerMinute counts for this period and not for each run, whether a mail was accepted or not.
    public TimeSpan LimitPeriod { get; init; } = TimeSpan.FromMinutes(1);

    private readonly Queue<DateTime> recentAttempts = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await ProcessBatchAsync(stoppingToken); }
            catch (Exception ex) { logger.LogError(ex, "Fehler im E-Mail-Outbox-Worker."); }
            await Task.Delay(Interval, stoppingToken);
        }
    }

    private async Task ProcessBatchAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // The mails that are already prepared do not depend on it.
        try { await scope.ServiceProvider.GetRequiredService<MailBundleService>().SendDueAsync(DateTime.UtcNow, ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested) { logger.LogError(ex, "Die vorgemerkten Meldungen konnten nicht gelesen werden."); }
        try { await scope.ServiceProvider.GetRequiredService<DailyOverviewService>().SendDueAsync(DateTime.UtcNow, ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested) { logger.LogError(ex, "Die Tagesübersichten konnten nicht vorbereitet werden."); }

        var settings = await scope.ServiceProvider.GetRequiredService<SystemSettingsService>().GetAsync(ct);
        var now = DateTime.UtcNow;
        while (recentAttempts.TryPeek(out var oldest) && oldest <= now - LimitPeriod) recentAttempts.Dequeue();
        var remaining = Math.Clamp(settings.MaxEmailsPerMinute, 1, 500) - recentAttempts.Count;
        // One at a time: an urgent mail that is queued while a broadcast is being sent is the next one (F12.5).
        for (; remaining > 0; remaining--)
        {
            now = DateTime.UtcNow;
            // Otherwise a mail that the administration sends again meanwhile keeps the attempts it had before.
            db.ChangeTracker.Clear();
            var next = await db.EmailOutbox.Where(item => (item.Status == "Pending" && item.NextAttemptUtc <= now) || (item.Status == "Processing" && item.ProcessingStartedAtUtc < now.AddMinutes(-5)))
                .OrderByDescending(item => item.IsUrgent).ThenBy(item => item.CreatedAtUtc).FirstOrDefaultAsync(ct);
            if (next is null) return;
            next.Status = "Processing"; next.ProcessingStartedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            recentAttempts.Enqueue(DateTime.UtcNow);
            await SendAsync(scope, next.Id, settings.MaxEmailAttempts, ct);
        }
        // The mail history is deleted by the daily retention cleanup.
    }

    private async Task SendAsync(IServiceScope scope, Guid id, int maxAttempts, CancellationToken ct)
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var email = await db.EmailOutbox.FirstAsync(item => item.Id == id, ct);
        var audit = scope.ServiceProvider.GetRequiredService<AuditService>();
        try
        {
            var document = JsonDocument.Parse(email.TemplateDataJson ?? "{}");
            var body = document.RootElement.TryGetProperty("htmlBody", out var html) ? html.GetString() : null;
            if (string.IsNullOrWhiteSpace(body)) throw new InvalidOperationException("E-Mail-Inhalt fehlt.");
            await scope.ServiceProvider.GetRequiredService<IEmailService>().SendEmailAsync(email.Recipient, email.Subject, body);
            email.Status = "Sent"; email.SentAtUtc = DateTime.UtcNow; email.LastError = null; email.TemplateDataJson = null; email.Recipient = MaskEmail(email.Recipient);
            await UpdateNotificationAsync(db, email, "Sent", ct);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("EMAIL_SENT", "EmailOutbox", "success", entityId: email.Id.ToString(), initiativeId: email.InitiativeId, metadata: new { email.EmailType, email.Attempts });
        }
        catch (Exception ex)
        {
            logger.LogWarning("E-Mail-Outbox-Eintrag {EmailId} konnte nicht versendet werden: {Failure}", id, DescribeFailure(ex));
            email.Attempts++;
            email.LastError = "SMTP-Versand fehlgeschlagen.";
            if (email.Attempts >= Math.Clamp(maxAttempts, 1, 5))
            {
                email.Status = "Failed";
                // Invitations are only sent again with a new link, so the old one is not kept.
                if (email.EmailType == "UserCreated") email.TemplateDataJson = null;
                await UpdateNotificationAsync(db, email, "Failed", ct);
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("EMAIL_FAILED", "EmailOutbox", "failure", entityId: email.Id.ToString(), initiativeId: email.InitiativeId, metadata: new { email.EmailType, email.Attempts });
            }
            else
            {
                email.Status = "Pending"; email.NextAttemptUtc = DateTime.UtcNow.Add(RetryDelays[Math.Min(email.Attempts, RetryDelays.Length - 1)]); email.ProcessingStartedAtUtc = null;
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("EMAIL_RETRY", "EmailOutbox", "retry", entityId: email.Id.ToString(), initiativeId: email.InitiativeId, metadata: new { email.EmailType, email.Attempts });
            }
        }
    }

    // Without the text of the exception, because mail servers repeat the address in their answer.
    private static string DescribeFailure(Exception ex) => ex switch
    {
        SmtpCommandException command => $"{nameof(SmtpCommandException)} {(int)command.StatusCode}",
        SocketException socket => $"{nameof(SocketException)} {socket.SocketErrorCode}",
        _ => ex.GetType().Name
    };

    private static async Task UpdateNotificationAsync(AppDbContext db, EmailOutbox email, string recipientStatus, CancellationToken ct)
    {
        if (!email.NotificationId.HasValue || !email.NotificationRecipientId.HasValue) return;
        var recipient = await db.NotificationRecipients.FirstOrDefaultAsync(item => item.Id == email.NotificationRecipientId.Value, ct);
        if (recipient is null) return;
        recipient.Status = recipientStatus; recipient.SentAt = recipientStatus == "Sent" ? DateTime.UtcNow : null; recipient.ErrorMessage = recipientStatus == "Failed" ? "E-Mail konnte nicht versendet werden." : null; recipient.Email = MaskEmail(recipient.Email);
        var notification = await db.Notifications.Include(item => item.Recipients).FirstOrDefaultAsync(item => item.Id == email.NotificationId.Value, ct);
        if (notification is null) return;
        var statuses = notification.Recipients.Select(item => item.Status).ToList();
        notification.Status = statuses.All(item => item == "Sent") ? "Sent" : statuses.All(item => item == "Failed") ? "Failed" : statuses.Any(item => item == "Failed") ? "PartiallyFailed" : "Pending";
        if (statuses.All(item => item is "Sent" or "Failed")) notification.SentAt = DateTime.UtcNow;
    }

    private static string MaskEmail(string email) { var at = email.IndexOf('@'); return at <= 1 ? "***" : $"{email[0]}***{email[at..]}"; }
}
