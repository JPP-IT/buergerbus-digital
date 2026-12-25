using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// MariaDB keeps no time zone. A moment in UTC has to say so in every answer, otherwise the browser takes it for the
// local time and shows it one hour too early in winter and two in summer.
[Trait("Bereich", "Zeiten")]
[Trait("Anforderung", "F08")]
public sealed class StoredTimesApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string Notices = "/api/v1/admin/notifications";

    // Planned on the clock in Berlin, or only a date. Every other column is a moment in UTC.
    // A new column needs a place here or none, and AppDbContext has to agree.
    private static readonly string[] OnTheClockInBerlin =
    [
        "Abwesenheit.Bis", "Abwesenheit.Von",
        "Benutzer.LetzteG25", "Benutzer.NaechsteG25", "Benutzer.TagesuebersichtErledigtBis",
        "FahrtSerie.Beginn", "FahrtSerie.Ende",
        "Fahrten.Datum", "Fahrten.DatumBis", "Fahrten.Endzeit", "Fahrten.Startzeit",
        "Fahrzeug.Betriebsaufnahme",
        "Mietanfrage.Bis", "Mietanfrage.Von",
        "Schaden.Behoben_Am", "Schaden.Enstanden_Am",
        "Sperrzeit.Bis", "Sperrzeit.Von",
        "Teilstrecke.Endzeit", "Teilstrecke.Startzeit", "Teilstrecke.Terminzeit",
        "Wartungen.LetzterTermin", "Wartungen.NaechsterTermin"
    ];

    [Fact]
    public async Task EveryStoredTimeIsUtcOrOnTheClockOnPurpose()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql("Server=127.0.0.1", ServerVersion.Parse("11.4.14-mariadb")).Options);

        var withoutUtc = db.Model.GetEntityTypes()
            .SelectMany(type => type.GetProperties(), (type, property) => (type, property))
            .Where(item => (Nullable.GetUnderlyingType(item.property.ClrType) ?? item.property.ClrType) == typeof(DateTime))
            .Where(item => item.property.GetTypeMapping().Converter?.ConvertFromProvider(new DateTime(2027, 7, 1)) is not DateTime { Kind: DateTimeKind.Utc })
            .Select(item => $"{item.type.ClrType.Name}.{item.property.Name}");

        Assert.Equal(OnTheClockInBerlin, withoutUtc.Order(StringComparer.Ordinal));
    }

    // Opening a notice and saving it unchanged moved its period by one or two hours each time.
    [MariaDbFact]
    public async Task ANoticeKeepsItsPeriodWhenItIsSavedUnchanged()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var notice = new Dictionary<string, object?>
        {
            ["title"] = "Test", ["message"] = "Test", ["audience"] = "All", ["priority"] = "Info", ["isActive"] = false,
            ["validFromUtc"] = "2027-07-01T08:00:00Z", ["validUntilUtc"] = "2027-12-01T17:30:00Z"
        };
        using var created = await admin.PostAsJsonAsync(Notices, notice);
        await ApiAssert.StatusAsync(HttpStatusCode.Created, created);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        for (var round = 0; round < 2; round++)
        {
            var read = await admin.GetFromJsonAsync<JsonElement>($"{Notices}/{id}");
            // Read as a browser does: without a Z it is the local time, here the one in Berlin.
            notice["validFromUtc"] = AsBrowser(read.GetProperty("validFromUtc").GetString()!);
            notice["validUntilUtc"] = AsBrowser(read.GetProperty("validUntilUtc").GetString()!);
            using var saved = await admin.PutAsJsonAsync($"{Notices}/{id}", notice);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        }

        var stored = await api.WithDbAsync(db => db.AdminNotifications.AsNoTracking().SingleAsync(item => item.Id == id));
        Assert.Equal(new DateTime(2027, 7, 1, 8, 0, 0), stored.ValidFromUtc);
        Assert.Equal(new DateTime(2027, 12, 1, 17, 30, 0), stored.ValidUntilUtc);
    }

    // A client may also name the offset instead of Z.
    [MariaDbFact]
    public async Task AMomentWithAnOffsetIsStoredInUtc()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        using var created = await admin.PostAsJsonAsync(Notices, new
        {
            title = "Test", message = "Test", audience = "All", priority = "Info", isActive = false, validFromUtc = "2027-07-01T10:00:00+02:00"
        });
        await ApiAssert.StatusAsync(HttpStatusCode.Created, created);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var read = await admin.GetFromJsonAsync<JsonElement>($"{Notices}/{id}");

        Assert.Equal("2027-07-01T08:00:00Z", read.GetProperty("validFromUtc").GetString());
    }

    [MariaDbTheory]
    [InlineData("/api/v1/admin/notifications", "validFromUtc", "createdAtUtc", "updatedAtUtc")]
    [InlineData("/api/v1/admin/audit-logs?page=1&pageSize=25", "timestampUtc")]
    [InlineData("/api/v1/admin/email/outbox", "createdAtUtc", "sentAtUtc", "nextAttemptUtc")]
    [InlineData("/api/v1/admin/email/templates", "updatedAtUtc")]
    [InlineData("/api/v1/admin/broadcast-emails", "createdAt", "sentAt")]
    [InlineData("/api/v1/admin/pages", "createdAt", "updatedAt")]
    [InlineData("/api/v1/admin/footer-links", "createdAt", "updatedAt")]
    [InlineData("/api/v1/admin/initiatives", "angelegtAm", "geaendertAm")]
    [InlineData("/api/v1/admin/settings", "updatedAtUtc")]
    [InlineData("/api/v1/passengers", "angelegtAm", "geaendertAm", "letzteNutzung")]
    [InlineData("/api/v1/notifications/active", "validFromUtc", "createdAtUtc", "updatedAtUtc")]
    public async Task EveryMomentInAnAnswerNamesUtc(string path, params string[] fields)
    {
        await AddOneOfEverythingAsync();
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        var answer = await admin.GetFromJsonAsync<JsonElement>(path);

        foreach (var field in fields)
        {
            // A mail template nobody has changed yet carries the year 1 instead of a moment.
            var values = Values(answer, field).Where(value => !value.StartsWith("0001-", StringComparison.Ordinal)).ToList();
            Assert.True(values.Count > 0, $"{path} hat keinen Wert für {field}.");
            Assert.All(values, value => Assert.EndsWith("Z", value));
        }
    }

    // The clock in Berlin stays as it is. With a Z the browser would add one or two hours.
    [MariaDbFact]
    public async Task PlannedTimesNameNoTimeZone()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        var rides = await admin.GetFromJsonAsync<JsonElement>(CalendarPaths.Rides(TestData.FirstDay, TestData.LastDay));

        foreach (var field in new[] { "datum", "startzeit", "geplantesEnde" })
        {
            var values = Values(rides, field).ToList();
            Assert.True(values.Count > 0, $"Keine Fahrt hat {field}.");
            Assert.All(values, value => Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d$", value));
        }

        Assert.All(Values(rides, "angelegtAm"), value => Assert.EndsWith("Z", value));
    }

    // "Heute" begins at midnight in Berlin, not one or two hours later.
    [MariaDbFact]
    public async Task MailsSentTodayCountFromMidnightInBerlin()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var midnight = RideTimes.ToUtc(RideTimes.LocalNow().Date);
        var before = await SentTodayAsync();

        await AddMailAsync(midnight.AddSeconds(-1));
        Assert.Equal(before, await SentTodayAsync());

        await AddMailAsync(midnight);
        Assert.Equal(before + 1, await SentTodayAsync());

        async Task<int> SentTodayAsync()
            => (await admin.GetFromJsonAsync<JsonElement>("/api/v1/admin/email/dashboard")).GetProperty("sentToday").GetInt32();
    }

    private static string AsBrowser(string value)
    {
        var time = DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        var utc = time.Kind == DateTimeKind.Utc ? time : TimeZoneInfo.ConvertTimeToUtc(time, RideTimes.Berlin);
        return utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    }

    private static IEnumerable<string> Values(JsonElement element, string field) => element.ValueKind switch
    {
        JsonValueKind.Array => element.EnumerateArray().SelectMany(item => Values(item, field)),
        JsonValueKind.Object => element.EnumerateObject().SelectMany(item => item.Value.ValueKind == JsonValueKind.String
            ? item.Name == field ? [item.Value.GetString()!] : []
            : Values(item.Value, field)),
        _ => []
    };

    private Task<int> AddMailAsync(DateTime sentAt) => api.WithDbAsync(db =>
    {
        db.EmailOutbox.Add(new EmailOutbox
        {
            Id = Guid.NewGuid(), EmailType = "GeneralInfo", Recipient = "test@example.invalid", Subject = "Test", Status = "Sent",
            CreatedAtUtc = sentAt, SentAtUtc = sentAt, NextAttemptUtc = sentAt
        });
        return db.SaveChangesAsync();
    });

    private Task<int> AddOneOfEverythingAsync() => api.WithDbAsync(async db =>
    {
        var now = DateTime.UtcNow;
        var initiative = await db.Initiativen.SingleAsync(item => item.Id == api.Data.InitiativeA);
        initiative.GeaendertAm = now;
        var admin = await db.Benutzer.FirstAsync(item => item.InitiativeId == initiative.Id);
        db.AdminNotifications.Add(new AdminNotification
        {
            Id = Guid.NewGuid(), Title = "Test", Message = "Test", IsActive = true, ValidFromUtc = now.AddDays(-1), CreatedAtUtc = now, UpdatedAtUtc = now
        });
        db.AuditLogs.Add(new AuditLog { TimestampUtc = now, Action = "Test", EntityType = "Test", Result = "success" });
        db.EmailOutbox.Add(new EmailOutbox
        {
            Id = Guid.NewGuid(), EmailType = "GeneralInfo", Recipient = "test@example.invalid", Subject = "Test", Status = "Sent",
            CreatedAtUtc = now, SentAtUtc = now, NextAttemptUtc = now
        });
        db.SitePages.Add(new SitePage { Id = Guid.NewGuid(), Slug = $"test-{Guid.NewGuid():N}", Title = "Test", Content = "Test", CreatedAt = now, UpdatedAt = now });
        db.FooterLinks.Add(new FooterLink { Id = Guid.NewGuid(), Label = "Test", ExternalUrl = "https://example.invalid", CreatedAt = now, UpdatedAt = now });
        if (!await db.EmailTemplates.AnyAsync())
        {
            db.EmailTemplates.Add(new EmailTemplate
            {
                TemplateType = "TripSelfRegistered", Subject = "Test", Heading = "Test", Intro = "Test", Body = "Test", Closing = "Test",
                Signature = "Test", Footer = "Test", UpdatedAtUtc = now
            });
        }

        db.Notifications.Add(new Notification
        {
            Id = Guid.NewGuid(), Type = "GeneralInfo", Subject = "Test", Message = "Test", RecipientGroup = "Test", Status = "Sent",
            CreatedByUserId = admin.Id, CreatedAt = now, SentAt = now
        });
        db.Fahrgaeste.Add(new Fahrgast
        {
            Vorname = "Test", Nachname = "Zeiten", Adresse = "Testweg 1", InitiativeId = initiative.Id, Aktiv = true,
            AngelegtAm = now, GeaendertAm = now, LetzteNutzung = now
        });
        return await db.SaveChangesAsync();
    });
}
