using BuergerbusAPI.Data;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Services;

public sealed record RetentionCleanupResult(int AuditLogs, int Notifications, int DashboardNotices, int Sessions, int Links, int Emails, IReadOnlyList<string> Failed)
{
    public int Total => AuditLogs + Notifications + DashboardNotices + Sessions + Links + Emails;
}

/// <summary>
/// Deletes what is older than its retention period: change log, notification log with recipients,
/// dashboard notices, mail history, sign-in sessions and password links. The periods for the change log,
/// the notifications and the mail history come from the settings; sessions and links go a fixed month after
/// they ended. Passengers have their own rules (temporary participants, regular passengers) and are not
/// touched here.
/// </summary>
public sealed class RetentionCleanupService(AppDbContext db, SystemSettingsService settingsService, AuditService audit, ILogger<RetentionCleanupService> logger)
{
    /// <summary>Technical period for sessions and links after they ended. Until then a used link still says "already set".</summary>
    public const int DaysAfterExpiry = 30;

    /// <summary>
    /// Entries that prove a change of the settings or a deletion. They stay for the longest period.
    /// EMAIL_SETTINGS_CHANGED is what existing installations wrote before SETTINGS_CHANGED.
    /// </summary>
    public static readonly string[] ProofActions = ["SETTINGS_CHANGED", "EMAIL_SETTINGS_CHANGED", "RETENTION_CLEANUP"];

    private const int BatchSize = 1000;

    public async Task<RetentionCleanupResult> CleanupAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        var settings = await settingsService.ReadAsync(cancellationToken);
        var auditLogCutoff = nowUtc.AddDays(-settings.AuditLogRetentionDays);
        var proofCutoff = nowUtc.AddDays(-SystemSettingsService.MaxRetentionDays);
        var notificationCutoff = nowUtc.AddDays(-settings.NotificationRetentionDays);
        var emailCutoff = nowUtc.AddDays(-settings.EmailHistoryRetentionDays);
        var expiryCutoff = nowUtc.AddDays(-DaysAfterExpiry);
        var counts = new Dictionary<string, int>();
        var failed = new List<string>();

