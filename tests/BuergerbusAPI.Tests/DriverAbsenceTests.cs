using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// The separation of the initiatives is covered by InitiativeFilterTests, which checks every table.
[Trait("Bereich", "Fahrerverwaltung")]
[Trait("Anforderung", "F04")]
public sealed class DriverAbsenceTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private static readonly DateTime From = new(2030, 8, 1);
    private static readonly DateTime Until = new(2030, 8, 15);

    [MariaDbTheory]
    [InlineData(AbwesenheitsArt.Urlaub)]
    [InlineData(AbwesenheitsArt.Krank)]
    [InlineData(AbwesenheitsArt.Fortbildung)]
    [InlineData(AbwesenheitsArt.Sonstiges)]
    public async Task AbsenceIsStoredWithDriverPeriodKindAndInitiative(AbwesenheitsArt kind)
    {
        var (_, driverId) = await CreateDriverAsync();
        var id = await AddAsync(driverId, api.Data.InitiativeA, kind);

        var stored = await api.WithDbAsync(db => db.Abwesenheiten.AsNoTracking()
            .Include(item => item.Fahrer).Include(item => item.Initiative).SingleAsync(item => item.Id == id));

        Assert.Equal((driverId, From, Until, kind), (stored.Fahrer!.Id, stored.Von, stored.Bis, stored.Art));
        Assert.Equal("Testinitiative A", stored.Initiative!.Name);
        // Stored by name, so a new kind needs no migration and may stand anywhere in the list.
        Assert.Equal(kind.ToString(), await api.WithDbAsync(db => db.Database
            .SqlQuery<string>($"SELECT Art AS Value FROM Abwesenheiten WHERE Id = {id}").SingleAsync()));
    }

    [MariaDbFact]
    public async Task DriverCanHaveSeveralAbsences()
    {
        var (_, driverId) = await CreateDriverAsync();
        var first = await AddAsync(driverId, api.Data.InitiativeA);
        var second = await AddAsync(driverId, api.Data.InitiativeA, AbwesenheitsArt.Fortbildung);

        var driver = await api.WithDbAsync(db => db.Fahrer.AsNoTracking()
            .Include(item => item.Abwesenheiten).SingleAsync(item => item.Id == driverId));

        Assert.Equal([first, second], driver.Abwesenheiten.Select(item => item.Id).Order());
    }

    [MariaDbFact]
    public async Task AbsenceNeedsAnExistingDriver()
        => await Assert.ThrowsAsync<DbUpdateException>(() => AddAsync(int.MaxValue, api.Data.InitiativeA));

    [MariaDbFact]
    public async Task DeletedAccountTakesOnlyItsOwnAbsencesAlong()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var (userId, driverId) = await CreateDriverAsync();
        var (_, otherDriverId) = await CreateDriverAsync();
        var deletedId = await AddAsync(driverId, api.Data.InitiativeA);
        var keptId = await AddAsync(otherDriverId, api.Data.InitiativeA);

        using var response = await admin.DeleteAsync($"/api/v1/users/{userId}");

        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, response);
        Assert.Equal([keptId], await api.WithDbAsync(db => db.Abwesenheiten
            .Where(item => item.Id == deletedId || item.Id == keptId).Select(item => item.Id).ToListAsync()));
    }

    [MariaDbFact]
    public async Task AbsencesMoveWithTheAccountToAnotherInitiative()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var (userId, driverId) = await CreateDriverAsync();
        var (_, otherDriverId) = await CreateDriverAsync();
        var movedId = await AddAsync(driverId, api.Data.InitiativeA);
        var otherId = await AddAsync(otherDriverId, api.Data.InitiativeA);

        using var response = await admin.PutAsJsonAsync($"/api/v1/users/{userId}/initiative", new { InitiativeId = api.Data.InitiativeB });

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.Equal(api.Data.InitiativeB, await InitiativeOfAsync(movedId));
        Assert.Equal(api.Data.InitiativeA, await InitiativeOfAsync(otherId));
    }

    // The entry waits for the move and belongs to the new initiative then, where the former disposition has no access.
    [MariaDbTheory]
    [InlineData("absences")]
    [InlineData("duty-times")]
    public async Task AnEntryAddedWhileTheAccountMovesTakesTheNewInitiative(string kind)
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var (userId, driverId) = await CreateDriverAsync();
        var tomorrow = RideTimes.LocalNow().Date.AddDays(1);
        object request = kind == "absences"
            ? new SaveAbwesenheitRequest(tomorrow, tomorrow.AddDays(1), AbwesenheitsArt.Urlaub)
            : new CreateDienstzeitenRequest([1], new(8, 0), new(12, 0));

        var statuses = await api.WithDbAsync(async db =>
        {
            await using var move = await db.Database.BeginTransactionAsync();
            await db.Benutzer.Where(user => user.Id == userId).ExecuteUpdateAsync(set => set.SetProperty(user => user.InitiativeId, api.Data.InitiativeB));
            var entries = Task.WhenAll(PostAsync(admin), PostAsync(dispatcher));
            await Task.WhenAny(entries, Task.Delay(500));
            Assert.False(entries.IsCompleted);
            await move.CommitAsync();
            return await entries;
        });

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.NotFound], statuses);
        var initiatives = await api.WithDbAsync(db => kind == "absences"
            ? db.Abwesenheiten.Where(item => item.FahrerId == driverId).Select(item => item.InitiativeId).ToListAsync()
            : db.Dienstzeiten.Where(item => item.FahrerId == driverId).Select(item => item.InitiativeId).ToListAsync());
        Assert.Equal([api.Data.InitiativeB], initiatives);

        async Task<HttpStatusCode> PostAsync(HttpClient client)
        {
            using var response = await client.PostAsJsonAsync($"/api/v1/drivers/{driverId}/{kind}", request);
            return response.StatusCode;
        }
    }

    [MariaDbFact]
    public async Task AbsencesMoveWithTheAccountWhenItsInitiativeIsDeleted()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var initiativeId = await api.AddDeletableInitiativeAsync();
        // An admin who also drives, because an admin can be left in an initiative that is deleted.
        var (userId, driverId) = await CreateDriverAsync(AuthUtils.AdminRole);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.InitiativeId, initiativeId)));
        var id = await AddAsync(driverId, initiativeId);

        using var response = await admin.DeleteAsync($"/api/v1/admin/initiatives/{initiativeId}");

        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, response);
        var defaultInitiativeId = await api.WithDbAsync(db => db.Initiativen.Where(item => item.Name == "Default").Select(item => item.Id).SingleAsync());
        Assert.Equal(defaultInitiativeId, await InitiativeOfAsync(id));
    }

    private async Task<(int UserId, int DriverId)> CreateDriverAsync(params string[] otherRoles)
    {
        var (userId, _) = await api.CreateExtraAccountAsync([AuthUtils.FahrerRole, .. otherRoles]);
        return (userId, await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == userId).Select(item => item.Id).SingleAsync()));
    }

    private Task<int> InitiativeOfAsync(int id)
        => api.WithDbAsync(db => db.Abwesenheiten.Where(item => item.Id == id).Select(item => item.InitiativeId).SingleAsync());

    private Task<int> AddAsync(int driverId, int initiativeId, AbwesenheitsArt kind = AbwesenheitsArt.Urlaub) => api.WithDbAsync(async db =>
    {
        var absence = new Abwesenheit { FahrerId = driverId, Von = From, Bis = Until, Art = kind, InitiativeId = initiativeId };
        db.Abwesenheiten.Add(absence);
        await db.SaveChangesAsync();
        return absence.Id;
    });
}
