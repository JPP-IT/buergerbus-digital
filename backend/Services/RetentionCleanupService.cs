using BuergerbusAPI.Data;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Services;

public sealed record RetentionCleanupResult(int AuditLogs, int Notifications, int DashboardNotices, int Sessions, int Links)
{
    public int Total => AuditLogs + Notifications + DashboardNotices + Sessions + Links;
}

/// <summary>
/// Deletes what is older than its retention period: change log, notification log with recipients,
/// dashboard notices, sign-in sessions and password links. The periods for the change log and the
/// notifications come from the settings; sessions and links go a fixed month after they ended.
/// Passengers have their own rules (temporary participants, regular passengers) and are not touched here.
/// </summary>
public sealed class RetentionCleanupService(AppDbContext db, SystemSettingsService settingsService, AuditService audit, ILogger<RetentionCleanupService> logger)
{
    /// <summary>Technical period for sessions and links after they ended. Until then a used link still says "already set".</summary>
    public const int DaysAfterExpiry = 30;
    private const int BatchSize = 1000;

    public async Task<RetentionCleanupResult> CleanupAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        var settings = await settingsService.GetAsync(cancellationToken);
        var auditLogCutoff = nowUtc.AddDays(-settings.AuditLogRetentionDays);
        var notificationCutoff = nowUtc.AddDays(-settings.NotificationRetentionDays);
        var expiryCutoff = nowUtc.AddDays(-DaysAfterExpiry);

        // Each batch deletes by primary key only, so a large backlog never locks the whole table.
        var auditLogs = await DeleteInBatchesAsync(
            () => db.AuditLogs.Where(item => item.TimestampUtc < auditLogCutoff)
                .OrderBy(item => item.Id).Select(item => item.Id).Take(BatchSize).ToListAsync(cancellationToken),
            ids => db.AuditLogs.Where(item => ids.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken));

        // The recipients go with their notification (foreign key with cascade).
        var notifications = await DeleteInBatchesAsync(
            () => db.Notifications.Where(item => item.CreatedAt < notificationCutoff)
                .OrderBy(item => item.Id).Select(item => item.Id).Take(BatchSize).ToListAsync(cancellationToken),
            ids => db.Notifications.Where(item => ids.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken));

        // A notice without an end stays while it is switched on.
        var dashboardNotices = await DeleteInBatchesAsync(
            () => db.AdminNotifications.Where(item =>
                    (item.ValidUntilUtc != null && item.ValidUntilUtc < notificationCutoff)
                    || (!item.IsActive && (item.UpdatedAtUtc ?? item.CreatedAtUtc) < notificationCutoff))
                .OrderBy(item => item.Id).Select(item => item.Id).Take(BatchSize).ToListAsync(cancellationToken),
            ids => db.AdminNotifications.Where(item => ids.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken));

        var sessions = await DeleteInBatchesAsync(
            () => db.RefreshSessions.Where(item => item.ExpiresAtUtc < expiryCutoff)
                .OrderBy(item => item.Id).Select(item => item.Id).Take(BatchSize).ToListAsync(cancellationToken),
            ids => db.RefreshSessions.Where(item => ids.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken));

        var links = await DeleteInBatchesAsync(
            () => db.PasswordResetTokens.Where(item => item.ExpiresAt < expiryCutoff)
                .OrderBy(item => item.Id).Select(item => item.Id).Take(BatchSize).ToListAsync(cancellationToken),
            ids => db.PasswordResetTokens.Where(item => ids.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken));

        var result = new RetentionCleanupResult(auditLogs, notifications, dashboardNotices, sessions, links);
        if (result.Total > 0)
        {
            await audit.WriteAsync("RETENTION_CLEANUP", "Retention", "success", metadata: new
            {
                auditLogs = result.AuditLogs,
                notifications = result.Notifications,
                dashboardNotices = result.DashboardNotices,
                sessions = result.Sessions,
                links = result.Links
            });
        }

        logger.LogInformation(
            "Löschfristen: {AuditLogs} Protokolleinträge, {Notifications} Benachrichtigungen, {DashboardNotices} Hinweise, {Sessions} Sitzungen, {Links} Links gelöscht.",
            result.AuditLogs, result.Notifications, result.DashboardNotices, result.Sessions, result.Links);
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
