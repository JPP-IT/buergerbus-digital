using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BuergerbusAPI.Tests;

// Retention periods the administration sets itself, and the daily run that deletes what is older.
// Passengers have their own periods and are not part of this run.
[Trait("Bereich", "Datenschutz")]
[Trait("Anforderung", "F14")]
public sealed class RetentionCleanupTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private static readonly DateTime Now = DateTime.UtcNow;

    [MariaDbFact]
    public async Task PeriodsStartAtTheProposedValues()
    {
        var settings = await GetSettingsAsync();

        Assert.Equal(180, settings.AuditLogRetentionDays);
        Assert.Equal(180, settings.NotificationRetentionDays);
        Assert.Equal(180, settings.EmailHistoryRetentionDays);
        Assert.Equal(7, settings.TemporaryParticipantRetentionDays);
    }

    [MariaDbTheory]
    [InlineData(29, 180)]
    [InlineData(3651, 180)]
    [InlineData(180, 0)]
    [InlineData(180, 3651)]
    public async Task PeriodsOutsideTheLimitsAreRefused(int auditLogDays, int notificationDays)
    {
        var settings = await GetSettingsAsync();
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        using var response = await admin.PutAsJsonAsync("/api/v1/admin/settings",
            settings with { AuditLogRetentionDays = auditLogDays, NotificationRetentionDays = notificationDays });

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.Equal(settings.AuditLogRetentionDays, (await GetSettingsAsync()).AuditLogRetentionDays);
    }

    [MariaDbFact]
    public async Task AChangedPeriodIsLoggedWithItsOldAndNewValue()
    {
        var before = await GetSettingsAsync();

        await WithSettingsAsync(before with { AuditLogRetentionDays = 365 }, async () =>
        {
            var log = await api.WithDbAsync(db => db.AuditLogs.AsNoTracking()
                .Where(item => item.Action == "SETTINGS_CHANGED").OrderByDescending(item => item.Id).FirstAsync());
            using var metadata = JsonDocument.Parse(log.MetadataJson!);
            var change = Assert.Single(metadata.RootElement.GetProperty("changes").EnumerateArray());
            Assert.Equal("AuditLogRetentionDays", change.GetProperty("field").GetString());
            Assert.Equal(before.AuditLogRetentionDays.ToString(), change.GetProperty("before").GetRawText());
            Assert.Equal("365", change.GetProperty("after").GetRawText());
        });
    }

    [MariaDbFact]
    public async Task ChangeLogEntriesOlderThanThePeriodAreDeleted()
    {
        var old = await AddAuditLogAsync(Now.AddDays(-181), initiativeId: api.Data.InitiativeA);
        var otherInitiative = await AddAuditLogAsync(Now.AddDays(-181), initiativeId: api.Data.InitiativeB);
        var recent = await AddAuditLogAsync(Now.AddDays(-179));

        await CleanupAsync();

        Assert.False(await AuditLogExistsAsync(old));
        Assert.False(await AuditLogExistsAsync(otherInitiative));
        Assert.True(await AuditLogExistsAsync(recent));
    }

    [MariaDbFact]
    public async Task TheChangeLogFollowsThePeriodSetByTheAdministration()
    {
        var settings = await GetSettingsAsync();
        await WithSettingsAsync(settings with { AuditLogRetentionDays = 30 }, async () =>
        {
            var old = await AddAuditLogAsync(Now.AddDays(-31));
            var recent = await AddAuditLogAsync(Now.AddDays(-29));

            await CleanupAsync();

            Assert.False(await AuditLogExistsAsync(old));
            Assert.True(await AuditLogExistsAsync(recent));
        });
    }

    [MariaDbFact]
    public async Task ALargeBacklogIsDeletedInOneRun()
    {
        var marker = Guid.NewGuid().ToString("N");
        await api.WithDbAsync(async db =>
        {
            db.AuditLogs.AddRange(Enumerable.Range(0, 2_500).Select(_ => NewAuditLog(Now.AddDays(-400), marker)));
            return await db.SaveChangesAsync();
        });

        await CleanupAsync();

        Assert.Equal(0, await api.WithDbAsync(db => db.AuditLogs.CountAsync(item => item.EntityId == marker)));
    }

    [MariaDbFact]
    public async Task OldNotificationsAreDeletedWithTheirRecipients()
    {
        var (user, _) = await api.CreateExtraAccountAsync();
        var old = await AddNotificationAsync(Now.AddDays(-181), user);
        var recent = await AddNotificationAsync(Now.AddDays(-179), user);

        await CleanupAsync();

        await api.WithDbAsync(async db =>
        {
            Assert.False(await db.Notifications.AnyAsync(item => item.Id == old));
            Assert.False(await db.NotificationRecipients.AnyAsync(item => item.NotificationId == old));
            Assert.True(await db.Notifications.AnyAsync(item => item.Id == recent));
            Assert.True(await db.NotificationRecipients.AnyAsync(item => item.NotificationId == recent));
            return true;
        });
    }

    [MariaDbFact]
    public async Task DashboardNoticesAreDeletedWhenThePeriodAfterTheirEndHasPassed()
    {
        var endedLongAgo = await AddNoticeAsync(active: true, created: Now.AddDays(-400), validUntil: Now.AddDays(-181));
        var endedRecently = await AddNoticeAsync(active: true, created: Now.AddDays(-400), validUntil: Now.AddDays(-179));
        var withoutEnd = await AddNoticeAsync(active: true, created: Now.AddDays(-400));
        var switchedOffLongAgo = await AddNoticeAsync(active: false, created: Now.AddDays(-400), updated: Now.AddDays(-181));
        var neverChangedAndOff = await AddNoticeAsync(active: false, created: Now.AddDays(-181));
        var switchedOffRecently = await AddNoticeAsync(active: false, created: Now.AddDays(-400), updated: Now.AddDays(-10));

        await CleanupAsync();

        Assert.False(await NoticeExistsAsync(endedLongAgo));
        Assert.True(await NoticeExistsAsync(endedRecently));
        Assert.True(await NoticeExistsAsync(withoutEnd));
        Assert.False(await NoticeExistsAsync(switchedOffLongAgo));
        Assert.False(await NoticeExistsAsync(neverChangedAndOff));
        Assert.True(await NoticeExistsAsync(switchedOffRecently));
    }

    [MariaDbFact]
    public async Task SessionsAreDeletedAMonthAfterTheyEnded()
    {
        var (user, _) = await api.CreateExtraAccountAsync();
        var endedLongAgo = await AddSessionAsync(user, expires: Now.AddDays(-31));
        var revokedRecently = await AddSessionAsync(user, expires: Now.AddDays(-29), revoked: Now.AddDays(-40));
        var running = await AddSessionAsync(user, expires: Now.AddDays(10));

        await CleanupAsync();

        await api.WithDbAsync(async db =>
        {
            Assert.False(await db.RefreshSessions.AnyAsync(item => item.Id == endedLongAgo));
            Assert.True(await db.RefreshSessions.AnyAsync(item => item.Id == revokedRecently));
            Assert.True(await db.RefreshSessions.AnyAsync(item => item.Id == running));
            return true;
        });
    }

    [MariaDbFact]
    public async Task LinksAreDeletedAMonthAfterTheyExpired()
    {
        var (user, _) = await api.CreateExtraAccountAsync();
        var usedLongAgo = await AddLinkAsync(user, expires: Now.AddDays(-31), used: Now.AddDays(-35));
        var unusedLongAgo = await AddLinkAsync(user, expires: Now.AddDays(-31));
        // Within the month a used link still answers "already set" instead of "invalid".
        var usedRecently = await AddLinkAsync(user, expires: Now.AddDays(-29), used: Now.AddDays(-30));

        await CleanupAsync();

        await api.WithDbAsync(async db =>
        {
            Assert.False(await db.PasswordResetTokens.AnyAsync(item => item.Id == usedLongAgo));
            Assert.False(await db.PasswordResetTokens.AnyAsync(item => item.Id == unusedLongAgo));
            Assert.True(await db.PasswordResetTokens.AnyAsync(item => item.Id == usedRecently));
            return true;
        });
    }

    [MariaDbFact]
    public async Task EachRunThatDeletesSomethingIsLogged()
    {
        await AddAuditLogAsync(Now.AddDays(-400));

        var result = await CleanupAsync();

        Assert.True(result.AuditLogs > 0);
        var log = await api.WithDbAsync(db => db.AuditLogs.AsNoTracking()
            .Where(item => item.Action == "RETENTION_CLEANUP").OrderByDescending(item => item.Id).FirstAsync());
        using var metadata = JsonDocument.Parse(log.MetadataJson!);
        Assert.Equal(result.AuditLogs, metadata.RootElement.GetProperty("auditLogs").GetInt32());
        Assert.Null(log.UserId);
    }

    [MariaDbFact]
    public async Task TheDailyRunStartsWithTheApplication()
    {
        var old = await AddAuditLogAsync(Now.AddDays(-400));

        using var worker = new RetentionCleanupBackgroundService(
            api.Host.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<RetentionCleanupBackgroundService>.Instance);
        await worker.StartAsync(CancellationToken.None);
        try
        {
            var watch = Stopwatch.StartNew();
            while (await AuditLogExistsAsync(old))
            {
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), "Der Lauf beim Start hat nicht gelöscht.");
                await Task.Delay(100);
            }
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    private async Task<SystemSettingsDto> GetSettingsAsync()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var settings = await admin.GetFromJsonAsync<SystemSettingsDto>("/api/v1/admin/settings");
        Assert.NotNull(settings);
        return settings;
    }

    // Tests of one class share the database: put the settings back afterwards.
    private async Task WithSettingsAsync(SystemSettingsDto changed, Func<Task> body)
    {
        var before = await GetSettingsAsync();
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        using (var response = await admin.PutAsJsonAsync("/api/v1/admin/settings", changed))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        try
        {
            await body();
        }
        finally
        {
            using var restored = await admin.PutAsJsonAsync("/api/v1/admin/settings", before);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, restored);
        }
    }

    private Task<RetentionCleanupResult> CleanupAsync()
        => api.WithScopeAsync(services => services.GetRequiredService<RetentionCleanupService>().CleanupAsync(Now));

    private static AuditLog NewAuditLog(DateTime timestamp, string marker, int? initiativeId = null) => new()
    {
        Action = "TEST_EVENT",
        EntityType = "Test",
        EntityId = marker,
        InitiativeId = initiativeId,
        TimestampUtc = timestamp,
        Result = "success"
    };

    private async Task<string> AddAuditLogAsync(DateTime timestamp, int? initiativeId = null)
    {
        var marker = Guid.NewGuid().ToString("N");
        await api.WithDbAsync(async db =>
        {
            db.AuditLogs.Add(NewAuditLog(timestamp, marker, initiativeId));
            return await db.SaveChangesAsync();
        });
        return marker;
    }

    private Task<bool> AuditLogExistsAsync(string marker)
        => api.WithDbAsync(db => db.AuditLogs.AnyAsync(item => item.EntityId == marker));

    private async Task<Guid> AddNotificationAsync(DateTime created, int userId)
    {
        var notification = new Notification
        {
            Id = Guid.NewGuid(), Type = "GeneralInfo", Subject = "Test", Message = "Test", CreatedByUserId = userId,
            CreatedAt = created, SentAt = created, Status = "Sent", RecipientGroup = "SingleUser"
        };
        notification.Recipients.Add(new NotificationRecipient
        {
            Id = Guid.NewGuid(), NotificationId = notification.Id, UserId = userId, Email = "empfaenger@example.invalid",
            DisplayName = "Test Empfänger", Status = "Sent", SentAt = created, CreatedAt = created
        });
        await api.WithDbAsync(async db =>
        {
            db.Notifications.Add(notification);
            return await db.SaveChangesAsync();
        });
        return notification.Id;
    }

    private async Task<Guid> AddNoticeAsync(bool active, DateTime created, DateTime? validUntil = null, DateTime? updated = null)
    {
        var notice = new AdminNotification
        {
            Id = Guid.NewGuid(), Title = "Test", Message = "Test", Audience = AdminNotificationAudience.All,
            Priority = AdminNotificationPriority.Info, ValidFromUtc = created, ValidUntilUtc = validUntil,
            IsActive = active, CreatedAtUtc = created, UpdatedAtUtc = updated, CreatedByUserId = 1
        };
        await api.WithDbAsync(async db =>
        {
            db.AdminNotifications.Add(notice);
            return await db.SaveChangesAsync();
        });
        return notice.Id;
    }

    private Task<bool> NoticeExistsAsync(Guid id)
        => api.WithDbAsync(db => db.AdminNotifications.AnyAsync(item => item.Id == id));

    private async Task<Guid> AddSessionAsync(int userId, DateTime expires, DateTime? revoked = null)
    {
        var session = new RefreshSession
        {
            Id = Guid.NewGuid(), UserId = userId, TokenHash = Guid.NewGuid().ToString("N"),
            CreatedAtUtc = expires.AddDays(-14), ExpiresAtUtc = expires, RevokedAtUtc = revoked
        };
        await api.WithDbAsync(async db =>
        {
            db.RefreshSessions.Add(session);
            return await db.SaveChangesAsync();
        });
        return session.Id;
    }

    private async Task<int> AddLinkAsync(int userId, DateTime expires, DateTime? used = null)
    {
        var link = new PasswordResetToken
        {
            UserId = userId, TokenHash = Guid.NewGuid().ToString("N"), Purpose = PasswordResetTokenPurpose.PasswordReset,
            ExpiresAt = expires, UsedAt = used, CreatedAt = expires.AddMinutes(-60)
        };
        await api.WithDbAsync(async db =>
        {
            db.PasswordResetTokens.Add(link);
            return await db.SaveChangesAsync();
        });
        return link.Id;
    }
}

