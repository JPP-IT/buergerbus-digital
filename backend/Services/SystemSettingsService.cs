using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace BuergerbusAPI.Services;

public sealed class SystemSettingsService(AppDbContext db, IMemoryCache cache)
{
    private const string CacheKey = "system-settings";
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(5);

    /// <summary>The change log keeps at least a month, so failed sign-ins stay traceable.</summary>
    public const int MinAuditLogRetentionDays = 30;
    public const int MaxRetentionDays = 3650;

    public async Task<SystemSettings> GetAsync(CancellationToken cancellationToken = default) =>
        Normalize(await cache.GetOrCreateAsync(CacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDuration;
            return await ReadAsync(cancellationToken);
        }) ?? new SystemSettings { UpdatedAtUtc = DateTime.UtcNow });

    /// <summary>Past the cache: the administration and the daily cleanup must not act on a period that is no longer set.</summary>
    public async Task<SystemSettings> ReadAsync(CancellationToken cancellationToken = default) =>
        Normalize(await db.SystemSettings.AsNoTracking().SingleOrDefaultAsync(cancellationToken)
            ?? new SystemSettings { UpdatedAtUtc = DateTime.UtcNow });

    /// <summary>Returns the values it replaced as well, read from the database and not from the cache.</summary>
    public async Task<(SystemSettingsDto Before, SystemSettings After)> UpdateAsync(SystemSettingsDto request, int userId, CancellationToken cancellationToken)
    {
        if (request.TemporaryParticipantRetentionDays is < 1 or > 365 || request.InactivePassengerRetentionDays is < 1 or > MaxRetentionDays || request.DefaultRideDurationMinutes is < 15 or > 1440 || request.MaxEmailAttempts is < 1 or > 5 || request.EmailHistoryRetentionDays is < 1 or > 3650 || request.MaxEmailsPerMinute is < 1 or > 500
            || request.AuditLogRetentionDays < MinAuditLogRetentionDays || request.AuditLogRetentionDays > MaxRetentionDays
            || request.NotificationRetentionDays is < 1 or > MaxRetentionDays)
            throw new ArgumentOutOfRangeException(nameof(request), "Die Einstellungen liegen außerhalb der erlaubten Grenzen.");
        var settings = await db.SystemSettings.SingleOrDefaultAsync(cancellationToken);
        if (settings is null) { settings = new SystemSettings(); db.SystemSettings.Add(settings); }
        var before = ToDto(settings);
        settings.TemporaryParticipantRetentionDays = request.TemporaryParticipantRetentionDays;
        settings.InactivePassengerRetentionDays = request.InactivePassengerRetentionDays;
        settings.EnableDriverAssignmentEmails = request.EnableDriverAssignmentEmails;
        settings.EnableSelfRegistrationEmails = request.EnableSelfRegistrationEmails;
        settings.DefaultRideDurationMinutes = request.DefaultRideDurationMinutes;
        settings.ShowDashboardNotifications = request.ShowDashboardNotifications;
        settings.MaxEmailAttempts = request.MaxEmailAttempts;
        settings.EmailHistoryRetentionDays = request.EmailHistoryRetentionDays;
        settings.MaxEmailsPerMinute = request.MaxEmailsPerMinute;
        settings.EnableEmailHistoryCleanup = request.EnableEmailHistoryCleanup;
        settings.AuditLogRetentionDays = request.AuditLogRetentionDays;
        settings.NotificationRetentionDays = request.NotificationRetentionDays;
        settings.UpdatedAtUtc = DateTime.UtcNow;
        settings.UpdatedByUserId = userId;
        await db.SaveChangesAsync(cancellationToken);
        cache.Remove(CacheKey);
        return (before, settings);
    }

    /// <summary>Needed after the transaction around a change: until then another request may have read the old values again.</summary>
    public void Forget() => cache.Remove(CacheKey);

    public static SystemSettingsDto ToDto(SystemSettings item)
    {
        var normalized = Normalize(item);
        return new(normalized.TemporaryParticipantRetentionDays, normalized.InactivePassengerRetentionDays, normalized.EnableDriverAssignmentEmails, normalized.EnableSelfRegistrationEmails, normalized.DefaultRideDurationMinutes, normalized.ShowDashboardNotifications, normalized.MaxEmailAttempts, normalized.EmailHistoryRetentionDays, normalized.MaxEmailsPerMinute, normalized.EnableEmailHistoryCleanup, normalized.AuditLogRetentionDays, normalized.NotificationRetentionDays, normalized.UpdatedAtUtc);
    }

    private static SystemSettings Normalize(SystemSettings settings)
    {
        // Existing rows predate the Outbox columns. Their SQL migration defaults are 0/false;
        // use the same safe values as a newly created SystemSettings instance.
        var legacyOutboxDefaults = settings.MaxEmailAttempts < 1 && settings.EmailHistoryRetentionDays < 1 && settings.MaxEmailsPerMinute < 1;
        if (settings.MaxEmailAttempts < 1) settings.MaxEmailAttempts = 5;
        if (settings.EmailHistoryRetentionDays < 1) settings.EmailHistoryRetentionDays = 180;
        if (settings.MaxEmailsPerMinute < 1) settings.MaxEmailsPerMinute = 100;
        if (legacyOutboxDefaults) settings.EnableEmailHistoryCleanup = true;
        // A missing period must never mean "delete everything".
        if (settings.InactivePassengerRetentionDays < 1) settings.InactivePassengerRetentionDays = 60;
        if (settings.AuditLogRetentionDays < 1) settings.AuditLogRetentionDays = SystemSettings.DefaultRetentionDays;
        if (settings.NotificationRetentionDays < 1) settings.NotificationRetentionDays = SystemSettings.DefaultRetentionDays;
        return settings;
    }
}
