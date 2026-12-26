using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Tests.Seed;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MySqlConnector;
using Xunit;

namespace BuergerbusAPI.Tests;

// The first start of the current version with a database of version 1.1.0, without the cleanup that deletes old entries
// afterwards. What the new columns contain is up to the tests of the single migrations.
[Trait("Bereich", "Betrieb")]
[Trait("Anforderung", "P6")]
public sealed class FirstReleaseUpgradeTests
{
    // The last one in version 1.1.0.
    private const string LastMigrationOfFirstRelease = "20260717123812_AddEmailTemplates";
    private const string Password = "Synthetic upgrade password 1!";

    private static readonly DateTime RideStart = new(2030, 7, 15, 9, 0, 0);
    private static readonly DateTime CheckMark = new(2026, 6, 3, 14, 7, 31, 250);

    [MariaDbFact]
    public async Task EverythingStoredWithTheFirstReleaseIsStillThereAndCanBeUsed()
    {
        var connectionString = TestDatabase.CreateIsolatedConnectionString();
        try
        {
            await CreateFirstReleaseAsync(connectionString);
            var before = await ReadAllAsync(connectionString);
            Assert.Equal([], ColumnsWithoutValue(before));

            await using var host = new ApiTestHost(connectionString: connectionString);
            // The application migrates when it starts.
            _ = host.Server;

            var after = await ReadAllAsync(connectionString);
            string[] intended =
            [
                "Fahrten 2 Endzeit: 2026-06-03T14:07:31.2500000 -> (leer)",
                "RefreshSessions 5 IpAddressHash: Spalte entfernt",
                "RefreshSessions 5 UserAgentHash: Spalte entfernt",
                "Schaeden 2 InitiativeId: 2 -> 1",
                "Teilstrecken 1 Reihenfolge: 1 -> (leer)",
                "Teilstrecken 2 Reihenfolge: 2 -> (leer)",
                "Wartungen 2 InitiativeId: 2 -> 1"
            ];
            var differences = Differences(before, after);
            var wrong = differences.Except(intended).Select(difference => $"Nicht vorgesehen: {difference}")
                .Concat(intended.Except(differences).Select(difference => $"Fehlt: {difference}")).ToList();
            Assert.True(wrong.Count == 0, $"""
                Die Migrationen ändern etwas anderes als vorgesehen. Ist das gewollt, gehört es in die Liste, und der alte Wert
                darf nicht verloren sein. Sonst ist die Migration falsch.
                {string.Join(Environment.NewLine, wrong)}
                """);
            Assert.Equal(before["Fahrten"]["2"]["Endzeit"], after["Fahrten"]["2"]["AbgeschlossenAm"]);

            await UseAsync(host);
        }
        finally
        {
            await TestDatabase.DropQuietlyAsync(connectionString);
        }
    }

    private static async Task UseAsync(ApiTestHost host)
    {
        // With the password from before.
        using var admin = await LoginAsync(host, "admin@example.invalid", 1);
        using var dispatcher = await LoginAsync(host, "disponent@example.invalid", 2);
        using var driver = await LoginAsync(host, "fahrer@example.invalid", 3);

        const string firstPage = "?page=1&pageSize=50";
        foreach (var path in new[] { "users" + firstPage, "admin/initiatives", "admin/audit-logs" + firstPage, "admin/broadcast-emails",
                     "admin/email/outbox" + firstPage, "admin/email/templates", "admin/notifications", "admin/pages", "admin/footer-links", "admin/settings" })
            await ReadAsync(admin, path);
        foreach (var path in new[] { "drivers", "vehicles/1/maintenance", "vehicles/1/damages", "notifications/active" })
            await ReadAsync(dispatcher, path);
        Assert.Equal([1], await RideIdsAsync(dispatcher, RideStart));
        Assert.Equal([1], await RideIdsAsync(driver, RideStart));
        Assert.Equal([2, 3], await RideIdsAsync(dispatcher, CheckMark));

        var ride = await ReadAsync(dispatcher, "rides/1");
        Assert.Equal(["Fahrgast1", "Fahrgast2"], ride.GetProperty("teilnehmer").EnumerateArray()
            .Select(passenger => passenger.GetProperty("vorname").GetString()));

        var created = Assert.Single((await ReadAsync(dispatcher, "rides/1/history")).EnumerateArray());
        Assert.Equal("Angelegt", created.GetProperty("art").GetString());
        Assert.Equal("Titel 1", (await ReadAsync(admin, "admin/audit-logs/1")).GetProperty("metadata").GetProperty("title").GetString());

        await SaveAsync(dispatcher, "passengers/1", await ReadAsync(dispatcher, "passengers/1"));
        await SaveAsync(dispatcher, "vehicles/1", Assert.Single((await ReadAsync(dispatcher, "vehicles")).EnumerateArray()));
        await SaveAsync(dispatcher, "rides/1", TestData.RideRequest("Titel neu", RideStart, "Offen", driverId: 1, vehicleId: 1, passengerId: 1));
    }

