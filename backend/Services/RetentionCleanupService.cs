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

    /// <summary>Entries that prove a change of the settings or a deletion. They stay for the longest period.</summary>
    public static readonly string[] ProofActions = ["SETTINGS_CHANGED", "RETENTION_CLEANUP"];

    private const int BatchSize = 1000;

    public async Task<RetentionCleanupResult> CleanupAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        var settings = await settingsService.GetAsync(cancellationToken);
        var auditLogCutoff = nowUtc.AddDays(-settings.AuditLogRetentionDays);
        var proofCutoff = nowUtc.AddDays(-SystemSettingsService.MaxRetentionDays);
        var notificationCutoff = nowUtc.AddDays(-settings.NotificationRetentionDays);
        var emailCutoff = nowUtc.AddDays(-settings.EmailHistoryRetentionDays);
        var expiryCutoff = nowUtc.AddDays(-DaysAfterExpiry);
        var failed = new List<string>();

        // One kind of data that cannot be deleted today must not keep the others.
        async Task<int> StepAsync(string name, Func<Task<int>> step)
        {
            try
            {
                return await step();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed.Add(name);
                logger.LogError(ex, "Löschfristen: {Step} konnten nicht gelöscht werden.", name);
                return 0;
            }
        }

        // Each batch deletes by primary key only, so a large backlog never locks the whole table.
        var auditLogs = await StepAsync("auditLogs", () => DeleteInBatchesAsync(
            () => db.AuditLogs.Where(item => item.TimestampUtc < auditLogCutoff
                    && (!ProofActions.Contains(item.Action) || item.TimestampUtc < proofCutoff))
                .OrderBy(item => item.Id).Select(item => item.Id).Take(BatchSize).ToListAsync(cancellationToken),
            ids => db.AuditLogs.Where(item => ids.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken)));

        // The recipients go with their notification (foreign key with cascade). A notification whose mails
        // are still to be sent stays, so the sending can record its result.
        var notifications = await StepAsync("notifications", () => DeleteInBatchesAsync(
            () => db.Notifications.Where(item => item.CreatedAt < notificationCutoff
                    && !db.EmailOutbox.Any(mail => mail.NotificationId == item.Id && (mail.Status == "Pending" || mail.Status == "Processing")))
                .OrderBy(item => item.Id).Select(item => item.Id).Take(BatchSize).ToListAsync(cancellationToken),
            ids => db.Notifications.Where(item => ids.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken)));

        // A notice with an end counts from its end. Without an end it stays while it is switched on;
        // switched off, it counts from its last change or its start, whichever is later.
        var dashboardNotices = await StepAsync("dashboardNotices", () => DeleteInBatchesAsync(
            () => db.AdminNotifications.Where(item =>
                    (item.ValidUntilUtc != null && item.ValidUntilUtc < notificationCutoff)
                    || (item.ValidUntilUtc == null && !item.IsActive && item.ValidFromUtc < notificationCutoff
                        && (item.UpdatedAtUtc ?? item.CreatedAtUtc) < notificationCutoff))
                .OrderBy(item => item.Id).Select(item => item.Id).Take(BatchSize).ToListAsync(cancellationToken),
            ids => db.AdminNotifications.Where(item => ids.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken)));

        // Mails still to be sent stay whatever their age.
        var emails = !settings.EnableEmailHistoryCleanup ? 0 : await StepAsync("emails", () => DeleteInBatchesAsync(
            () => db.EmailOutbox.Where(item => (item.Status == "Sent" || item.Status == "Failed" || item.Status == "Cancelled")
                    && item.CreatedAtUtc < emailCutoff)
                .OrderBy(item => item.Id).Select(item => item.Id).Take(BatchSize).ToListAsync(cancellationToken),
            ids => db.EmailOutbox.Where(item => ids.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken)));

        var sessions = await StepAsync("sessions", () => DeleteInBatchesAsync(
            () => db.RefreshSessions.Where(item => item.ExpiresAtUtc < expiryCutoff)
                .OrderBy(item => item.Id).Select(item => item.Id).Take(BatchSize).ToListAsync(cancellationToken),
            ids => db.RefreshSessions.Where(item => ids.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken)));

        var links = await StepAsync("links", () => DeleteInBatchesAsync(
            () => db.PasswordResetTokens.Where(item => item.ExpiresAt < expiryCutoff)
                .OrderBy(item => item.Id).Select(item => item.Id).Take(BatchSize).ToListAsync(cancellationToken),
            ids => db.PasswordResetTokens.Where(item => ids.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken)));

        var result = new RetentionCleanupResult(auditLogs, notifications, dashboardNotices, sessions, links, emails, failed);
        if (result.Total > 0 || failed.Count > 0)
        {
            await audit.WriteAsync("RETENTION_CLEANUP", "Retention", failed.Count == 0 ? "success" : "failure", metadata: new
            {
                auditLogs = result.AuditLogs,
                notifications = result.Notifications,
                dashboardNotices = result.DashboardNotices,
                emails = result.Emails,
                sessions = result.Sessions,
                links = result.Links,
                failed = string.Join(", ", failed)
            });
        }

        logger.LogInformation(
            "Löschfristen: {AuditLogs} Protokolleinträge, {Notifications} Benachrichtigungen, {DashboardNotices} Hinweise, {Emails} Mails, {Sessions} Sitzungen, {Links} Links gelöscht.",
            result.AuditLogs, result.Notifications, result.DashboardNotices, result.Emails, result.Sessions, result.Links);
        return result;
    }

    private static async Task<int> DeleteInBatchesAsync<TKey>(Func<Task<List<TKey>>> nextBatch, Func<List<TKey>, Task<int>> delete)
    {
        var total = 0;
        while (true)
        {
            var ids = await nextBatch();
            if (ids.Count == 0)
                return total;

            var deleted = await delete(ids);
            total += deleted;
            // Nothing deleted means someone else was faster; the next run picks up the rest.
            if (deleted == 0 || ids.Count < BatchSize)
                return total;
        }
    }
}
