using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Anforderung", "F08")]
public sealed class RideTimesMigrationTests
{
    private const string PreviousMigration = "20261214100722_AddRideParticipantCapacity";

    // Until now the last check mark wrote its moment in UTC as the end. It moves to its own column, planned ends stay.
    [MariaDbFact]
    public async Task TheMomentOfTheLastCheckMarkIsNoLongerTheEnd()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(TestDatabase.CreateIsolatedConnectionString(), ServerVersion.Parse("11.0.0-mariadb"))
            .Options;
        await using var database = new AppDbContext(options);

        try
        {
            await database.GetService<IMigrator>().MigrateAsync(PreviousMigration);
            await database.Database.OpenConnectionAsync();
            // Only the columns of the rides matter here, not the users and initiatives they belong to.
            await database.Database.ExecuteSqlRawAsync("SET FOREIGN_KEY_CHECKS = 0");
            var day = new DateTime(2026, 6, 1);
            var checkMark = new DateTime(2026, 6, 3, 14, 7, 31, 250);
            var plannedEnd = day.AddHours(11);
            await InsertRideAsync(database, 1, "Abgeschlossen", day.AddHours(9), checkMark);
            await InsertRideAsync(database, 2, "Abgeschlossen", day.AddHours(9), plannedEnd);
            await InsertRideAsync(database, 3, "Zugewiesen", day.AddHours(9), plannedEnd);
            await database.Database.ExecuteSqlAsync(
                $"INSERT INTO Teilstrecken (Id, Abholadresse, Zieladresse, Startzeit, FahrtId) VALUES (1, 'Haus', 'Praxis', {day.AddHours(9)}, 1)");

            await database.Database.MigrateAsync();

            var rides = await database.Fahrten.IgnoreQueryFilters().OrderBy(ride => ride.Id)
                .Select(ride => new { ride.Endzeit, ride.AbgeschlossenAm }).ToListAsync();
            Assert.Equal(
                new[]
                {
                    new { Endzeit = (DateTime?)null, AbgeschlossenAm = (DateTime?)checkMark },
                    new { Endzeit = (DateTime?)plannedEnd, AbgeschlossenAm = (DateTime?)null },
                    new { Endzeit = (DateTime?)plannedEnd, AbgeschlossenAm = (DateTime?)null }
                },
                rides);
            Assert.Equal(TeilstreckenArt.Hinfahrt,
                await database.Teilstrecken.IgnoreQueryFilters().Select(leg => leg.Art).SingleAsync());
        }
        finally
        {
            await database.Database.EnsureDeletedAsync();
        }
    }

    private static Task InsertRideAsync(AppDbContext database, int id, string status, DateTime start, DateTime end)
        => database.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO Fahrten (Id, Titel, Datum, Zielort, Fahrttyp, Startzeit, Endzeit, Status, AngelegtAm, AngelegtVonUserId, InitiativeId)
             VALUES ({id}, 'Fahrt', {start.Date}, 'Praxis', 'standard', {start}, {end}, {status}, {start}, 1, 1)
             """);
}
