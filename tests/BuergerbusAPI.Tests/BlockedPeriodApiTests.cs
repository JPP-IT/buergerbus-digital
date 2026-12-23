using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// F19: a vehicle that is not available for a while. Planning is told about it and decides, like for an overlap (F09).
// Who may call which endpoint is in EndpointRulesApiTests.
[Trait("Anforderung", "F19")]
public sealed class BlockedPeriodApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    private const string Blocks = "/api/v1/blocked-periods";
    private const string VehicleBlocked = "Das ausgewählte Fahrzeug ist in diesem Zeitraum gesperrt.";
    private const string RidesPlanned = "In diesem Zeitraum ist das Fahrzeug schon eingeplant.";
    private const string Reason = "Testwerkstatt Bremsen";

    // Without an end of its own the ride takes the default hour after the pickup.
    private async Task<HttpResponseMessage> PostRideAsync(int vehicleId, DateTime departure, bool confirm = false, string status = "Offen", string title = "Testfahrt")
        => await (await DispatcherAsync()).PostAsJsonAsync(Confirmed("/api/v1/rides", confirm), new CreateFahrtRequest(
            new FahrtMetaDto(title, departure.Date, null, "Testziel", "standard", departure, null, null, status, null, vehicleId, null),
            [Passenger("Ada") with { Startzeit = departure }]));

    private async Task<FahrtenDto> PlanAsync(int vehicleId, DateTime departure, bool confirm = false, string status = "Offen", string title = "Testfahrt")
        => await ReadAnswerAsync(await PostRideAsync(vehicleId, departure, confirm, status, title));

    private async Task<HttpResponseMessage> PostBlockAsync(int vehicleId, DateTime from, DateTime to, bool confirm = false, string? reason = Reason)
        => await (await DispatcherAsync()).PostAsJsonAsync(Confirmed($"/api/v1/vehicles/{vehicleId}/blocked-periods", confirm), new SperrzeitRequest(from, to, reason));

    private async Task<HttpResponseMessage> PutBlockAsync(int id, DateTime from, DateTime to, bool confirm = false, string? reason = Reason)
        => await (await DispatcherAsync()).PutAsJsonAsync(Confirmed($"{Blocks}/{id}", confirm), new SperrzeitRequest(from, to, reason));

    private async Task<SperrzeitDto> BlockAsync(int vehicleId, DateTime from, DateTime to, bool confirm = false)
        => await ReadBlockAsync(HttpStatusCode.Created, await PostBlockAsync(vehicleId, from, to, confirm));

    private static async Task<SperrzeitDto> ReadBlockAsync(HttpStatusCode status, HttpResponseMessage response)
    {
        using (response)
        {
            await ApiAssert.StatusAsync(status, response);
            return (await response.Content.ReadFromJsonAsync<SperrzeitDto>())!;
        }
    }

    private async Task<List<SperrzeitDto>> ListAsync(int vehicleId, TestAccount? account = null)
        => [.. (await (await api.ClientAsync(account ?? TestAccounts.DisponentA)).GetFromJsonAsync<List<SperrzeitDto>>(Blocks))!.Where(item => item.FahrzeugId == vehicleId)];

    private static string Confirmed(string path, bool confirm) => confirm ? $"{path}?confirmOverlaps=true" : path;

    [MariaDbFact]
    public async Task ABlockedPeriodCanBeEnteredChangedAndDeleted()
    {
        var vehicle = await AddVehicleAsync(8);
        var day = NextStart().Date;

        var created = await ReadBlockAsync(HttpStatusCode.Created, await PostBlockAsync(vehicle, day, day.AddDays(3), reason: $"  {Reason} "));

        Assert.Equal(new SperrzeitDto(created.Id, vehicle, day, day.AddDays(3), Reason), created);
        Assert.Equal([created], await ListAsync(vehicle));

        var changed = await ReadBlockAsync(HttpStatusCode.OK, await PutBlockAsync(created.Id, day.AddHours(8), day.AddDays(1), reason: "Testprüfung"));
        Assert.Equal(created with { Von = day.AddHours(8), Bis = day.AddDays(1), Grund = "Testprüfung" }, changed);
        Assert.Equal([changed], await ListAsync(vehicle));

        using (var deleted = await (await DispatcherAsync()).DeleteAsync($"{Blocks}/{created.Id}"))
            await ApiAssert.StatusAsync(HttpStatusCode.NoContent, deleted);
        Assert.Empty(await ListAsync(vehicle));
        using (var again = await (await DispatcherAsync()).DeleteAsync($"{Blocks}/{created.Id}"))
            await ApiAssert.StatusAsync(HttpStatusCode.NotFound, again);

        // The log names the times, but not the reason, which is free text.
        var log = await api.WithDbAsync(db => db.AuditLogs.AsNoTracking()
            .Where(entry => entry.EntityType == "BlockedPeriod" && entry.EntityId == $"{created.Id}").OrderBy(entry => entry.Id).ToListAsync());
        Assert.Equal(["Created", "Updated", "Deleted"], log.Select(entry => entry.Action));
        Assert.All(log, entry => Assert.DoesNotContain("Test", entry.MetadataJson));
        Assert.Contains($"\"from\":\"{day:yyyy-MM-dd} 08:00\"", log[1].MetadataJson);
    }

    [MariaDbFact]
    public async Task IncompleteEntriesAreRefused()
    {
        var vehicle = await AddVehicleAsync(8);
        var day = NextStart().Date;
        var block = await BlockAsync(vehicle, day, day.AddDays(1));

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "warum das Fahrzeug gesperrt ist", await PostBlockAsync(vehicle, day.AddDays(1), day.AddDays(2), reason: " "));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Das Ende muss nach dem Beginn liegen.", await PutBlockAsync(block.Id, day, day));

        Assert.Equal([block], await ListAsync(vehicle));
    }

    [MariaDbFact]
    public async Task ADoubleClickEntersItOnce()
    {
        var vehicle = await AddVehicleAsync(8);
        var day = NextStart().Date;

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict],
            await TogetherAsync(PostBlockAsync(vehicle, day, day.AddDays(1)), PostBlockAsync(vehicle, day, day.AddDays(1))));

        Assert.Single(await ListAsync(vehicle));
        // Another period may lie over it, also for another reason, and be changed into anything but the same one.
        var other = await BlockAsync(vehicle, day.AddHours(8), day.AddDays(2));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "schon eingetragen", await PutBlockAsync(other.Id, day, day.AddDays(1)));
        await BlockAsync(await AddVehicleAsync(8), day, day.AddDays(1));
    }

    [MariaDbFact]
    public async Task ARideWithABlockedVehicleIsSavedOnlyWhenConfirmed()
    {
        var (vehicle, other) = (await AddVehicleAsync(8), await AddVehicleAsync(8));
        var start = NextStart();
        await BlockAsync(vehicle, start.AddMinutes(30), start.AddHours(8));

        var overlap = Assert.Single(await ReadOverlapsAsync(await PostRideAsync(vehicle, start), VehicleBlocked));

        Assert.Equal(new RideOverlapDto("Sperrzeit", $"Das Fahrzeug ist am {start:dd.MM.yyyy} von 09:30 bis 17:00 Uhr gesperrt: {Reason}",
            null, start.AddMinutes(30), start.AddHours(8)), overlap);
        Assert.Equal(0, await api.WithDbAsync(db => db.Fahrten.CountAsync(ride => ride.FahrzeugId == vehicle)));
        var saved = await PlanAsync(vehicle, start, confirm: true);
        // Saved again without a change of time or vehicle, the ride asks no more.
        await SaveAsync(Edit(saved) with { Fahrt = Edit(saved).Fahrt with { Bemerkung = "Geändert" } }, saved.Id);

        // Up to the minute, a draft and another vehicle do not ask.
        await PlanAsync(vehicle, start.AddMinutes(-90));
        await PlanAsync(vehicle, start.AddHours(8));
        await PlanAsync(vehicle, start.AddHours(2), status: "Gespeichert");
        var elsewhere = await PlanAsync(other, start.AddHours(4));

        // The other way to give a ride a vehicle.
        Assert.Equal("Sperrzeit", Assert.Single(await ReadOverlapsAsync(await AssignAsync(elsewhere.Id, $"vehicle/{vehicle}"), VehicleBlocked)).Art);
        using var assigned = await AssignAsync(elsewhere.Id, $"vehicle/{vehicle}?confirmOverlaps=true");
        await ApiAssert.StatusAsync(HttpStatusCode.OK, assigned);
    }

    [MariaDbFact]
    public async Task ASeriesNamesTheDaysItsVehicleIsBlocked()
    {
        var vehicle = await AddVehicleAsync(8);
        // Far away from the single rides, which follow each other day by day.
        var start = NextStart().AddYears(30);
        await BlockAsync(vehicle, start.Date.AddDays(1), start.Date.AddDays(3));
        var ride = new FahrtMetaDto("Testserie", start.Date, null, "Testziel", "standard", start, null, null, "Offen", null, vehicle, null);

        var overlaps = await ReadOverlapsAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/ride-series",
            new CreateFahrtSerieRequest(ride, [Passenger("Ada") with { Startzeit = start }], new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 4))));

        Assert.All(overlaps, overlap => Assert.Equal("Sperrzeit", overlap.Art));
        Assert.Equal([start.Date.AddDays(1), start.Date.AddDays(2)], overlaps.Select(overlap => overlap.Termin!.Value.Date));
    }

    [MariaDbFact]
    public async Task BlockingAVehicleNamesTheRidesPlannedWithIt()
    {
        var vehicle = await AddVehicleAsync(8);
        var start = NextStart();
        var day = start.Date;
        var ride = await PlanAsync(vehicle, start, title: "Testfahrt Einkauf");
        // None of these needs the vehicle on this day.
        await PlanAsync(vehicle, start.AddHours(2), status: "Gespeichert");
        var cancelled = await PlanAsync(vehicle, start.AddHours(4));
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == cancelled.Id).ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, "Storniert")));
        await PlanAsync(await AddVehicleAsync(8), start);

        var overlap = Assert.Single(await ReadOverlapsAsync(await PostBlockAsync(vehicle, day, day.AddDays(1)), RidesPlanned));

        Assert.Equal(new RideOverlapDto("Fahrzeug", $"Fahrt „Testfahrt Einkauf“ am {start:dd.MM.yyyy} von 09:00 bis 10:00 Uhr", ride.Id, start, start.AddHours(1)), overlap);
        Assert.Empty(await ListAsync(vehicle));

        // The ride stays as it is.
        var before = await ReadRideAsync(ride.Id);
        var block = await BlockAsync(vehicle, day, day.AddDays(1), confirm: true);
        AssertSame(before, await ReadRideAsync(ride.Id));

        // Another reason does not ask again, another period does as long as the ride lies in it.
        await ReadBlockAsync(HttpStatusCode.OK, await PutBlockAsync(block.Id, day, day.AddDays(1), reason: "Testprüfung"));
        Assert.Equal([ride.Id], (await ReadOverlapsAsync(await PutBlockAsync(block.Id, day, day.AddDays(2)), RidesPlanned)).Select(item => item.FahrtId));
        Assert.Equal(day.AddDays(1), Assert.Single(await ListAsync(vehicle)).Bis);
        await ReadBlockAsync(HttpStatusCode.OK, await PutBlockAsync(block.Id, start.AddHours(1), day.AddDays(2)));
    }

    [MariaDbFact]
    public async Task ARideThatIsOverDoesNotMatter()
    {
        var vehicle = await AddVehicleAsync(8);
        var today = RideTimes.LocalNow().Date;
        await PlanAsync(vehicle, today.AddDays(-5).AddHours(9));

        await BlockAsync(vehicle, today.AddDays(-7), today.AddDays(7));
    }

    [MariaDbFact]
    public async Task OnlyPlanningSeesTheReason()
    {
        var vehicle = await AddVehicleAsync(8);
        // Rental requests are only possible for the next two years.
        var day = RideTimes.LocalNow().Date.AddDays(90);
        var guest = await api.ClientAsync(TestAccounts.GastA);
        var request = new CreateMietanfrageRequest(vehicle, day.AddHours(9), day.AddHours(17), "Testzweck", 5, "Testmieter", null, "0000 000000", null);
        // Asked for before the vehicle is blocked.
        using var early = await guest.PostAsJsonAsync("/api/v1/rental-requests", request);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, early);
        var asked = (await early.Content.ReadFromJsonAsync<MietanfrageDto>())!;
        var block = await BlockAsync(vehicle, day, day.AddDays(1));

        // A guest sees the vehicle as taken, as during a ride.
        Assert.Contains(new FahrzeugBelegungDto(vehicle, day, day.AddDays(1)), (await guest.GetFromJsonAsync<List<FahrzeugBelegungDto>>("/api/v1/vehicles/occupancy"))!);
        using var refused = await guest.PostAsJsonAsync("/api/v1/rental-requests", request with { Bis = day.AddHours(12) });
        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, refused);
        var answer = await refused.Content.ReadFromJsonAsync<string>();
        Assert.Equal($"Das Fahrzeug ist in dieser Zeit schon belegt: am {day:dd.MM.yyyy}. Bitte wähle eine andere Zeit oder ein anderes Fahrzeug.", answer);

        Assert.Equal([block with { Grund = null }], await ListAsync(vehicle, TestAccounts.FahrerA));

        // The disposition is asked before it accepts the request.
        var disposition = await DispatcherAsync();
        Assert.Contains(Reason, Assert.Single(await ReadOverlapsAsync(await disposition.PostAsJsonAsync($"/api/v1/rental-requests/{asked.Id}/accept", new { }), VehicleBlocked)).Hinweis);
        using var accepted = await disposition.PostAsJsonAsync($"/api/v1/rental-requests/{asked.Id}/accept?confirmOverlaps=true", new { });
        await ApiAssert.StatusAsync(HttpStatusCode.OK, accepted);
        Assert.StartsWith("Vermietung „Testmieter“ am", Assert.Single(await ReadOverlapsAsync(await PutBlockAsync(block.Id, day, day.AddDays(2)))).Hinweis);
    }

    [MariaDbFact]
    public async Task ItGoesWithItsVehicle()
    {
        var vehicle = await AddVehicleAsync(8);
        var day = NextStart().Date;
        await BlockAsync(vehicle, day, day.AddDays(1));

        using var deleted = await (await DispatcherAsync()).DeleteAsync($"/api/v1/vehicles/{vehicle}");

        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, deleted);
        Assert.Empty(await ListAsync(vehicle));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "Fahrzeug wurde nicht gefunden.", await PostBlockAsync(vehicle, day, day.AddDays(1)));
    }

    [MariaDbFact]
    public async Task ItGoesWithItsInitiative()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var initiative = await api.AddDeletableInitiativeAsync();
        var vehicle = await AddVehicleAsync(8);
        await api.WithDbAsync(db => db.Fahrzeuge.Where(item => item.Id == vehicle).ExecuteUpdateAsync(set => set.SetProperty(item => item.InitiativeId, initiative)));
        using (var response = await admin.PostAsJsonAsync($"/api/v1/vehicles/{vehicle}/blocked-periods", new SperrzeitRequest(new DateTime(2027, 5, 1), new DateTime(2027, 5, 2), Reason)))
            await ApiAssert.StatusAsync(HttpStatusCode.Created, response);

        var preview = await admin.GetFromJsonAsync<InitiativeDeletePreviewDto>($"/api/v1/admin/initiatives/{initiative}/delete-preview");
        using var deleted = await admin.DeleteAsync($"/api/v1/admin/initiatives/{initiative}");

        Assert.Equal(1, preview!.Affected.BlockedPeriods);
        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, deleted);
        Assert.Empty(await ListAsync(vehicle, TestAccounts.AdminA));
    }
}
