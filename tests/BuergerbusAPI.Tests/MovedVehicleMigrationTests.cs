using BuergerbusAPI.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Initiativen")]
[Trait("Anforderung", "F14")]
public sealed class MovedVehicleMigrationTests
{
    private const string PreviousMigration = "20261213030917_AddBenutzerAktiviertAm";

    [MariaDbFact]
    public async Task MaintenanceAndDamagesFollowVehiclesThatWereMovedEarlier()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(TestDatabase.CreateIsolatedConnectionString(), ServerVersion.Parse("11.0.0-mariadb"))
            .Options;
        await using var database = new AppDbContext(options);

        try
        {
            await database.GetService<IMigrator>().MigrateAsync(PreviousMigration);
            var day = new DateTime(2026, 6, 1);
            await database.Database.ExecuteSqlAsync($"INSERT INTO Initiativen (Id, Name, AngelegtAm) VALUES (1, 'Früher', {day}), (2, 'Heute', {day})");
            await database.Database.ExecuteSqlAsync(
                $"INSERT INTO Fahrzeuge (Id, Kennzeichen, Bezeichnung, Kapazitaet, Kilometerstand, Betriebsaufnahme, Status, Aktiv, InitiativeId) VALUES (1, 'TEST-1', 'Testbus', 8, 0, {day}, 'Einsatzbereit', 1, 2)");
            await database.Database.ExecuteSqlAsync($"INSERT INTO Wartungen (LetzterTermin, Ort, FahrzeugId, InitiativeId) VALUES ({day}, 'Testwerkstatt', 1, 1)");
            await database.Database.ExecuteSqlAsync($"INSERT INTO Schaeden (Beschreibung, Enstanden_Am, Status, FahrzeugId, InitiativeId) VALUES ('Testschaden', {day}, 'Offen', 1, 1)");

            await database.Database.MigrateAsync();

            Assert.Equal(2, await database.Wartungen.Select(item => item.InitiativeId).SingleAsync());
            Assert.Equal(2, await database.Schaeden.Select(item => item.InitiativeId).SingleAsync());
        }
        finally
        {
            await database.Database.EnsureDeletedAsync();
        }
    }
}
