using BuergerbusAPI.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Anmeldung")]
[Trait("Anforderung", "F01")]
public sealed class SessionMigrationTests
{
    private const string PreviousMigration = "20261221112440_AddRidePassengerPhonesAndHints";

    // Sharing one id, the logout of one person would end the logins of everybody.
    [MariaDbFact]
    public async Task ExistingLoginsStayIndependentOfEachOther()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(TestDatabase.CreateIsolatedConnectionString(), ServerVersion.Parse("11.0.0-mariadb"))
            .Options;
        await using var database = new AppDbContext(options);

        try
        {
            await database.GetService<IMigrator>().MigrateAsync(PreviousMigration);
            var day = new DateTime(2026, 12, 1);
            await database.Database.ExecuteSqlAsync($"INSERT INTO Initiativen (Id, Name, AngelegtAm) VALUES (1, 'Test', {day})");
            await database.Database.ExecuteSqlAsync(
                $"INSERT INTO Benutzer (Id, Nutzername, Email, PasswortHash, AngelegtAm, Aktiv, AuthVersion, InitiativeId) VALUES (1, 'Test', 'test@example.invalid', '', {day}, 1, 1, 1)");
            foreach (var token in new[] { "a", "b" })
                await database.Database.ExecuteSqlAsync(
                    $"INSERT INTO RefreshSessions (Id, UserId, TokenHash, CreatedAtUtc, ExpiresAtUtc, AuthVersion) VALUES ({Guid.NewGuid()}, 1, {token}, {day}, {day}, 1)");

            await database.Database.MigrateAsync();

            var sessions = await database.RefreshSessions.ToListAsync();
            Assert.Equal(2, sessions.Count);
            Assert.All(sessions, session => Assert.Equal(session.Id, session.FamilyId));
        }
        finally
        {
            await database.Database.EnsureDeletedAsync();
        }
    }
}