    private static async Task<List<int>> RideIdsAsync(HttpClient client, DateTime day)
        => [.. (await ReadAsync(client, $"rides?from={day:yyyy-MM-dd}&to={day:yyyy-MM-dd}")).EnumerateArray()
            .Select(ride => ride.GetProperty("id").GetInt32()).Order()];

    private static async Task<HttpClient> LoginAsync(ApiTestHost host, string email, byte client)
    {
        var api = host.CreateApiClient(new IPAddress([192, 0, 2, client]));
        using var response = await api.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, Password));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var login = await response.Content.ReadFromJsonAsync<LoginResponseDto>();
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);
        return api;
    }

    private static async Task<JsonElement> ReadAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync($"/api/v1/{path}");
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task SaveAsync(HttpClient client, string path, object entry)
    {
        using var response = await client.PutAsJsonAsync($"/api/v1/{path}", entry);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
    }

    private static async Task CreateFirstReleaseAsync(string connectionString)
    {
        await using (var database = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                         .UseMySql(connectionString, ServerVersion.Parse("11.0.0-mariadb")).Options))
            await database.GetService<IMigrator>().MigrateAsync(LastMigrationOfFirstRelease);

        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync();
        var passwordHash = new PasswordHasher<Benutzer>().HashPassword(new Benutzer { Nutzername = "", Email = "", PasswortHash = "" }, Password);

        await AddAsync("Initiativen", 1);
        await AddAsync("Initiativen", 2);
        foreach (var (id, name) in new[] { (1, "Admin"), (2, "Disponent"), (3, "Fahrer"), (4, "Gast") })
            await AddAsync("Rollen", id, ("Rollenname", name));
        foreach (var (id, role) in new[] { (1, "Admin"), (2, "Disponent"), (3, "Fahrer"), (4, "Gast") })
        {
            await AddAsync("Benutzer", id, ("Email", $"{role.ToLowerInvariant()}@example.invalid"), ("PasswortHash", passwordHash),
                ("AktiveRolle", role), ("InitiativeId", 1));
            await AddAsync("BenutzerRollen", id, ("BenutzerId", id), ("RolleId", id));
        }
        await AddAsync("Fahrer", 1, ("BenutzerId", 3));
        await AddAsync("Fahrgaeste", 1, ("Vorname", "Fahrgast1"), ("Email", "fahrgast1@example.invalid"), ("InitiativeId", 1));

        await AddAsync("Fahrzeuge", 1, ("Status", "Einsatzbereit"), ("Kapazitaet", 8), ("InitiativeId", 1));
        await AddAsync("Wartungen", 1, ("FahrzeugId", 1), ("InitiativeId", 1));
        await AddAsync("Schaeden", 1, ("FahrzeugId", 1), ("InitiativeId", 1), ("Status", "Offen"));
        // Left behind when the vehicle moved to the other initiative.
        await AddAsync("Wartungen", 2, ("FahrzeugId", 1), ("InitiativeId", 2));
        await AddAsync("Schaeden", 2, ("FahrzeugId", 1), ("InitiativeId", 2), ("Status", "Behoben"));

        await AddRideAsync(1, "Zugewiesen", RideStart, RideStart.AddHours(2));
        // Completed with the last check mark, and completed with a planned end.
        await AddRideAsync(2, "Abgeschlossen", CheckMark.Date.AddHours(9), CheckMark);
        await AddRideAsync(3, "Abgeschlossen", CheckMark.Date.AddHours(9), CheckMark.Date.AddHours(11), CheckMark.Date);
        await AddAsync("FahrtTeilnehmer", 1, ("FahrtId", 1), ("FahrgastId", 1), ("Vorname", "Fahrgast1"), ("AnonymisiertAm", null),
            ("IstAbgehakt", false), ("AbgehaktAm", null), ("IstTemporaer", false));
        await AddAsync("FahrtTeilnehmer", 2, ("FahrtId", 1), ("FahrgastId", null), ("Vorname", "Fahrgast2"), ("AnonymisiertAm", null),
            ("IstAbgehakt", false), ("AbgehaktAm", null));
        await AddAsync("FahrtTeilnehmer", 3, ("FahrtId", 2), ("FahrgastId", 1), ("AbgehaktAm", CheckMark), ("AnonymisiertAm", null),
            ("IstTemporaer", false));
        await AddAsync("FahrtTeilnehmer", 4, ("FahrtId", 3), ("FahrgastId", null));
        await AddAsync("Teilstrecken", 1, ("FahrtId", 1), ("FahrgastId", 1), ("FahrtTeilnehmerId", 1), ("Reihenfolge", 1),
            ("Startzeit", RideStart), ("Endzeit", RideStart.AddHours(1)));
        await AddAsync("Teilstrecken", 2, ("FahrtId", 1), ("FahrgastId", null), ("FahrtTeilnehmerId", 2), ("Reihenfolge", 2),
            ("Startzeit", RideStart.AddMinutes(10)), ("Endzeit", RideStart.AddHours(1)));

        await AddAsync("RefreshSessions", 5, ("UserId", 1));
        await AddAsync("PasswordResetTokens", 1, ("UserId", 1));
        await AddAsync("Notifications", 1, ("CreatedByUserId", 1));
        await AddAsync("NotificationRecipients", 1, ("NotificationId", Number(1)), ("UserId", 2));
        await AddAsync("EmailOutbox", 1, ("InitiativeId", 1), ("Status", "Sent"), ("NotificationId", Number(1)),
            ("NotificationRecipientId", Number(1)));
        await AddAsync("EmailTemplates", 1, ("TemplateType", "PasswordReset"));
        await AddAsync("AdminNotifications", 1, ("InitiativeId", 1), ("CreatedByUserId", 1), ("Audience", "All"), ("Priority", "Info"),
            ("ValidUntilUtc", RideStart));
        await AddAsync("AuditLogs", 1, ("InitiativeId", 1), ("UserId", 2), ("Action", "Created"), ("EntityType", "Ride"), ("EntityId", "1"),
            ("Result", "Success"), ("MetadataJson", """{"title":"Titel 1"}"""));
        await AddAsync("SitePages", 1);
        await AddAsync("FooterLinks", 1, ("SitePageId", Number(1)));
        await AddAsync("SystemSettings", 1);

        Task AddRideAsync(int id, string status, DateTime start, DateTime end, DateTime? lastDay = null)
            => AddAsync("Fahrten", id, ("Status", status), ("Fahrttyp", "standard"), ("Datum", start.Date), ("DatumBis", lastDay),
                ("Startzeit", start), ("Endzeit", end), ("FahrerId", 1), ("FahrzeugId", 1), ("AngelegtVonUserId", 2), ("InitiativeId", 1));

        Task AddAsync(string table, int id, params (string Column, object? Value)[] given)
            => InsertAsync(connection, table, id, given);
    }

    // Every column that is not given gets a value of its own, so a lost or mixed up one shows.
    private static async Task InsertAsync(MySqlConnection connection, string table, int id, (string Column, object? Value)[] given)
    {
        var columns = new List<(string Name, object? Value)>();
        await using (var read = new MySqlCommand(
                         "SELECT COLUMN_NAME, COLUMN_TYPE FROM information_schema.COLUMNS " +
                         "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @table ORDER BY ORDINAL_POSITION", connection))
        {
            read.Parameters.AddWithValue("@table", table);
            await using var reader = await read.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var name = reader.GetString(0);
                var match = given.Where(item => item.Column == name).ToArray();
                columns.Add((name, match is [var (_, value)] ? value : OwnValue(name, reader.GetString(1), columns.Count, id)));
            }
        }

        Assert.Empty(given.Select(item => item.Column).Except(columns.Select(column => column.Name)));
        await using var insert = new MySqlCommand(
            $"INSERT INTO `{table}` ({string.Join(", ", columns.Select(column => $"`{column.Name}`"))}) " +
            $"VALUES ({string.Join(", ", columns.Select((_, index) => $"@p{index}"))})", connection);
        for (var index = 0; index < columns.Count; index++)
            insert.Parameters.AddWithValue($"@p{index}", columns[index].Value);
        await insert.ExecuteNonQueryAsync();
    }

    private static object OwnValue(string column, string type, int position, int id) => type switch
    {
        _ when column == "Id" => type == "char(36)" ? Number(id) : id,
        "char(36)" => Number(100 + position),
        "tinyint(1)" => true,
        "longtext" => $"{column} {id} äöüß€ {new string('x', 3000)}",
        _ when type.StartsWith("varchar", StringComparison.Ordinal) => $"{column} {id} äß",
        _ when type.StartsWith("datetime", StringComparison.Ordinal) => new DateTime(2026, 5, 1, 8, position, id, 250),
        _ when type.StartsWith("decimal", StringComparison.Ordinal) => position + id + 0.25m,
        _ => position + id
    };

    private static Guid Number(int number) => new(number, 0, 0, new byte[8]);

    // Table, key of the row, column, value.
    private static async Task<SortedDictionary<string, SortedDictionary<string, Dictionary<string, string>>>> ReadAllAsync(string connectionString)
    {
        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync();
        var keys = new List<(string Table, string Column)>();
        await using (var read = new MySqlCommand(
                         "SELECT TABLE_NAME, COLUMN_NAME FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() " +
                         "AND COLUMN_KEY = 'PRI' AND TABLE_NAME <> '__EFMigrationsHistory' ORDER BY TABLE_NAME, ORDINAL_POSITION", connection))
        await using (var reader = await read.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                keys.Add((reader.GetString(0), reader.GetString(1)));

        var tables = new SortedDictionary<string, SortedDictionary<string, Dictionary<string, string>>>(StringComparer.Ordinal);
        foreach (var table in keys.GroupBy(key => key.Table, key => key.Column))
        {
            var rows = tables[table.Key] = new(StringComparer.Ordinal);
            await using var read = new MySqlCommand($"SELECT * FROM `{table.Key}`", connection);
            await using var reader = await read.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var row = Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, index => Text(reader.GetValue(index)));
                rows[string.Join("/", table.Select(column => row[column]))] = row;
            }
        }
        return tables;
    }

    private static string Text(object value) => value switch
    {
        DBNull => "(leer)",
        DateTime moment => moment.ToString("yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture),
        Guid number => int.Parse(number.ToString("N")[..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)!
    };

    // Their loss would go unnoticed.
    private static List<string> ColumnsWithoutValue(SortedDictionary<string, SortedDictionary<string, Dictionary<string, string>>> tables)
        => [.. tables.Where(table => table.Value.Count == 0).Select(table => table.Key),
            .. tables.SelectMany(table => table.Value.Values.SelectMany(row => row).GroupBy(cell => cell.Key, cell => cell.Value)
                .Where(column => column.All(value => value is "(leer)" or "False" or "0"))
                .Select(column => $"{table.Key}.{column.Key}"))];

    private static List<string> Differences(
        SortedDictionary<string, SortedDictionary<string, Dictionary<string, string>>> before,
        SortedDictionary<string, SortedDictionary<string, Dictionary<string, string>>> after)
    {
        var differences = new List<string>();
        foreach (var (table, rows) in before)
        {
            if (!after.TryGetValue(table, out var rowsAfter))
            {
                differences.Add($"{table}: Tabelle entfernt");
                continue;
            }
            foreach (var (key, row) in rows)
            {
                if (!rowsAfter.TryGetValue(key, out var rowAfter))
                {
                    differences.Add($"{table} {key}: Zeile entfernt");
                    continue;
                }
                foreach (var (column, value) in row.OrderBy(entry => entry.Key, StringComparer.Ordinal))
                    if (!rowAfter.TryGetValue(column, out var valueAfter))
                        differences.Add($"{table} {key} {column}: Spalte entfernt");
                    else if (valueAfter != value)
                        differences.Add($"{table} {key} {column}: {value} -> {valueAfter}");
            }
        }
        return differences;
    }
}