        // One kind of data that cannot be deleted today must not keep the others. The count grows with each
        // batch, so it is right even if a later batch fails.
        async Task StepAsync(string name, Func<Action<int>, Task> step)
        {
            counts[name] = 0;
            try
            {
                await step(deleted => counts[name] += deleted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed.Add(name);
                logger.LogError(ex, "Löschfristen: {Step} konnten nicht vollständig gelöscht werden.", name);
            }
        }

        RetentionCleanupResult Result() => new(
            counts.GetValueOrDefault("auditLogs"), counts.GetValueOrDefault("notifications"), counts.GetValueOrDefault("dashboardNotices"),
            counts.GetValueOrDefault("sessions"), counts.GetValueOrDefault("links"), counts.GetValueOrDefault("emails"), failed);

        try
        {
            // Each batch deletes by primary key only, so a large backlog never locks the whole table.
            await StepAsync("auditLogs", counted => DeleteInBatchesAsync(
                () => db.AuditLogs.Where(item => item.TimestampUtc < auditLogCutoff
                        && (!ProofActions.Contains(item.Action) || item.TimestampUtc < proofCutoff))
                    .OrderBy(item => item.Id).Select(item => item.Id).Take(BatchSize).ToListAsync(cancellationToken),
                ids => db.AuditLogs.Where(item => ids.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken), counted));

            // The recipients go with their notification (foreign key with cascade). A notification whose mails
            // are still to be sent stays, so the sending can record its result.
            await StepAsync("notifications", counted => DeleteInBatchesAsync(
                () => db.Notifications.Where(item => item.CreatedAt < notificationCutoff
                        && !db.EmailOutbox.Any(mail => mail.NotificationId == item.Id && (mail.Status == "Pending" || mail.Status == "Processing")))
                    .OrderBy(item => item.Id).Select(item => item.Id).Take(BatchSize).ToListAsync(cancellationToken),
                ids => db.Notifications.Where(item => ids.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken), counted));

            // A notice with an end counts from its end. Without an end it stays while it is switched on;
            // switched off, it counts from its last change or its start, whichever is later.
            await StepAsync("dashboardNotices", counted => DeleteInBatchesAsync(
                () => db.AdminNotifications.Where(item =>
                        (item.ValidUntilUtc != null && item.ValidUntilUtc < notificationCutoff)
                        || (item.ValidUntilUtc == null && !item.IsActive && item.ValidFromUtc < notificationCutoff
                            && (item.UpdatedAtUtc ?? item.CreatedAtUtc) < notificationCutoff))
                    .OrderBy(item => item.Id).Select(item => item.Id).Take(BatchSize).ToListAsync(cancellationToken),
                ids => db.AdminNotifications.Where(item => ids.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken), counted));

            // Mails still to be sent stay whatever their age.
            if (settings.EnableEmailHistoryCleanup)
            {
                await StepAsync("emails", counted => DeleteInBatchesAsync(
                    () => db.EmailOutbox.Where(item => (item.Status == "Sent" || item.Status == "Failed" || item.Status == "Cancelled")
                            && item.CreatedAtUtc < emailCutoff)
                        .OrderBy(item => item.Id).Select(item => item.Id).Take(BatchSize).ToListAsync(cancellationToken),
                    ids => db.EmailOutbox.Where(item => ids.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken), counted));
            }

            await StepAsync("sessions", counted => DeleteInBatchesAsync(
                () => db.RefreshSessions.Where(item => item.ExpiresAtUtc < expiryCutoff)
                    .OrderBy(item => item.Id).Select(item => item.Id).Take(BatchSize).ToListAsync(cancellationToken),
                ids => db.RefreshSessions.Where(item => ids.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken), counted));

            await StepAsync("links", counted => DeleteInBatchesAsync(
                () => db.PasswordResetTokens.Where(item => item.ExpiresAt < expiryCutoff)
                    .OrderBy(item => item.Id).Select(item => item.Id).Take(BatchSize).ToListAsync(cancellationToken),
                ids => db.PasswordResetTokens.Where(item => ids.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken), counted));
        }
        catch (OperationCanceledException)
        {
            // The application is stopping. What is gone already still needs its proof.
            await WriteProofAsync(Result(), "cancelled");
            throw;
        }

        var result = Result();
        await WriteProofAsync(result, failed.Count == 0 ? "success" : "failure");
        return result;
    }

    private async Task WriteProofAsync(RetentionCleanupResult result, string outcome)
    {
        if (result.Total > 0 || result.Failed.Count > 0)
        {
            await audit.WriteAsync("RETENTION_CLEANUP", "Retention", outcome, metadata: new
            {
                auditLogs = result.AuditLogs,
                notifications = result.Notifications,
                dashboardNotices = result.DashboardNotices,
                emails = result.Emails,
                sessions = result.Sessions,
                links = result.Links,
                failed = string.Join(", ", result.Failed)
            });
        }

        logger.LogInformation(
            "Löschfristen ({Outcome}): {AuditLogs} Protokolleinträge, {Notifications} Benachrichtigungen, {DashboardNotices} Hinweise, {Emails} Mails, {Sessions} Sitzungen, {Links} Links gelöscht.",
            outcome, result.AuditLogs, result.Notifications, result.DashboardNotices, result.Emails, result.Sessions, result.Links);
    }

    private static async Task DeleteInBatchesAsync<TKey>(Func<Task<List<TKey>>> nextBatch, Func<List<TKey>, Task<int>> delete, Action<int> counted)
    {
        while (true)
        {
            var ids = await nextBatch();
            if (ids.Count == 0)
                return;

            var deleted = await delete(ids);
            counted(deleted);
            // Nothing deleted means someone else was faster; the next run picks up the rest.
            if (deleted == 0 || ids.Count < BatchSize)
                return;
        }
    }
}
