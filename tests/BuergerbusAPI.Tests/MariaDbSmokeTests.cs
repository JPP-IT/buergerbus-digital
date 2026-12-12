using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;
using Xunit;

namespace BuergerbusAPI.Tests;

public sealed class MariaDbSmokeTests
{
    private const string LegacyMigration = "20260717123812_AddEmailTemplates";
    private const string LegacyInitiative = "Bestehende Testinitiative";
    private const string Password = "Synthetic local test password 1!";
    internal const string ConnectionVariable = "BUERGERBUS_TEST_MARIADB";

    [MariaDbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StartupMigratesSchemaAndSupportsAllFourRoles(bool withLegacySchema)
    {
        var connectionString = GetIsolatedConnectionString();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(connectionString, ServerVersion.Parse("11.0.0-mariadb"))
            .Options;
        await using var database = new AppDbContext(options);

        try
        {
            if (withLegacySchema)
            {
                await database.GetService<IMigrator>().MigrateAsync(LegacyMigration);
                await database.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO Initiativen (Name, AngelegtAm) VALUES ({LegacyInitiative}, {DateTime.UtcNow})");
            }

            await using var host = new ApiTestHost(connectionString: connectionString);
            using var dispatcherClient = host.CreateApiClient();
            using var readinessResponse = await dispatcherClient.GetAsync("/health/ready");
            Assert.Equal(HttpStatusCode.OK, readinessResponse.StatusCode);
            Assert.Equal("Healthy", await readinessResponse.Content.ReadAsStringAsync());
            Assert.Equal(database.Database.GetMigrations(), await database.Database.GetAppliedMigrationsAsync());

            using var scope = host.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var initiative = await db.Initiativen.SingleAsync();
            if (withLegacySchema)
                Assert.Equal(LegacyInitiative, initiative.Name);

            var adminInitiative = new Initiativen
            {
                Name = "Andere Testinitiative",
                AngelegtAm = DateTime.UtcNow
            };
            var roles = await db.Rollen.ToDictionaryAsync(role => role.Rollenname);
            var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<Benutzer>>();
            var admin = CreateUser(roles[AuthUtils.AdminRole], adminInitiative, passwordHasher);
            var dispatcher = CreateUser(roles[AuthUtils.DisponentRole], initiative, passwordHasher);
            var driverUser = CreateUser(roles[AuthUtils.FahrerRole], initiative, passwordHasher);
            var guest = CreateUser(roles[AuthUtils.GastRole], initiative, passwordHasher);
            var driver = new Fahrer { Benutzer = driverUser, Aktiv = true, AngelegtAm = DateTime.UtcNow };
            var vehicle = new Fahrzeug
            {
                InitiativeId = initiative.Id,
                Kennzeichen = "TEST-01",
                Bezeichnung = "Testbus",
                Kapazitaet = 4,
                Status = "Einsatzbereit",
                Aktiv = true,
                Betriebsaufnahme = new DateTime(2026, 1, 1)
            };
            db.Benutzer.AddRange(admin, dispatcher, driverUser, guest);
            db.Fahrer.Add(driver);
            db.Fahrzeuge.Add(vehicle);
            await db.SaveChangesAsync();

            await LoginAsync(dispatcherClient, dispatcher);
            var start = new DateTime(2030, 7, 12, 9, 0, 0);
            var end = start.AddMinutes(30);
            var request = new CreateFahrtRequest(
                new FahrtMetaDto("Testfahrt", start.Date, null, "Testziel", "standard", start,
                    end, null, "Offen", driver.Id, vehicle.Id, initiative.Id),
                [new CreateFahrtTeilnehmerDto(null, "Ada", "Testperson", null, null,
                    false, "Testabholung", "Testziel", start, end, 1, null)]);
            using var createResponse = await dispatcherClient.PostAsJsonAsync("/api/v1/rides", request);
            Assert.Equal(HttpStatusCode.OK, createResponse.StatusCode);
            var created = await createResponse.Content.ReadFromJsonAsync<FahrtenDto>();
            Assert.NotNull(created);
            Assert.True(created.Id > 0);

            var ridePath = $"/api/v1/rides/{created.Id}";
            var update = new UpdateFahrtRequest(request.Fahrt with { Bemerkung = "Teständerung" }, request.Teilnehmer);
            using var updateResponse = await dispatcherClient.PutAsJsonAsync(ridePath, update);
            Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);

            using var adminClient = host.CreateApiClient();
            await LoginAsync(adminClient, admin);
            var adminRide = await adminClient.GetFromJsonAsync<FahrtenDto>(ridePath);
            Assert.NotNull(adminRide);
            Assert.Equal(created.Id, adminRide.Id);
            Assert.Equal(initiative.Id, adminRide.InitiativeId);
            Assert.Equal(start, adminRide.Startzeit);
            Assert.Equal(end, adminRide.Endzeit);

            using var driverClient = host.CreateApiClient();
            await LoginAsync(driverClient, driverUser);
            var assignedRide = await driverClient.GetFromJsonAsync<FahrtenDto>(ridePath);
            Assert.NotNull(assignedRide);
            Assert.Equal(driver.Id, assignedRide.FahrerId);
            Assert.Equal(update.Fahrt.Bemerkung, assignedRide.Bemerkung);
            var participant = Assert.Single(assignedRide.Teilnehmer);
            Assert.Equal("Ada", participant.Vorname);
            Assert.Equal("Testziel", Assert.Single(participant.Teilstrecken).Zieladresse);
            using var driverUpdate = await driverClient.PutAsJsonAsync(ridePath, update);
            Assert.Equal(HttpStatusCode.Forbidden, driverUpdate.StatusCode);

            using var guestClient = host.CreateApiClient();
            await LoginAsync(guestClient, guest);
            var calendar = await guestClient.GetFromJsonAsync<FahrtenDto[]>("/api/v1/rides");
            Assert.NotNull(calendar);
            var calendarRide = Assert.Single(calendar);
            Assert.Equal(created.Id, calendarRide.Id);
            Assert.Empty(calendarRide.Teilnehmer);
            Assert.Empty(calendarRide.AngelegtVonUserName);
            Assert.Null(calendarRide.Bemerkung);
            using var guestDetail = await guestClient.GetAsync(ridePath);
            Assert.Equal(HttpStatusCode.Forbidden, guestDetail.StatusCode);

            await AssertLegacyRideOccupancyAsync(dispatcherClient, db,
                scope.ServiceProvider.GetRequiredService<SystemSettingsService>(), dispatcher, vehicle);
        }
        finally
        {
            await database.Database.EnsureDeletedAsync();
        }
    }

