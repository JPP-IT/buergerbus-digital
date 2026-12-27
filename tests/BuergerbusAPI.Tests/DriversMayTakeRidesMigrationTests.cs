using BuergerbusAPI.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Fahrten")]
[Trait("Anforderung", "F18")]
public sealed class DriversMayTakeRidesMigrationTests
{
    private const string PreviousMigration = "20261223100000_SortPassengersByPickupTime";

    // Before the setting all drivers could take open rides.
    [MariaDbFact]
    public async Task DriversOfExistingInitiativesGoOnTakingRides()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(TestDatabase.CreateIsolatedConnectionString(), ServerVersion.Parse("11.0.0-mariadb"))
            .Options;
        await using var database = new AppDbContext(options);

        try
        {
            await database.GetService<IMigrator>().MigrateAsync(PreviousMigration);
            await database.Database.ExecuteSqlAsync($"INSERT INTO Initiativen (Id, Name, AngelegtAm) VALUES (1, 'Test', {new DateTime(2026, 6, 1)})");

            await database.Database.MigrateAsync();

            Assert.True(await database.Initiativen.IgnoreQueryFilters().Select(initiative => initiative.FahrerDuerfenUebernehmen).SingleAsync());
        }
        finally
        {
            await database.Database.EnsureDeletedAsync();
        }
    }
}
