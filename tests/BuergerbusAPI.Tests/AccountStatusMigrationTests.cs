using BuergerbusAPI.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Anmeldung")]
[Trait("Anforderung", "F01")]
public sealed class AccountStatusMigrationTests
{
    private const string PreviousMigration = "20261213025224_AddPasswordResetTokenPurpose";

    [MariaDbFact]
    public async Task OnlyExistingAccountsWithPasswordCountAsActive()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(TestDatabase.CreateIsolatedConnectionString(), ServerVersion.Parse("11.0.0-mariadb"))
            .Options;
        await using var database = new AppDbContext(options);

        try
        {
            await database.GetService<IMigrator>().MigrateAsync(PreviousMigration);
            var created = new DateTime(2026, 6, 1, 8, 0, 0);
            await database.Database.ExecuteSqlAsync($"INSERT INTO Initiativen (Name, AngelegtAm) VALUES ('Testinitiative', {created})");
            await database.Database.ExecuteSqlAsync(
                $"INSERT INTO Benutzer (Nutzername, Email, PasswortHash, AngelegtAm, Aktiv, AuthVersion, InitiativeId) SELECT 'Test Bestand', 'bestand@example.invalid', 'x', {created}, 1, 1, Id FROM Initiativen");
            await database.Database.ExecuteSqlAsync(
                $"INSERT INTO Benutzer (Nutzername, Email, PasswortHash, AngelegtAm, Aktiv, AuthVersion, InitiativeId) SELECT 'Test Eingeladen', 'eingeladen@example.invalid', '', {created}, 1, 1, Id FROM Initiativen");

            await database.Database.MigrateAsync();

            var activated = await database.Database
                .SqlQuery<DateTime?>($"SELECT AktiviertAm AS Value FROM Benutzer ORDER BY Id")
                .ToListAsync();
            Assert.Equal([created, null], activated);
        }
        finally
        {
            await database.Database.EnsureDeletedAsync();
        }
    }
}