// The new periods reach databases that already have settings with the proposed value, never with 0.
[Trait("Bereich", "Datenschutz")]
[Trait("Anforderung", "F14")]
public sealed class RetentionSettingsMigrationTests
{
    private const string PreviousMigration = "20261214100722_AddRideParticipantCapacity";

    [MariaDbFact]
    public async Task ExistingSettingsGetTheProposedPeriods()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(TestDatabase.CreateIsolatedConnectionString(), ServerVersion.Parse("11.0.0-mariadb"))
            .Options;
        await using var database = new AppDbContext(options);

        try
        {
            await database.GetService<IMigrator>().MigrateAsync(PreviousMigration);
            var day = new DateTime(2026, 6, 1);
            await database.Database.ExecuteSqlAsync(
                $"INSERT INTO SystemSettings (Id, TemporaryParticipantRetentionDays, EnableDriverAssignmentEmails, EnableSelfRegistrationEmails, DefaultRideDurationMinutes, ShowDashboardNotifications, MaxEmailAttempts, EmailHistoryRetentionDays, MaxEmailsPerMinute, EnableEmailHistoryCleanup, UpdatedAtUtc) VALUES (1, 7, 1, 1, 60, 1, 5, 180, 100, 1, {day})");

            await database.Database.MigrateAsync();

            var settings = await database.SystemSettings.AsNoTracking().SingleAsync();
            Assert.Equal(180, settings.AuditLogRetentionDays);
            Assert.Equal(180, settings.NotificationRetentionDays);
        }
        finally
        {
            await database.Database.EnsureDeletedAsync();
        }
    }
}