    private static async Task AssertLegacyRideOccupancyAsync(
        HttpClient client,
        AppDbContext db,
        SystemSettingsService settingsService,
        Benutzer dispatcher,
        Fahrzeug vehicle)
    {
        var settings = SystemSettingsService.ToDto(await settingsService.GetAsync());
        await settingsService.UpdateAsync(settings with { DefaultRideDurationMinutes = 90 },
            dispatcher.Id, CancellationToken.None);

        var morningStart = new DateTime(2030, 7, 17, 8, 30, 0);
        var overnightStart = new DateTime(2030, 7, 19, 23, 30, 0);
        var rentalStart = new DateTime(2030, 7, 22, 8, 30, 0);
        var rentalLastDay = rentalStart.Date.AddDays(1);
        var singleDayRental = new DateTime(2030, 7, 24, 8, 30, 0);
        var explicitStart = new DateTime(2030, 7, 25, 8, 30, 0);
        var explicitEnd = explicitStart.AddMinutes(45);

        // Historic bookings were stored without an end time. New bookings still require it.
        db.Fahrten.AddRange(
            StoredRide(morningStart),
            StoredRide(overnightStart),
            StoredRide(rentalStart, rideType: "rental", endDate: rentalLastDay),
            StoredRide(singleDayRental, rideType: "Vermietung"),
            StoredRide(explicitStart, end: explicitEnd));
        await db.SaveChangesAsync();

        // 08:30 plus the configured 90 minutes blocks until 10:00.
        await AssertCreateAsync(morningStart.AddMinutes(89), HttpStatusCode.Conflict);
        await AssertCreateAsync(morningStart.AddMinutes(90), HttpStatusCode.OK);
        await AssertCreateAsync(morningStart.Date.AddHours(15), HttpStatusCode.BadRequest, includeEnd: false);
        await AssertCreateAsync(morningStart.Date.AddHours(15), HttpStatusCode.OK);

        // Default duration can run past midnight and the boundary is exclusive.
        await AssertCreateAsync(overnightStart.AddMinutes(89), HttpStatusCode.Conflict);
        await AssertCreateAsync(overnightStart.AddMinutes(90), HttpStatusCode.OK);

        // A legacy rental without an explicit end occupies its inclusive final rental day.
        await AssertCreateAsync(rentalLastDay.AddHours(15), HttpStatusCode.Conflict);
        await AssertCreateAsync(singleDayRental.Date, HttpStatusCode.OK);
        await AssertCreateAsync(singleDayRental.Date.AddHours(15), HttpStatusCode.Conflict);
        await AssertCreateAsync(singleDayRental.Date.AddDays(1), HttpStatusCode.OK);

        // An explicitly stored end overrides the 90-minute default.
        await AssertCreateAsync(explicitEnd.AddMinutes(-1), HttpStatusCode.Conflict);
        await AssertCreateAsync(explicitEnd, HttpStatusCode.OK);

        Fahrten StoredRide(DateTime start, string rideType = "standard", DateTime? end = null, DateTime? endDate = null) =>
            new()
            {
                Titel = "Bestehende Testbuchung",
                Datum = start.Date,
                DatumBis = endDate,
                Fahrttyp = rideType,
                Zielort = "Testziel",
                Startzeit = start,
                Endzeit = end,
                Status = "Offen",
                AngelegtAm = DateTime.UtcNow,
                AngelegtVonUserId = dispatcher.Id,
                FahrzeugId = vehicle.Id,
                InitiativeId = vehicle.InitiativeId
            };

        async Task AssertCreateAsync(DateTime start, HttpStatusCode status, bool includeEnd = true)
        {
            DateTime? end = includeEnd ? start.AddMinutes(30) : null;
            var request = new CreateFahrtRequest(
                new FahrtMetaDto("Neue Testfahrt", start.Date, null, "Testziel", "standard",
                    start, end, null, "Offen", null, vehicle.Id, vehicle.InitiativeId),
                [new CreateFahrtTeilnehmerDto(null, "Ada", "Testperson", null, null,
                    false, "Testabholung", "Testziel", start, end, 1, null)]);
            using var response = await client.PostAsJsonAsync("/api/v1/rides", request);
            Assert.Equal(status, response.StatusCode);
        }
    }

