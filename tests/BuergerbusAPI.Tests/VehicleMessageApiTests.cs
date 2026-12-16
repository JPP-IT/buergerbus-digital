using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Tests.Seed;
using Xunit;

namespace BuergerbusAPI.Tests;

// The vehicle pages show these messages to the user as they are, so they must be
// spelled with real umlauts and not with "ue", "ae" or "oe".
[Trait("Bereich", "Fahrzeuge")]
[Trait("Anforderung", "F20")]
public sealed class VehicleMessageApiTests(SeededApiFixture fixture) : IClassFixture<SeededApiFixture>
{
    [MariaDbFact]
    public async Task CapacityOutOfRangeIsExplainedWithUmlaut()
    {
        var dispatcher = await fixture.ClientAsync(TestAccounts.DisponentA);

        using var response = await dispatcher.PostAsJsonAsync("/api/v1/vehicles", Vehicle(fixture.Data.InitiativeA) with { Kapazitaet = 9 });

        await AssertMessageAsync("Kapazität muss zwischen 1 und 8 liegen.", response);
    }

    [MariaDbFact]
    public async Task UnknownInitiativeIsExplainedWithUmlaut()
    {
        var admin = await fixture.ClientAsync(TestAccounts.AdminA);
        var vehicleId = await AddVehicleAsync();
        var unknownInitiative = int.MaxValue;

        using var created = await admin.PostAsJsonAsync("/api/v1/vehicles", Vehicle(unknownInitiative));
        await AssertMessageAsync("Initiative ist ungültig.", created);

        var request = Vehicle(unknownInitiative);
        using var updated = await admin.PutAsJsonAsync($"/api/v1/vehicles/{vehicleId}", new UpdateFahrzeugRequest(
            request.Kennzeichen, request.Bezeichnung, request.Kapazitaet, request.Kilometerstand,
            request.Betriebsaufnahme, unknownInitiative, null, "Einsatzbereit"));
        await AssertMessageAsync("Initiative ist ungültig.", updated);
    }

    [MariaDbFact]
    public async Task UnknownDamageStatusIsExplainedWithUmlaut()
    {
        var dispatcher = await fixture.ClientAsync(TestAccounts.DisponentA);
        var vehicleId = await AddVehicleAsync();

        using var response = await dispatcher.PostAsJsonAsync($"/api/v1/vehicles/{vehicleId}/damages",
            new CreateSchadenRequest("Kratzer an der Tür", new DateTime(2026, 12, 1), null, "Irgendwas"));

        await AssertMessageAsync("Ungültiger Schadenstatus.", response);
    }

    private static CreateFahrzeugRequest Vehicle(int initiativeId) => new(
        $"F20-{Guid.NewGuid():N}"[..12], "F20-Testbus", 4, 1000, new DateTime(2026, 1, 1), initiativeId, null, null);

    private Task<int> AddVehicleAsync() => fixture.WithDbAsync(async db =>
    {
        var vehicle = new Fahrzeug
        {
            InitiativeId = fixture.Data.InitiativeA,
            Kennzeichen = $"F20-{Guid.NewGuid():N}"[..12],
            Bezeichnung = "F20-Testbus",
            Kapazitaet = 4,
            Status = "Einsatzbereit",
            Aktiv = true,
            Betriebsaufnahme = new DateTime(2026, 1, 1)
        };
        db.Fahrzeuge.Add(vehicle);
        await db.SaveChangesAsync();
        return vehicle.Id;
    });

    // The endpoints answer with a JSON string, so it is read as one and compared in full.
    private static async Task AssertMessageAsync(string expected, HttpResponseMessage response)
    {
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.Equal(expected, await response.Content.ReadFromJsonAsync<string>());
    }
}
