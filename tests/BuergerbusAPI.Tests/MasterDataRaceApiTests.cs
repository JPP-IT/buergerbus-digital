using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>Somebody deletes or moves the entry at the very moment somebody else saves it.</summary>
[Trait("Bereich", "Stammdaten")]
[Trait("Anforderung", "F13")]
public sealed class MasterDataRaceApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    [MariaDbTheory]
    [InlineData("maintenance")]
    [InlineData("damages")]
    public async Task AnEntryIsDeletedOnceAndGoneForTheOthers(string kind)
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        for (var round = 0; round < 5; round++)
        {
            var id = await AddEntryAsync(kind, await AddVehicleAsync());

            var statuses = await AtOnceAsync(8, index => index % 2 == 0
                ? dispatcher.DeleteAsync($"/api/v1/{kind}/{id}")
                : dispatcher.PutAsJsonAsync($"/api/v1/{kind}/{id}", Entry(kind)));

            Assert.Single(statuses, HttpStatusCode.NoContent);
            Assert.All(statuses, status => Assert.Contains(status, new[] { HttpStatusCode.NoContent, HttpStatusCode.OK, HttpStatusCode.NotFound }));
        }
    }

    [MariaDbTheory]
    [InlineData("maintenance")]
    [InlineData("damages")]
    public async Task ANewEntryIsRefusedWhenTheVehicleHasJustBeenDeleted(string kind)
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var vehicleId = await AddVehicleAsync();

        using var response = await WhileAsync(
            db => db.Fahrzeuge.Where(vehicle => vehicle.Id == vehicleId).ExecuteDeleteAsync(),
            () => dispatcher.PostAsJsonAsync($"/api/v1/vehicles/{vehicleId}/{kind}", Entry(kind)));

        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, response);
        Assert.Equal("Fahrzeug wurde nicht gefunden.", await response.Content.ReadFromJsonAsync<string>());
    }

    // Otherwise the former initiative would keep an entry of a vehicle that is not its own anymore.
    [MariaDbTheory]
    [InlineData("maintenance")]
    [InlineData("damages")]
    public async Task ANewEntryBelongsToTheInitiativeTheVehicleHasJustMovedTo(string kind)
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var vehicleId = await AddVehicleAsync();

        using var response = await WhileAsync(
            db => db.Fahrzeuge.Where(vehicle => vehicle.Id == vehicleId)
                .ExecuteUpdateAsync(set => set.SetProperty(vehicle => vehicle.InitiativeId, api.Data.InitiativeB)),
            () => admin.PostAsJsonAsync($"/api/v1/vehicles/{vehicleId}/{kind}", Entry(kind)));

        await ApiAssert.StatusAsync(HttpStatusCode.Created, response);
        Assert.Equal(api.Data.InitiativeB, await api.WithDbAsync(db => kind == "maintenance"
            ? db.Wartungen.Where(item => item.FahrzeugId == vehicleId).Select(item => item.InitiativeId).SingleAsync()
            : db.Schaeden.Where(item => item.FahrzeugId == vehicleId).Select(item => item.InitiativeId).SingleAsync()));
    }

    [MariaDbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProfileIsNotFoundWhenTheAccountHasJustBeenDeleted(bool rename)
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var (id, _) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var name = await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id).Select(user => user.Nutzername).SingleAsync());

        using var response = await WhileAsync(
            db => db.Benutzer.Where(user => user.Id == id).ExecuteDeleteAsync(),
            () => admin.PutAsJsonAsync($"/api/v1/users/{id}", new Dictionary<string, object?>
            {
                ["username"] = rename ? $"Test {Guid.NewGuid():N}" : name,
                ["ort"] = "Musterstadt"
            }));

        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, response);
        Assert.Equal("Benutzer wurde nicht gefunden.", await response.Content.ReadFromJsonAsync<string>());
    }

    [MariaDbFact]
    public async Task AnInitiativeIsNotFoundWhenSomebodyElseHasJustDeletedIt()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var initiativeId = await api.AddDeletableInitiativeAsync();

        using var response = await WhileAsync(
            db => db.Initiativen.Where(initiative => initiative.Id == initiativeId).ExecuteDeleteAsync(),
            () => admin.DeleteAsync($"/api/v1/admin/initiatives/{initiativeId}"));

        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, response);
        Assert.Equal("Initiative wurde nicht gefunden.", await response.Content.ReadFromJsonAsync<string>());
    }

    [MariaDbFact]
    public async Task AnInitiativeIsDeletedOnceAndNotFoundForTheOthers()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        for (var round = 0; round < 5; round++)
        {
            var initiativeId = await api.AddDeletableInitiativeAsync();

            var statuses = await AtOnceAsync(3, _ => admin.DeleteAsync($"/api/v1/admin/initiatives/{initiativeId}"));

            Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.NotFound, HttpStatusCode.NotFound], statuses.Order());
        }
    }

    // The change is not finished yet when the request arrives.
    private Task<HttpResponseMessage> WhileAsync(Func<AppDbContext, Task> change, Func<Task<HttpResponseMessage>> send) => api.WithDbAsync(async db =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        await change(db);
        var answer = send();
        await Task.WhenAny(answer, Task.Delay(700));
        await transaction.CommitAsync();
        return await answer;
    });

    private static async Task<List<HttpStatusCode>> AtOnceAsync(int count, Func<int, Task<HttpResponseMessage>> send)
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, count).Select(send));
        var statuses = responses.Select(response => response.StatusCode).ToList();
        foreach (var response in responses)
            response.Dispose();
        return statuses;
    }

    private static object Entry(string kind) => kind == "maintenance"
        ? new CreateWartungRequest(new DateTime(2026, 1, 1), null, null, "Testwerkstatt", null)
        : new CreateSchadenRequest("Testschaden", new DateTime(2026, 1, 1), null, "Offen");

    private Task<int> AddVehicleAsync() => api.WithDbAsync(async db =>
    {
        var vehicle = new Fahrzeug
        {
            InitiativeId = api.Data.InitiativeA,
            Kennzeichen = "T-TT 1",
            Bezeichnung = "Testbus",
            Kapazitaet = 8,
            Status = "Einsatzbereit",
            Aktiv = true,
            Betriebsaufnahme = new DateTime(2026, 1, 1)
        };
        db.Fahrzeuge.Add(vehicle);
        await db.SaveChangesAsync();
        return vehicle.Id;
    });

    private Task<int> AddEntryAsync(string kind, int vehicleId) => api.WithDbAsync(async db =>
    {
        if (kind == "maintenance")
        {
            var maintenance = new Wartungen { FahrzeugId = vehicleId, InitiativeId = api.Data.InitiativeA, Ort = "Testwerkstatt", LetzterTermin = new DateTime(2026, 1, 1) };
            db.Wartungen.Add(maintenance);
            await db.SaveChangesAsync();
            return maintenance.Id;
        }

        var damage = new Schaden { FahrzeugId = vehicleId, InitiativeId = api.Data.InitiativeA, Beschreibung = "Testschaden", Status = "Offen", Enstanden_Am = new DateTime(2026, 1, 1) };
        db.Schaeden.Add(damage);
        await db.SaveChangesAsync();
        return damage.Id;
    });
}
