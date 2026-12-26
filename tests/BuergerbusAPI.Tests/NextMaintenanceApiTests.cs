using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Tests.Seed;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>The date "Nächste Wartung" in the list of the vehicles.</summary>
[Trait("Bereich", "Fahrzeuge")]
[Trait("Anforderung", "F20")]
public sealed class NextMaintenanceApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private static readonly DateTime Done = new(2026, 3, 1);

    [MariaDbFact]
    public async Task AMaintenanceThatHasBeenDoneAgainIsNotDueAnyMore()
    {
        await AssertNextAsync(Done.AddYears(1), (Done.AddYears(-1), Done, "Hauptuntersuchung"), (Done, Done.AddYears(1), "Hauptuntersuchung"));
        await AssertNextAsync(Done.AddYears(1), (Done.AddYears(-1), Done, null), (Done, Done.AddYears(1), null));
        // Done again without saying when it is due next.
        await AssertNextAsync(null, (Done.AddYears(-1), Done, "Ölwechsel"), (Done, null, "Ölwechsel"));
    }

    // An oil change says nothing about the inspection, and what is only planned has not been done.
    [MariaDbFact]
    public async Task AnotherOrAPlannedMaintenanceLeavesTheDateAsItIs()
    {
        await AssertNextAsync(Done, (Done.AddYears(-1), Done, "Hauptuntersuchung"), (Done.AddDays(-9), Done.AddYears(1), "Ölwechsel"));
        await AssertNextAsync(Done, (Done.AddYears(-1), Done, "Hauptuntersuchung"), (new DateTime(2090, 1, 1), null, "Hauptuntersuchung"));
        await AssertNextAsync(Done, (Done.AddYears(-1), Done, "Hauptuntersuchung"));
        // Without a reason nobody knows whether it was the same one, unless the date had come.
        await AssertNextAsync(Done, (Done.AddYears(-1), Done, null), (Done.AddMonths(-9), null, null));
    }

    private async Task AssertNextAsync(DateTime? next, params (DateTime Last, DateTime? Next, string? Reason)[] entries)
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        using var added = await dispatcher.PostAsJsonAsync("/api/v1/vehicles", new
        {
            kennzeichen = $"XX-{Guid.NewGuid():N}"[..12], bezeichnung = "Testbus", kapazitaet = 8, kilometerstand = 1000,
            betriebsaufnahme = "2024-01-01", status = "Einsatzbereit", initiativeId = api.Data.InitiativeA
        });
        await ApiAssert.StatusAsync(HttpStatusCode.Created, added);
        var id = (await added.Content.ReadFromJsonAsync<FahrzeugDto>())!.Id;
        await api.WithDbAsync(async db =>
        {
            db.Wartungen.AddRange(entries.Select(entry => new Wartungen
            {
                FahrzeugId = id, InitiativeId = api.Data.InitiativeA, LetzterTermin = entry.Last, NaechsterTermin = entry.Next,
                Grund = entry.Reason, Ort = "Testwerkstatt"
            }));
            return await db.SaveChangesAsync();
        });

        var vehicle = (await dispatcher.GetFromJsonAsync<FahrzeugDto[]>("/api/v1/vehicles"))!.Single(item => item.Id == id);
        Assert.Equal(next, vehicle.NaechsteWartung);
        // The answer after saving the vehicle replaces the line of the list.
        using var saved = await dispatcher.PutAsJsonAsync($"/api/v1/vehicles/{id}", vehicle);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        Assert.Equal(next, (await saved.Content.ReadFromJsonAsync<FahrzeugDto>())!.NaechsteWartung);
    }
}