    private static Benutzer CreateUser(Rollen role, Initiativen initiative, IPasswordHasher<Benutzer> passwordHasher)
    {
        var user = new Benutzer
        {
            Nutzername = $"Smoke Test {role.Rollenname}",
            Email = $"smoke-test-{role.Rollenname.ToLowerInvariant()}@example.invalid",
            PasswortHash = string.Empty,
            AktiveRolle = role.Rollenname,
            Aktiv = true,
            AngelegtAm = DateTime.UtcNow,
            Initiative = initiative,
            BenutzerRollen = [new BenutzerRolle { Rolle = role }]
        };
        user.PasswortHash = passwordHasher.HashPassword(user, Password);
        return user;
    }

    private static async Task LoginAsync(HttpClient client, Benutzer user)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(user.Email, Password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = await response.Content.ReadFromJsonAsync<LoginResponseDto>();
        Assert.NotNull(login);
        Assert.True(login.Success);
        Assert.Equal(user.AktiveRolle, login.User.ActiveRole);
        Assert.False(string.IsNullOrWhiteSpace(login.Token));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);
    }

    private static string GetIsolatedConnectionString()
    {
        var configured = Environment.GetEnvironmentVariable(ConnectionVariable)
            ?? throw new InvalidOperationException($"{ConnectionVariable} ist nicht gesetzt.");
        var connection = new MySqlConnectionStringBuilder(configured);
        if (connection.Server is not ("localhost" or "127.0.0.1" or "::1"))
            throw new InvalidOperationException($"{ConnectionVariable} muss auf eine lokale MariaDB zeigen.");

        connection.Database = $"buergerbus_test_{Guid.NewGuid():N}";
        connection.Pooling = false;
        return connection.ConnectionString;
    }
}

public sealed class MariaDbTheoryAttribute : TheoryAttribute
{
    public MariaDbTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(MariaDbSmokeTests.ConnectionVariable)))
            Skip = $"{MariaDbSmokeTests.ConnectionVariable} ist nicht gesetzt.";
    }
}
