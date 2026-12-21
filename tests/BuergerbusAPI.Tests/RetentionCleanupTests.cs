using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Caching.Memory;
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
        Assert.Equal(60, settings.InactivePassengerRetentionDays);
    }

    [MariaDbTheory]
    [InlineData(29, 180, 60)]
    [InlineData(3651, 180, 60)]
    [InlineData(180, 0, 60)]
    [InlineData(180, 3651, 60)]
    [InlineData(180, 180, 0)]
    [InlineData(180, 180, 3651)]
    public async Task PeriodsOutsideTheLimitsAreRefused(int auditLogDays, int notificationDays, int inactivePassengerDays)
    {
        var settings = await GetSettingsAsync();
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        using var response = await admin.PutAsJsonAsync("/api/v1/admin/settings",
            settings with { AuditLogRetentionDays = auditLogDays, NotificationRetentionDays = notificationDays, InactivePassengerRetentionDays = inactivePassengerDays });

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.Equal(settings.AuditLogRetentionDays, (await GetSettingsAsync()).AuditLogRetentionDays);
    }

    [MariaDbFact]
    public async Task AChangedPeriodIsLoggedWithItsOldAndNewValue()
    {
        var before = await GetSettingsAsync();

        await WithSettingsAsync(before with { AuditLogRetentionDays = 365 }, async () =>
        {
            // Read where the administration reads it: the details of the log entry.
            var id = await api.WithDbAsync(db => db.AuditLogs.AsNoTracking()
                .Where(item => item.Action == "SETTINGS_CHANGED").OrderByDescending(item => item.Id).Select(item => item.Id).FirstAsync());
            var admin = await api.ClientAsync(TestAccounts.AdminA);
            var detail = await admin.GetFromJsonAsync<AuditLogDetailDto>($"/api/v1/admin/audit-logs/{id}");

            Assert.NotNull(detail);
            var change = Assert.Single(detail.Metadata);
            Assert.Equal("auditLogRetentionDays", change.Key);
            Assert.Equal($"{before.AuditLogRetentionDays} → 365", change.Value);
        });
    }

    [MariaDbFact]
    public async Task SavingWithoutAChangeLeavesNoEntry()
    {
        var settings = await GetSettingsAsync();
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var entriesBefore = await SettingsEntriesAsync();

        using var response = await admin.PutAsJsonAsync("/api/v1/admin/settings", settings);

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.Equal(entriesBefore, await SettingsEntriesAsync());
    }

    // A shorter period without its proof would delete without a trace of who allowed it.
    [MariaDbFact]
    public async Task APeriodChangesOnlyTogetherWithItsProof()
    {
        var before = await GetSettingsAsync();
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        await api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER TestRefusesSettingsProof BEFORE INSERT ON AuditLogs FOR EACH ROW "
            + "IF NEW.Action = 'SETTINGS_CHANGED' THEN SIGNAL SQLSTATE '45000'; END IF"));
        try
        {
            using var response = await admin.PutAsJsonAsync("/api/v1/admin/settings",
                before with { AuditLogRetentionDays = before.AuditLogRetentionDays + 1 });
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        }
        finally
        {
            await api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER IF EXISTS TestRefusesSettingsProof"));
        }

        try
        {
            Assert.Equal(before.AuditLogRetentionDays, (await GetSettingsAsync()).AuditLogRetentionDays);
        }
        finally
        {
            using var restored = await admin.PutAsJsonAsync("/api/v1/admin/settings", before);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, restored);
        }
    }

    // Somebody else may have saved in the meantime, or the cache may still hold the old values. The administration
    // has to see and confirm the real period, and the proof has to name it.
    [MariaDbFact]
    public async Task AnOutdatedCacheHidesNeitherThePeriodNorItsChange()
    {
        var before = await GetSettingsAsync();
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        await WithSettingsAsync(before with { NotificationRetentionDays = before.NotificationRetentionDays + 1 }, async () =>
        {
            await api.WithScopeAsync(services => services.GetRequiredService<SystemSettingsService>().GetAsync());
            await api.WithDbAsync(db => db.SystemSettings.ExecuteUpdateAsync(setters => setters.SetProperty(item => item.AuditLogRetentionDays, 365)));

            var shown = await GetSettingsAsync();
            using var response = await admin.PutAsJsonAsync("/api/v1/admin/settings", shown with { AuditLogRetentionDays = before.AuditLogRetentionDays });

            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
            var proof = await api.WithDbAsync(db => db.AuditLogs.AsNoTracking()
                .Where(item => item.Action == "SETTINGS_CHANGED").OrderByDescending(item => item.Id).FirstAsync());
            using var metadata = JsonDocument.Parse(proof.MetadataJson!);
            Assert.Equal($"365 → {before.AuditLogRetentionDays}", metadata.RootElement.TryGetProperty("auditLogRetentionDays", out var change) ? change.GetString() : null);
            Assert.Equal(365, shown.AuditLogRetentionDays);
        });
    }

    [MariaDbFact]
    public async Task TheDailyRunNeverDeletesByAPeriodThatIsNoLongerSet()
    {
        var before = await GetSettingsAsync();
        await WithSettingsAsync(before with { AuditLogRetentionDays = 30 }, async () =>
        {
            await api.WithScopeAsync(services => services.GetRequiredService<SystemSettingsService>().GetAsync());
            await api.WithDbAsync(db => db.SystemSettings.ExecuteUpdateAsync(setters => setters.SetProperty(item => item.AuditLogRetentionDays, 365)));
            var entry = await AddAuditLogAsync(Now.AddDays(-100));

            await CleanupAsync();

            Assert.True(await AuditLogExistsAsync(entry));
        });
    }

    // F02.5: the period set by the administration counts, read past the cache like the deletion periods.
    [MariaDbFact]
    [Trait("Anforderung", "F02")]
    public async Task RegularPassengersWithoutARideForTheSetPeriodBecomeInactive()
    {
        var before = await GetSettingsAsync();
        await WithSettingsAsync(before with { InactivePassengerRetentionDays = 60 }, async () =>
        {
            await api.WithScopeAsync(services => services.GetRequiredService<SystemSettingsService>().GetAsync());
            await api.WithDbAsync(db => db.SystemSettings.ExecuteUpdateAsync(setters => setters.SetProperty(item => item.InactivePassengerRetentionDays, 10)));
            var longAgo = await AddRegularPassengerAsync(Now.AddDays(-11));
            var recently = await AddRegularPassengerAsync(Now.AddDays(-9));

            await new FahrgastCleanupService(api.Host.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<FahrgastCleanupService>.Instance)
                .DeactivateOldFahrgaeste();

            var active = await api.WithDbAsync(db => db.Fahrgaeste.AsNoTracking()
                .Where(item => item.Id == longAgo || item.Id == recently)
                .ToDictionaryAsync(item => item.Id, item => item.Aktiv));
            Assert.False(active[longAgo]);
            Assert.True(active[recently]);
        });
    }

    private Task<int> AddRegularPassengerAsync(DateTime lastRide) => api.WithDbAsync(async db =>
    {
        var passenger = new Fahrgast
        {
            InitiativeId = api.Data.InitiativeA, Vorname = "Testgast", Nachname = $"Inaktiv {Guid.NewGuid():N}", Adresse = "Teststraße 1, 00000 Testort",
            Aktiv = true, AngelegtAm = lastRide, LetzteNutzung = lastRide
        };
        db.Fahrgaeste.Add(passenger);
        await db.SaveChangesAsync();
        return passenger.Id;
    });

    [MariaDbFact]
    public async Task ProofsOfChangedSettingsAndOfDeletionsOutlastThePeriod()
    {
        var settingsChanged = await AddAuditLogAsync(Now.AddDays(-181), action: "SETTINGS_CHANGED");
        // The name of the same entry before the periods could be set.
        var settingsChangedEarlier = await AddAuditLogAsync(Now.AddDays(-181), action: "EMAIL_SETTINGS_CHANGED");
        var deletionRun = await AddAuditLogAsync(Now.AddDays(-181), action: "RETENTION_CLEANUP");
        var beyondTheLongestPeriod = await AddAuditLogAsync(Now.AddDays(-SystemSettingsService.MaxRetentionDays - 1), action: "RETENTION_CLEANUP");

        await CleanupAsync();

        Assert.True(await AuditLogExistsAsync(settingsChanged));
        Assert.True(await AuditLogExistsAsync(settingsChangedEarlier));
        Assert.True(await AuditLogExistsAsync(deletionRun));
        Assert.False(await AuditLogExistsAsync(beyondTheLongestPeriod));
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
    public async Task ThePeriodCountsToTheHour()
    {
        // Midday, so a period cut or rounded to whole days falls on the wrong side of one entry.
        var now = Now.Date.AddHours(12);
        var justOutside = await AddAuditLogAsync(now.AddDays(-180).AddHours(-1));
        var justInside = await AddAuditLogAsync(now.AddDays(-180).AddHours(1));

        await CleanupAsync(now);

        Assert.False(await AuditLogExistsAsync(justOutside));
        Assert.True(await AuditLogExistsAsync(justInside));
        // Relative to the other tests it may be due already.
        await api.WithDbAsync(db => db.AuditLogs.Where(item => item.EntityId == justInside).ExecuteDeleteAsync());
    }

    [MariaDbFact]
    public async Task AMissingPeriodNeverDeletesEverything()
    {
        var (user, _) = await api.CreateExtraAccountAsync();
        var settings = await GetSettingsAsync();
        // The restore at the end also puts the periods in the database back.
        await WithSettingsAsync(settings, async () =>
        {
            var recentLog = await AddAuditLogAsync(Now.AddDays(-10));
            var recentNotification = await AddNotificationAsync(Now.AddDays(-10), user);
            await api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
                "UPDATE SystemSettings SET AuditLogRetentionDays = 0, NotificationRetentionDays = 0"));

            await CleanupAsync();

            Assert.True(await AuditLogExistsAsync(recentLog));
            Assert.True(await NotificationExistsAsync(recentNotification));
            Assert.Equal(SystemSettings.DefaultRetentionDays, (await GetSettingsAsync()).AuditLogRetentionDays);
        });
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
        var settings = await GetSettingsAsync();
        // A period of its own shows a mix-up with another period; sent later than created shows that creation counts.
        await WithSettingsAsync(settings with { NotificationRetentionDays = 10 }, async () =>
        {
            var old = await AddNotificationAsync(Now.AddDays(-11), user, sent: Now.AddDays(-9));
            var recent = await AddNotificationAsync(Now.AddDays(-9), user);

            await CleanupAsync();

            await api.WithDbAsync(async db =>
            {
                Assert.False(await db.Notifications.AnyAsync(item => item.Id == old));
                Assert.False(await db.NotificationRecipients.AnyAsync(item => item.NotificationId == old));
                Assert.True(await db.Notifications.AnyAsync(item => item.Id == recent));
                Assert.True(await db.NotificationRecipients.AnyAsync(item => item.NotificationId == recent));
                return true;
            });
        });
    }

    [MariaDbFact]
    public async Task NotificationsStayWhileTheirMailsAreStillToBeSent()
    {
        var (user, _) = await api.CreateExtraAccountAsync();
        var waiting = await AddNotificationAsync(Now.AddDays(-400), user);
        await AddMailAsync("Pending", Now.AddDays(-400), notificationId: waiting);
        var sending = await AddNotificationAsync(Now.AddDays(-400), user);
        await AddMailAsync("Processing", Now.AddDays(-400), notificationId: sending);
        var sent = await AddNotificationAsync(Now.AddDays(-400), user);
        await AddMailAsync("Sent", Now.AddDays(-400), notificationId: sent);

        await CleanupAsync();

        Assert.True(await NotificationExistsAsync(waiting));
        Assert.True(await NotificationExistsAsync(sending));
        Assert.False(await NotificationExistsAsync(sent));
    }

    [MariaDbFact]
    public async Task SentMailsAreDeletedWhenTheirPeriodHasPassed()
    {
        var settings = await GetSettingsAsync();
        await WithSettingsAsync(settings with { EmailHistoryRetentionDays = 20 }, async () =>
        {
            var sent = await AddMailAsync("Sent", Now.AddDays(-21));
            var failed = await AddMailAsync("Failed", Now.AddDays(-21));
            var cancelled = await AddMailAsync("Cancelled", Now.AddDays(-21), initiativeId: api.Data.InitiativeB);
            var pending = await AddMailAsync("Pending", Now.AddDays(-21));
            var processing = await AddMailAsync("Processing", Now.AddDays(-21));
            var recent = await AddMailAsync("Sent", Now.AddDays(-19));

            var result = await CleanupAsync();

            Assert.True(result.Emails >= 3);
            Assert.False(await MailExistsAsync(sent));
            Assert.False(await MailExistsAsync(failed));
            Assert.False(await MailExistsAsync(cancelled));
            Assert.True(await MailExistsAsync(pending));
            Assert.True(await MailExistsAsync(processing));
            Assert.True(await MailExistsAsync(recent));
        });
    }

    [MariaDbFact]
    public async Task MailsStayWhileTheirCleanupIsSwitchedOff()
    {
        var settings = await GetSettingsAsync();
        Guid sent = default;
        await WithSettingsAsync(settings with { EnableEmailHistoryCleanup = false }, async () =>
        {
            sent = await AddMailAsync("Sent", Now.AddDays(-400));

            await CleanupAsync();

            Assert.True(await MailExistsAsync(sent));
        });

        await CleanupAsync();
        Assert.False(await MailExistsAsync(sent));
    }

    [MariaDbFact]
    public async Task DashboardNoticesAreDeletedWhenThePeriodAfterTheirEndHasPassed()
    {
        var settings = await GetSettingsAsync();
        await WithSettingsAsync(settings with { NotificationRetentionDays = 10 }, async () =>
        {
            var endedLongAgo = await AddNoticeAsync(active: true, created: Now.AddDays(-400), validUntil: Now.AddDays(-11));
            var endedRecently = await AddNoticeAsync(active: true, created: Now.AddDays(-400), validUntil: Now.AddDays(-9));
            var withoutEnd = await AddNoticeAsync(active: true, created: Now.AddDays(-400));
            var switchedOffLongAgo = await AddNoticeAsync(active: false, created: Now.AddDays(-400), updated: Now.AddDays(-11));
            var neverChangedAndOff = await AddNoticeAsync(active: false, created: Now.AddDays(-11));
            var switchedOffRecently = await AddNoticeAsync(active: false, created: Now.AddDays(-400), updated: Now.AddDays(-9));
            // Prepared while switched off: they count from their start or their end, not from when they were written.
            var preparedForLater = await AddNoticeAsync(active: false, created: Now.AddDays(-400), validFrom: Now.AddDays(5));
            var startedRecently = await AddNoticeAsync(active: false, created: Now.AddDays(-400), validFrom: Now.AddDays(-9));
            var preparedWithEnd = await AddNoticeAsync(active: false, created: Now.AddDays(-400), validUntil: Now.AddDays(30));

            await CleanupAsync();

            Assert.False(await NoticeExistsAsync(endedLongAgo));
            Assert.True(await NoticeExistsAsync(endedRecently));
            Assert.True(await NoticeExistsAsync(withoutEnd));
            Assert.False(await NoticeExistsAsync(switchedOffLongAgo));
            Assert.False(await NoticeExistsAsync(neverChangedAndOff));
            Assert.True(await NoticeExistsAsync(switchedOffRecently));
            Assert.True(await NoticeExistsAsync(preparedForLater));
            Assert.True(await NoticeExistsAsync(startedRecently));
            Assert.True(await NoticeExistsAsync(preparedWithEnd));
        });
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
        var usedRecently = await AddLinkAsync(user, expires: Now.AddDays(-29), used: Now.AddDays(-35));

        await CleanupAsync();

        await api.WithDbAsync(async db =>
        {
            Assert.False(await db.PasswordResetTokens.AnyAsync(item => item.Id == usedLongAgo));
            Assert.False(await db.PasswordResetTokens.AnyAsync(item => item.Id == unusedLongAgo));
            Assert.True(await db.PasswordResetTokens.AnyAsync(item => item.Id == usedRecently));
            return true;
        });
    }

    // Signing in again or setting a new password must not collide with the daily run.
    [MariaDbFact]
    public async Task EndingAllSessionsWorksWhileTheDailyRunDeletes()
    {
        var (user, _) = await api.CreateExtraAccountAsync();
        var endedLongAgo = await AddSessionAsync(user, expires: Now.AddDays(-400));
        var running = await AddSessionAsync(user, expires: Now.AddDays(10));
        await using var scope = api.Host.Services.CreateAsyncScope();
        var options = new DbContextOptionsBuilder<AppDbContext>(scope.ServiceProvider.GetRequiredService<DbContextOptions<AppDbContext>>())
            .AddInterceptors(new BeforeSaving(() => CleanupAsync()))
            .Options;
        await using var db = new AppDbContext(options);

        await new RefreshSessionService(db).RevokeAllAsync(user, "test");

        await api.WithDbAsync(async check =>
        {
            Assert.False(await check.RefreshSessions.AnyAsync(item => item.Id == endedLongAgo));
            Assert.NotNull((await check.RefreshSessions.AsNoTracking().SingleAsync(item => item.Id == running)).RevokedAtUtc);
            return true;
        });
    }

    [MariaDbFact]
    public async Task RenewingOrSigningOutWithASessionThatEndedLeavesItToTheDailyRun()
    {
        var (user, _) = await api.CreateExtraAccountAsync();
        var renewToken = Guid.NewGuid().ToString("N");
        var signOutToken = Guid.NewGuid().ToString("N");
        var renewed = await AddSessionAsync(user, expires: Now.AddDays(-40), token: renewToken);
        var signedOut = await AddSessionAsync(user, expires: Now.AddDays(-40), token: signOutToken);

        await api.WithScopeAsync(async services =>
        {
            var sessions = services.GetRequiredService<RefreshSessionService>();
            Assert.Null(await sessions.RotateAsync(renewToken, new DefaultHttpContext()));
            await sessions.RevokeAsync(signOutToken, "logout");
            return true;
        });

        await api.WithDbAsync(async db =>
        {
            Assert.Null((await db.RefreshSessions.AsNoTracking().SingleAsync(item => item.Id == renewed)).RevokedAtUtc);
            Assert.Null((await db.RefreshSessions.AsNoTracking().SingleAsync(item => item.Id == signedOut)).RevokedAtUtc);
            return true;
        });
    }

    [MariaDbFact]
    public async Task NewLinksAndNewPasswordsLeaveLinksThatAlreadyEndedToTheDailyRun()
    {
        var (user, email) = await api.CreateExtraAccountAsync();
        var endedLongAgo = await AddLinkAsync(user, expires: Now.AddDays(-400));
        var client = api.CreateAnonymousClient();

        using (var asked = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(email)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, asked);
        var token = await api.ReadLatestLinkTokenAsync(email);
        using (var reset = await client.PostAsJsonAsync("/api/v1/auth/reset-password", new ResetPasswordRequest(token, "Own new password 1!")))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, reset);

        var link = await api.WithDbAsync(db => db.PasswordResetTokens.AsNoTracking().SingleOrDefaultAsync(item => item.Id == endedLongAgo));
        Assert.NotNull(link);
        Assert.Null(link.UsedAt);
    }

    [MariaDbFact]
    public async Task AStepThatFailsDoesNotStopTheOthers()
    {
        var (user, _) = await api.CreateExtraAccountAsync();
        var log = await AddAuditLogAsync(Now.AddDays(-400));
        var notification = await AddNotificationAsync(Now.AddDays(-400), user);
        var session = await AddSessionAsync(user, expires: Now.AddDays(-400));
        await api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER TestRefusesNotificationDelete BEFORE DELETE ON Notifications FOR EACH ROW SIGNAL SQLSTATE '45000'"));
        RetentionCleanupResult result;
        try
        {
            result = await CleanupAsync();
        }
        finally
        {
            await api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER IF EXISTS TestRefusesNotificationDelete"));
        }

        Assert.Equal(new[] { "notifications" }, result.Failed);
        Assert.False(await AuditLogExistsAsync(log));
        Assert.True(await NotificationExistsAsync(notification));
        Assert.False(await api.WithDbAsync(db => db.RefreshSessions.AnyAsync(item => item.Id == session)));
        var entry = await LatestRunAsync();
        Assert.Equal("failure", entry.Result);
        using var metadata = JsonDocument.Parse(entry.MetadataJson!);
        Assert.Equal("notifications", metadata.RootElement.GetProperty("failed").GetString());
        Assert.Equal(result.AuditLogs, metadata.RootElement.GetProperty("auditLogs").GetInt32());

        await CleanupAsync();
        Assert.False(await NotificationExistsAsync(notification));
    }

    // The proof names what is gone for good, also when a later batch fails.
    [MariaDbFact]
    public async Task AStepThatFailsHalfwayCountsWhatItAlreadyDeleted()
    {
        await CleanupAsync();
        var marker = Guid.NewGuid().ToString("N");
        await api.WithDbAsync(async db =>
        {
            db.AuditLogs.AddRange(Enumerable.Range(0, 1000).Select(_ => NewAuditLog(Now.AddDays(-400), marker)));
            db.AuditLogs.Add(NewAuditLog(Now.AddDays(-400), "refused-by-trigger"));
            return await db.SaveChangesAsync();
        });
        await api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER TestRefusesOneAuditLogDelete BEFORE DELETE ON AuditLogs FOR EACH ROW "
            + "IF OLD.EntityId = 'refused-by-trigger' THEN SIGNAL SQLSTATE '45000'; END IF"));
        RetentionCleanupResult result;
        try
        {
            result = await CleanupAsync();
        }
        finally
        {
            await api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER IF EXISTS TestRefusesOneAuditLogDelete"));
        }

        Assert.Equal(new[] { "auditLogs" }, result.Failed);
        Assert.Equal(1000, result.AuditLogs);
        using var metadata = JsonDocument.Parse((await LatestRunAsync()).MetadataJson!);
        Assert.Equal(1000, metadata.RootElement.GetProperty("auditLogs").GetInt32());

        await CleanupAsync();
        Assert.False(await AuditLogExistsAsync("refused-by-trigger"));
    }

    [MariaDbFact]
    public async Task ARunThatIsStoppedStillLeavesItsProof()
    {
        await CleanupAsync();
        var old = await AddAuditLogAsync(Now.AddDays(-400));
        using var stop = new CancellationTokenSource();
        await using var scope = api.Host.Services.CreateAsyncScope();
        var options = new DbContextOptionsBuilder<AppDbContext>(scope.ServiceProvider.GetRequiredService<DbContextOptions<AppDbContext>>())
            .AddInterceptors(new AfterDeleting(stop.Cancel))
            .Options;
        await using var db = new AppDbContext(options);
        var service = new RetentionCleanupService(db, new SystemSettingsService(db, new MemoryCache(new MemoryCacheOptions())),
            new AuditService(db, new HttpContextAccessor()), NullLogger<RetentionCleanupService>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.CleanupAsync(Now, stop.Token));

        Assert.False(await AuditLogExistsAsync(old));
        var entry = await LatestRunAsync();
        Assert.Equal("cancelled", entry.Result);
        using var metadata = JsonDocument.Parse(entry.MetadataJson!);
        Assert.True(metadata.RootElement.GetProperty("auditLogs").GetInt32() >= 1);
    }

    [MariaDbFact]
    public async Task ARunWithNothingToDeleteLeavesNoEntry()
    {
        await CleanupAsync();
        var entriesBefore = await api.WithDbAsync(db => db.AuditLogs.CountAsync(item => item.Action == "RETENTION_CLEANUP"));

        var result = await CleanupAsync();

        Assert.Equal(0, result.Total);
        Assert.Equal(entriesBefore, await api.WithDbAsync(db => db.AuditLogs.CountAsync(item => item.Action == "RETENTION_CLEANUP")));
    }

    [MariaDbFact]
    public async Task EachRunThatDeletesSomethingIsLogged()
    {
        await AddAuditLogAsync(Now.AddDays(-400));

        var result = await CleanupAsync();

        Assert.True(result.AuditLogs > 0);
        var log = await LatestRunAsync();
        Assert.Equal("success", log.Result);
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

    private Task<RetentionCleanupResult> CleanupAsync() => CleanupAsync(Now);

    private Task<RetentionCleanupResult> CleanupAsync(DateTime now)
        => api.WithScopeAsync(services => services.GetRequiredService<RetentionCleanupService>().CleanupAsync(now));

    private Task<int> SettingsEntriesAsync()
        => api.WithDbAsync(db => db.AuditLogs.CountAsync(item => item.Action == "SETTINGS_CHANGED"));

    private Task<AuditLog> LatestRunAsync() => api.WithDbAsync(db => db.AuditLogs.AsNoTracking()
        .Where(item => item.Action == "RETENTION_CLEANUP").OrderByDescending(item => item.Id).FirstAsync());

    private static AuditLog NewAuditLog(DateTime timestamp, string marker, int? initiativeId = null, string action = "TEST_EVENT") => new()
    {
        Action = action,
        EntityType = "Test",
        EntityId = marker,
        InitiativeId = initiativeId,
        TimestampUtc = timestamp,
        Result = "success"
    };

    private async Task<string> AddAuditLogAsync(DateTime timestamp, int? initiativeId = null, string action = "TEST_EVENT")
    {
        var marker = Guid.NewGuid().ToString("N");
        await api.WithDbAsync(async db =>
        {
            db.AuditLogs.Add(NewAuditLog(timestamp, marker, initiativeId, action));
            return await db.SaveChangesAsync();
        });
        return marker;
    }

    private Task<bool> AuditLogExistsAsync(string marker)
        => api.WithDbAsync(db => db.AuditLogs.AnyAsync(item => item.EntityId == marker));

    private async Task<Guid> AddNotificationAsync(DateTime created, int userId, DateTime? sent = null)
    {
        var notification = new Notification
        {
            Id = Guid.NewGuid(), Type = "GeneralInfo", Subject = "Test", Message = "Test", CreatedByUserId = userId,
            CreatedAt = created, SentAt = sent ?? created, Status = "Sent", RecipientGroup = "SingleUser"
        };
        notification.Recipients.Add(new NotificationRecipient
        {
            Id = Guid.NewGuid(), NotificationId = notification.Id, UserId = userId, Email = "empfaenger@example.invalid",
            DisplayName = "Test Empfänger", Status = "Sent", SentAt = sent ?? created, CreatedAt = created
        });
        await api.WithDbAsync(async db =>
        {
            db.Notifications.Add(notification);
            return await db.SaveChangesAsync();
        });
        return notification.Id;
    }

    private Task<bool> NotificationExistsAsync(Guid id)
        => api.WithDbAsync(db => db.Notifications.AnyAsync(item => item.Id == id));

    private async Task<Guid> AddMailAsync(string status, DateTime created, Guid? notificationId = null, int? initiativeId = null)
    {
        var mail = new EmailOutbox
        {
            Id = Guid.NewGuid(), EmailType = "GeneralInfo", Recipient = "e***@example.invalid", Subject = "Test",
            TemplateName = "GeneralInfo", Status = status, CreatedAtUtc = created, NotificationId = notificationId,
            InitiativeId = initiativeId, SentAtUtc = status == "Sent" ? created : null
        };
        await api.WithDbAsync(async db =>
        {
            db.EmailOutbox.Add(mail);
            return await db.SaveChangesAsync();
        });
        return mail.Id;
    }

    private Task<bool> MailExistsAsync(Guid id)
        => api.WithDbAsync(db => db.EmailOutbox.AnyAsync(item => item.Id == id));

    private async Task<Guid> AddNoticeAsync(bool active, DateTime created, DateTime? validUntil = null, DateTime? updated = null, DateTime? validFrom = null)
    {
        var notice = new AdminNotification
        {
            Id = Guid.NewGuid(), Title = "Test", Message = "Test", Audience = AdminNotificationAudience.All,
            Priority = AdminNotificationPriority.Info, ValidFromUtc = validFrom ?? created, ValidUntilUtc = validUntil,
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

    private async Task<Guid> AddSessionAsync(int userId, DateTime expires, DateTime? revoked = null, string? token = null)
    {
        var session = new RefreshSession
        {
            // The cookie is stored as the same hash as a password link.
            Id = Guid.NewGuid(), UserId = userId, TokenHash = token is null ? Guid.NewGuid().ToString("N") : PasswordResetTokenHelper.HashToken(token),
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

    // Lets the daily run delete in between, just before the changes of a request are saved.
    // Stops the run right after its first deletion, as a shutdown would.
    private sealed class AfterDeleting(Action stop) : DbCommandInterceptor
    {
        public override ValueTask<int> NonQueryExecutedAsync(
            System.Data.Common.DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.TrimStart().StartsWith("DELETE", StringComparison.OrdinalIgnoreCase))
                stop();
            return ValueTask.FromResult(result);
        }
    }

    private sealed class BeforeSaving(Func<Task> action) : SaveChangesInterceptor
    {
        private bool done;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!done)
            {
                done = true;
                await action();
            }
            return result;
        }
    }
}

// The new periods reach databases that already have settings with the proposed value, never with 0.
[Trait("Bereich", "Datenschutz")]
[Trait("Anforderung", "F14")]
public sealed class RetentionSettingsMigrationTests
{
    private const string PreviousMigration = "20261215145253_ClearRemainingCheckMarkEnds";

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
