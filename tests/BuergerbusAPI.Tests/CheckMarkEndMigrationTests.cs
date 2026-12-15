using BuergerbusAPI.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Fahrten")]
[Trait("Anforderung", "F07")]
public sealed class CheckMarkEndMigrationTests
{
    private const string PreviousMigration = "20261214211101_AddRideTimesAndReturnTrips";

    // The last check mark used to enter its own moment as the end, in UTC. AddRideTimesAndReturnTrips moves it only
    // where the ride is still completed. Planned times have no seconds.
    [MariaDbFact]
    public async Task OnlyPlannedEndTimesRemain()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(TestDatabase.CreateIsolatedConnectionString(), ServerVersion.Parse("11.0.0-mariadb"))
            .Options;
        await using var database = new AppDbContext(options);

        try
        {
            await database.GetService<IMigrator>().MigrateAsync(PreviousMigration);
            var start = new DateTime(2026, 6, 1, 9, 0, 0);
            DateTime?[] ends = [start.AddHours(2), start.AddHours(2).AddSeconds(7), start.AddHours(2).AddMicroseconds(5), null];
            await database.Database.ExecuteSqlAsync($"INSERT INTO Initiativen (Id, Name, AngelegtAm) VALUES (1, 'Test', {start})");
            foreach (var end in ends)
                await database.Database.ExecuteSqlAsync(
                    $"SET FOREIGN_KEY_CHECKS = 0; INSERT INTO Fahrten (Titel, Datum, Zielort, Fahrttyp, Startzeit, Endzeit, Status, AngelegtAm, AngelegtVonUserId, InitiativeId) VALUES ('Test', {start.Date}, 'Testziel', 'standard', {start}, {end}, 'Zugewiesen', {start}, 1, 1); SET FOREIGN_KEY_CHECKS = 1");

            await database.Database.MigrateAsync();

            Assert.Equal([ends[0], null, null, null], await database.Fahrten.IgnoreQueryFilters().OrderBy(ride => ride.Id).Select(ride => ride.Endzeit).ToListAsync());
        }
        finally
        {
            await database.Database.EnsureDeletedAsync();
        }
    }
}
