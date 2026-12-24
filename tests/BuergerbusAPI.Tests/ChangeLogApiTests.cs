using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>
/// Who added, changed or deleted which entry of the master data. The log keeps its entries longer than the data itself,
/// so it names the changed fields but not what is in them. Rides have their own tests, see <see cref="RideHistoryApiTests"/>.
/// </summary>
[Trait("Bereich", "Änderungsprotokoll")]
[Trait("Anforderung", "P6")]
public sealed class ChangeLogApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string Personal = "Vertraulich";
    private static readonly DateTime Day = new(2027, 2, 1);

    private sealed record Kind(string EntityType, string Table, string AddUrl, string Url, object Added, object Changed, string ChangedFields, string? Context = null);

    [MariaDbTheory]
    [InlineData("passengers")]
    [InlineData("target-addresses")]
    [InlineData("vehicles")]
    [InlineData("maintenance")]
    [InlineData("damages")]
    [InlineData("absences")]
    [InlineData("pages")]
    [InlineData("footer-links")]
    [InlineData("initiatives")]
    public async Task AddingChangingAndDeletingAreInTheLogWithoutTheData(string name)
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var kind = await KindAsync(name);

        var id = await AddAsync(admin, kind);
        var added = Assert.Single(await EntriesAsync(kind, id));
        Assert.Equal(("Created", "Success", (int?)await UserIdAsync(TestAccounts.AdminA)), (added.Action, added.Result, added.UserId));
        Assert.Equal(name switch { "pages" or "footer-links" => null, "initiatives" => int.Parse(id), _ => api.Data.InitiativeA }, added.InitiativeId);

        // Somebody only looked at the form and saved it.
        await SaveAsync(admin, kind, id, kind.Added);
        Assert.Single(await EntriesAsync(kind, id));

        await SaveAsync(admin, kind, id, kind.Changed);
        var changed = (await EntriesAsync(kind, id)).Last();
        Assert.Equal("Updated", changed.Action);
        Assert.Equal(kind.ChangedFields, (await DetailsAsync(admin, changed.Id)).Metadata["changes"]);

        await DeleteAsync(admin, kind, id);
        var entries = await EntriesAsync(kind, id);
        Assert.Equal(["Created", "Updated", "Deleted"], entries.Select(entry => entry.Action));
        Assert.All(entries, entry =>
        {
            Assert.DoesNotContain(Personal, entry.MetadataJson ?? string.Empty);
            if (kind.Context is null)
                Assert.True(entry.Action == "Updated" || entry.MetadataJson is null, entry.MetadataJson);
            else
                Assert.Contains(kind.Context, entry.MetadataJson);
        });
    }

    [MariaDbTheory]
    [InlineData("passengers")]
    [InlineData("target-addresses")]
    [InlineData("vehicles")]
    [InlineData("maintenance")]
    [InlineData("damages")]
    [InlineData("absences")]
    [InlineData("pages")]
    [InlineData("footer-links")]
    [InlineData("initiatives")]
    public async Task NothingIsStoredWithoutItsEntry(string name)
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var kind = await KindAsync(name);
        var another = await KindAsync(name);
        var id = await AddAsync(admin, kind);
        var before = await ChecksumAsync(kind.Table);

        await RefusedAsync("Created", () => AddAsync(admin, another));
        Assert.Equal(before, await ChecksumAsync(kind.Table));
        await RefusedAsync("Updated", () => SaveAsync(admin, kind, id, kind.Changed));
        Assert.Equal(before, await ChecksumAsync(kind.Table));
        await RefusedAsync("Deleted", () => DeleteAsync(admin, kind, id));
        Assert.Equal(before, await ChecksumAsync(kind.Table));
    }

    [MariaDbFact]
    [Trait("Anforderung", "F14")]
    public async Task AChangedProfileNamesEachFieldThatWasChanged()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var (id, _) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var name = await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id).Select(user => user.Nutzername).SingleAsync());
        var profile = new UpdateUserProfileRequest(Personal, Personal, name, Personal, "00000", Personal, "B", Day, Day.AddYears(5), "0000", Personal, true, new(Personal, true));

        await PutProfileAsync(profile);
        Assert.Equal(("DriverUpdated", "Driver", "Bemerkung, Bemerkung zum Fahrerprofil, Führerscheinklasse, Letzte G25, Nachname, Nächste G25, Ort, Postleitzahl, Straße, Telefonnummer, Vorname"),
            await LastAsync());

        // Nothing is different, so there is nothing to tell.
        var entries = await CountAsync();
        await PutProfileAsync(profile);
        Assert.Equal(entries, await CountAsync());

        await PutProfileAsync(profile with { Username = $"{name}-neu", Aktiv = false });
        Assert.Equal(("DriverUpdated", "Driver", "Benutzername, Fahrerprofil, Kontostatus"), await LastAsync());

        Assert.False(await api.WithDbAsync(db => db.AuditLogs.AnyAsync(entry => entry.EntityId == id.ToString() && entry.MetadataJson!.Contains(Personal))));

        async Task PutProfileAsync(UpdateUserProfileRequest request)
        {
            using var response = await admin.PutAsJsonAsync($"/api/v1/users/{id}", request);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        }

        Task<int> CountAsync() => api.WithDbAsync(db => db.AuditLogs.CountAsync(entry => entry.EntityId == id.ToString()));

        async Task<(string, string, string)> LastAsync()
        {
            var entry = await api.WithDbAsync(db => db.AuditLogs.Where(entry => entry.EntityId == id.ToString()).OrderBy(entry => entry.Id).LastAsync());
            return (entry.Action, entry.EntityType, (await DetailsAsync(admin, entry.Id)).Metadata["changes"]);
        }
    }

    [MariaDbFact]
    [Trait("Anforderung", "F14")]
    public async Task AnAccountIsNotChangedWithoutItsEntry()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var (id, _) = await api.CreateExtraAccountAsync();
        var name = await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id).Select(user => user.Nutzername).SingleAsync());
        var before = await ChecksumAsync("Benutzer");

        await RefusedAsync("Updated", async () =>
        {
            using var response = await admin.PutAsJsonAsync($"/api/v1/users/{id}",
                new UpdateUserProfileRequest("Test", null, name, null, null, null, null, null, null, null, null, false, null));
            response.EnsureSuccessStatusCode();
        });
        await RefusedAsync("InitiativeAssigned", async () =>
        {
            using var response = await admin.PutAsJsonAsync($"/api/v1/users/{id}/initiative", new { InitiativeId = api.Data.InitiativeB });
            response.EnsureSuccessStatusCode();
        });

        Assert.Equal(before, await ChecksumAsync("Benutzer"));
    }

    // The disposition changes less of it, but by the same rules.
    [MariaDbFact]
    [Trait("Anforderung", "F04")]
    public async Task ADriverIsNotChangedWithoutItsEntry()
    {
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var driver = await AddDriverAsync();
        var before = (await ChecksumAsync("Benutzer"), await ChecksumAsync("Fahrer"));

        await RefusedAsync("DriverUpdated", async () =>
        {
            using var response = await disposition.PutAsJsonAsync($"/api/v1/drivers/{driver}", new { Telefonnummer = "0", Bemerkung = Personal });
            response.EnsureSuccessStatusCode();
        });

        Assert.Equal(before, (await ChecksumAsync("Benutzer"), await ChecksumAsync("Fahrer")));
    }

    // They are only added and deleted, and one request can be for several days.
    [MariaDbFact]
    [Trait("Anforderung", "F04")]
    public async Task DutyTimesAreNotStoredWithoutTheirEntry()
    {
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var url = $"/api/v1/drivers/{await AddDriverAsync()}/duty-times";
        var id = (await AddDutyAsync(1))[0].GetProperty("id").GetInt32();
        var before = await ChecksumAsync("Dienstzeiten");

        await RefusedAsync("Created", () => AddDutyAsync(2, 3));
        Assert.Equal(before, await ChecksumAsync("Dienstzeiten"));
        await RefusedAsync("Deleted", async () =>
        {
            using var response = await disposition.DeleteAsync($"/api/v1/duty-times/{id}");
            response.EnsureSuccessStatusCode();
        });
        Assert.Equal(before, await ChecksumAsync("Dienstzeiten"));

        async Task<JsonElement> AddDutyAsync(params int[] days)
        {
            using var response = await disposition.PostAsJsonAsync(url, new { wochentage = days, von = "08:00", bis = "12:00" });
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
    }

    // For example from a list that was opened before somebody else assigned it.
    [MariaDbFact]
    [Trait("Anforderung", "F14")]
    public async Task AssigningTheInitiativeAnAccountAlreadyHasIsNotInTheLog()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var (id, _) = await api.CreateExtraAccountAsync();

        foreach (var initiative in new[] { api.Data.InitiativeA, api.Data.InitiativeB, api.Data.InitiativeB })
        {
            using var response = await admin.PutAsJsonAsync($"/api/v1/users/{id}/initiative", new UpdateInitiativeRequest(initiative));
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        }

        Assert.Equal(1, await api.WithDbAsync(db => db.AuditLogs.CountAsync(entry => entry.Action == "InitiativeAssigned" && entry.EntityId == id.ToString())));
    }

    [MariaDbFact]
    [Trait("Anforderung", "F01")]
    public async Task ANewPasswordIsNotStoredWithoutItsEntry()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        using var client = await api.LoginAsync(email, SeededApiFixture.Password);
        var before = (await ChecksumAsync("Benutzer"), await ChecksumAsync("RefreshSessions"));

        await RefusedAsync("password_changed", ChangeAsync);

        Assert.Equal(before, (await ChecksumAsync("Benutzer"), await ChecksumAsync("RefreshSessions")));
        // The account is as before, so the same form works now.
        await ChangeAsync();
        Assert.Equal("success", Assert.Single(await api.WithDbAsync(db => db.AuditLogs
            .Where(entry => entry.Action == "password_changed" && entry.EntityId == id.ToString()).Select(entry => entry.Result).ToListAsync())));

        async Task ChangeAsync()
        {
            using var response = await client.PostAsJsonAsync("/api/v1/auth/change-password", new ChangePasswordRequest(SeededApiFixture.Password, "Own new password 1!"));
            response.EnsureSuccessStatusCode();
        }
    }

    [MariaDbFact]
    [Trait("Anforderung", "F01")]
    public async Task AnInvitationIsNotSentAgainWithoutItsEntry()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var (id, _, _) = await api.InviteAsync();
        var before = (await ChecksumAsync("PasswordResetTokens"), await ChecksumAsync("EmailOutbox"));

        await RefusedAsync("InvitationSentAgain", async () =>
        {
            using var response = await admin.PostAsync($"/api/v1/users/{id}/invitation", null);
            response.EnsureSuccessStatusCode();
        });

        Assert.Equal(before, (await ChecksumAsync("PasswordResetTokens"), await ChecksumAsync("EmailOutbox")));
    }

    [MariaDbFact]
    [Trait("Anforderung", "F02")]
    public async Task ARegularPassengerThatBecomesInactiveByItselfIsInTheLog()
    {
        var id = await AddUnusedPassengerAsync();

        await DeactivateAsync();
        await DeactivateAsync();

        var entry = Assert.Single(await api.WithDbAsync(db => db.AuditLogs.AsNoTracking().Where(item => item.EntityType == "Passenger" && item.EntityId == id.ToString()).ToListAsync()));
        Assert.Equal(("Updated", "Success", null, (int?)api.Data.InitiativeA), (entry.Action, entry.Result, entry.UserId, entry.InitiativeId));
        var details = await DetailsAsync(await api.ClientAsync(TestAccounts.AdminA), entry.Id);
        Assert.Equal(("Aktivstatus", "period_without_ride"), (details.Metadata["changes"], details.Metadata["reason"]));
    }

    [MariaDbFact]
    [Trait("Anforderung", "F02")]
    public async Task ARegularPassengerStaysActiveWithoutTheEntry()
    {
        var id = await AddUnusedPassengerAsync();

        await RefusedAsync("Updated", DeactivateAsync);

        Assert.True(await api.WithDbAsync(db => db.Fahrgaeste.Where(item => item.Id == id).Select(item => item.Aktiv).SingleAsync()));
    }

    // An empty value is not a hidden one. The page shows a dash for it.
    [MariaDbTheory]
    [InlineData("null", "")]
    [InlineData("\"\"", "")]
    [InlineData("""["Ort", null, 3]""", "Ort, , 3")]
    [InlineData("""[{"feld":"Tour","alt":null,"neu":"Nord"}]""", "Tour: - → Nord")]
    [InlineData("""[{"feld":"Tour","alt":"Nord","neu":""}]""", "Tour: Nord → -")]
    [InlineData("""[{"feld":"Bemerkungen","alt":null,"neu":null}]""", "Bemerkungen")]
    [InlineData("""[{"feld":"Fahrer","alt":null,"neu":null,"altFahrerId":null,"neuFahrerId":7}]""", "Fahrer: - → Nr. 7")]
    [InlineData("""{"name":"Vertraulich"}""", "[ausgeblendet]")]
    [InlineData("""[{"name":"Vertraulich"}]""", "[ausgeblendet]")]
    [InlineData("""[{"feld":null,"neu":"Vertraulich"}]""", "[ausgeblendet]")]
    public async Task OnlyWhatIsHiddenIsCalledHidden(string value, string shown)
    {
        var id = await api.WithDbAsync(async db =>
        {
            var entry = new AuditLog { Action = "Updated", EntityType = "Test", Result = "Success", TimestampUtc = DateTime.UtcNow, MetadataJson = $$"""{"value":{{value}}}""" };
            db.AuditLogs.Add(entry);
            await db.SaveChangesAsync();
            return entry.Id;
        });

        Assert.Equal(shown, (await DetailsAsync(await api.ClientAsync(TestAccounts.AdminA), id)).Metadata["value"]);
    }

    private Task DeactivateAsync() => new FahrgastCleanupService(api.Host.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<FahrgastCleanupService>.Instance)
        .DeactivateOldFahrgaeste();

    private Task<int> AddUnusedPassengerAsync() => api.WithDbAsync(async db =>
    {
        var longAgo = DateTime.UtcNow.AddYears(-2);
        var passenger = new Fahrgast
        {
            InitiativeId = api.Data.InitiativeA, Vorname = "Testgast", Nachname = "Inaktiv", Adresse = "Teststraße 1, 00000 Testort",
            Aktiv = true, AngelegtAm = longAgo, LetzteNutzung = longAgo
        };
        db.Fahrgaeste.Add(passenger);
        await db.SaveChangesAsync();
        return passenger.Id;
    });

    private async Task<Kind> KindAsync(string name)
    {
        var (a, b) = (api.Data.InitiativeA, api.Data.InitiativeB);
        var unique = Guid.NewGuid().ToString("N")[..12];
        switch (name)
        {
            case "passengers":
                var passenger = new CreateFahrgastDto(Personal, Personal, Personal, null, Personal, null, null, null, null, null, true, a);
                return new("Passenger", "Fahrgaeste", $"/api/v1/{name}", $"/api/v1/{name}", passenger,
                    new CreateFahrgastDto($"{Personal} 2", $"{Personal} 2", $"{Personal} 2", "test@example.invalid", "0", Personal, "0", "0", Personal, null, false, b),
                    "Adresse, Aktivstatus, Bemerkung, E-Mail, Festnetznummer, Handynummer, Hinweise, Initiative, Nachname, Telefonnummer, Vorname");
            case "target-addresses":
                return new("TargetAddress", "Zieladressen", $"/api/v1/{name}", $"/api/v1/{name}",
                    new SaveZieladresseRequest(Personal, Personal, null, a), new SaveZieladresseRequest($"{Personal} 2", $"{Personal} 2", Personal, b),
                    "Adresse, Bezeichnung, Hinweise, Initiative");
            case "vehicles":
                return new("Vehicle", "Fahrzeuge", $"/api/v1/{name}", $"/api/v1/{name}",
                    new CreateFahrzeugRequest($"T-{unique}", $"Testbus {unique}", 8, 100, Day, a, null, "Einsatzbereit"),
                    new UpdateFahrzeugRequest($"X-{unique}", $"Testbus {unique} 2", 7, 200, Day.AddDays(1), b, Personal, "Wartung"),
                    "Bemerkung, Betriebsaufnahme, Bezeichnung, Initiative, Kapazität, Kennzeichen, Kilometerstand, Status", unique);
            case "maintenance":
                var maintained = await AddVehicleAsync();
                return new("Maintenance", "Wartungen", $"/api/v1/vehicles/{maintained}/{name}", $"/api/v1/{name}",
                    new CreateWartungRequest(Day, null, Personal, Personal, null), new UpdateWartungRequest(Day.AddDays(1), Day.AddYears(1), $"{Personal} 2", $"{Personal} 2", 12.5m),
                    "Grund, Kosten, Letzter Termin, Nächster Termin, Ort", $"\"vehicleId\":{maintained}");
            case "damages":
                var damaged = await AddVehicleAsync();
                return new("Damage", "Schaeden", $"/api/v1/vehicles/{damaged}/{name}", $"/api/v1/{name}",
                    new CreateSchadenRequest(Personal, Day, null, "Offen"), new UpdateSchadenRequest($"{Personal} 2", Day.AddDays(1), Day.AddDays(2), "Behoben"),
                    "Behoben am, Beschreibung, Entstanden am, Status", $"\"vehicleId\":{damaged}");
            case "absences":
                var driver = await AddDriverAsync();
                return new("DriverAbsence", "Abwesenheiten", $"/api/v1/drivers/{driver}/{name}", $"/api/v1/{name}",
                    new SaveAbwesenheitRequest(Day, Day.AddDays(1), AbwesenheitsArt.Urlaub), new SaveAbwesenheitRequest(Day.AddDays(1), Day.AddDays(3), AbwesenheitsArt.Krank),
                    "Art, Bis, Von", $"\"driverId\":{driver}");
            case "pages":
                return new("SitePage", "SitePages", $"/api/v1/admin/{name}", $"/api/v1/admin/{name}",
                    new CreatePageRequest($"test-{unique}", $"Testseite {unique}", Personal, true, false, null),
                    new UpdatePageRequest($"test-{unique}-2", $"Testseite {unique} 2", $"{Personal} 2", false, true, 5),
                    "Im Footer, Inhalt, Reihenfolge, Slug, Titel, Veröffentlicht", unique);
            case "footer-links":
                var page = await AddAsync(await api.ClientAsync(TestAccounts.AdminA), await KindAsync("pages"));
                return new("FooterLink", "FooterLinks", $"/api/v1/admin/{name}", $"/api/v1/admin/{name}",
                    new CreateFooterLinkRequest($"Testlink {unique}", FooterLinkType.ExternalUrl, null, "https://example.invalid/", 1, true, false),
                    new UpdateFooterLinkRequest($"Testlink {unique} 2", FooterLinkType.InternalPage, Guid.Parse(page), null, 2, false, true),
                    "Aktivstatus, Externe URL, In neuem Tab, Label, Link-Typ, Reihenfolge, Seite", unique);
            default:
                // Only then the application lets initiatives be deleted.
                await api.AddDeletableInitiativeAsync();
                return new("Initiative", "Initiativen", $"/api/v1/admin/{name}", $"/api/v1/admin/{name}",
                    new CreateInitiativeRequest($"Test {unique}", null), new UpdateInitiativeDetailsRequest($"Test {unique} 2", "Test"),
                    "Beschreibung, Name", unique);
        }
    }

    private async Task<int> AddDriverAsync()
    {
        var (userId, _) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        return await api.WithDbAsync(db => db.Fahrer.Where(driver => driver.BenutzerId == userId).Select(driver => driver.Id).SingleAsync());
    }

    private Task<int> AddVehicleAsync() => api.WithDbAsync(async db =>
    {
        var vehicle = new Fahrzeug
        {
            InitiativeId = api.Data.InitiativeA, Bezeichnung = "Testbus Protokoll", Kennzeichen = "TT-TT 1", Kapazitaet = 8, Kilometerstand = 1,
            Betriebsaufnahme = Day, Status = "Einsatzbereit", Aktiv = true
        };
        db.Fahrzeuge.Add(vehicle);
        await db.SaveChangesAsync();
        return vehicle.Id;
    });

    private static async Task<string> AddAsync(HttpClient client, Kind kind)
    {
        using var response = await client.PostAsJsonAsync(kind.AddUrl, kind.Added);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").ToString();
    }

    private static async Task SaveAsync(HttpClient client, Kind kind, string id, object request)
    {
        using var response = await client.PutAsJsonAsync($"{kind.Url}/{id}", request);
        response.EnsureSuccessStatusCode();
    }

    private static async Task DeleteAsync(HttpClient client, Kind kind, string id)
    {
        using var response = await client.DeleteAsync($"{kind.Url}/{id}");
        response.EnsureSuccessStatusCode();
    }

    private Task RefusedAsync(string action, Func<Task> change) => Assert.ThrowsAnyAsync<Exception>(() => api.WithoutLogEntryAsync(action, async () =>
    {
        await change();
        return true;
    }));

    private Task<List<AuditLog>> EntriesAsync(Kind kind, string id) => api.WithDbAsync(db => db.AuditLogs.AsNoTracking()
        .Where(entry => entry.EntityType == kind.EntityType && entry.EntityId == id).OrderBy(entry => entry.Id).ToListAsync());

    // As the administration sees it.
    private static async Task<AuditLogDetailDto> DetailsAsync(HttpClient admin, long id)
        => (await admin.GetFromJsonAsync<AuditLogDetailDto>($"/api/v1/admin/audit-logs/{id}"))!;

    private Task<int> UserIdAsync(TestAccount account) => api.WithDbAsync(db => db.Benutzer.Where(user => user.Email == account.Email).Select(user => user.Id).SingleAsync());

    private Task<object> ChecksumAsync(string table) => api.WithDbAsync(async db =>
    {
        await db.Database.OpenConnectionAsync();
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"CHECKSUM TABLE `{table}`";
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return reader.GetValue(1);
    });
}
