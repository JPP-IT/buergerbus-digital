using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>Rides whose driver cannot drive anymore. They keep the driver, see docs/driver-role-coupling.md.</summary>
[Trait("Bereich", "Fahrten")]
[Trait("Anforderung", "F18")]
public sealed class RideInactiveDriverApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    private const string Flag = "fahrerNichtMehrVerfuegbar";

    [MariaDbTheory]
    [InlineData("blocked")]
    [InlineData("without role")]
    [InlineData("moved")]
    public async Task ThePlannersSeeThatTheDriverCannotDriveAnymore(string how)
    {
        var (user, driver) = await AddDriverAsync();
        var (ride, another) = (await PlanAsync(NextStart(), driver), await PlanAsync(NextStart(), api.Data.DriverIds[TestAccounts.FahrerA.Key]));
        Assert.False((await ReadAsync(TestAccounts.DisponentA, ride)).GetProperty(Flag).GetBoolean());

        await StopAsync(user, how);

        foreach (var account in new[] { TestAccounts.DisponentA, TestAccounts.AdminA })
        {
            var seen = await ReadAsync(account, ride);
            Assert.True(seen.GetProperty(Flag).GetBoolean());
            // The assignment stays.
            Assert.Equal((driver, true, "Zugewiesen"), (seen.GetProperty("fahrerId").GetInt32(), seen.GetProperty("fahrerEingetragen").GetBoolean(), seen.GetProperty("status").GetString()));
            Assert.False((await ReadAsync(account, another)).GetProperty(Flag).GetBoolean());
        }
    }

    // The rides of others tell drivers only whether somebody drives.
    [MariaDbFact]
    [Trait("Anforderung", "F14")]
    public async Task DriversAreNotTold()
    {
        var (user, driver) = await AddDriverAsync();
        var ride = await PlanAsync(NextStart(), driver);
        await StopAsync(user, "blocked");

        var seen = await ReadAsync(TestAccounts.FahrerA, ride);

        Assert.Equal((false, true, "Zugewiesen"), (seen.GetProperty(Flag).GetBoolean(), seen.GetProperty("fahrerEingetragen").GetBoolean(), seen.GetProperty("status").GetString()));
        await ApiAssert.StatusAsync(HttpStatusCode.Forbidden, await (await api.ClientAsync(TestAccounts.GastA)).GetAsync($"/api/v1/rides/{ride.Id}"));
    }

    // Nobody has to be looked for anymore.
    [MariaDbFact]
    public async Task RidesThatAreOverCompletedOrCancelledAreNotMarked()
    {
        var (user, driver) = await AddDriverAsync();
        var (over, completed, cancelled) = (await PlanAsync(RideTimes.LocalNow().Date.AddDays(-3).AddHours(9), driver), await PlanAsync(NextStart(), driver), await PlanAsync(NextStart(), driver));
        await CheckOffAsync(completed.Teilnehmer[0].Id);
        await api.WithDbAsync(db => db.Fahrten.Where(ride => ride.Id == cancelled.Id).ExecuteUpdateAsync(set => set.SetProperty(ride => ride.Status, "Storniert")));
        await StopAsync(user, "blocked");

        foreach (var ride in new[] { over, completed, cancelled })
            Assert.False((await ReadAsync(TestAccounts.DisponentA, ride)).GetProperty(Flag).GetBoolean());
    }

    private async Task<FahrtenDto> PlanAsync(DateTime start, int driver)
    {
        var request = Request(start, Passenger("Anna"));
        request = request with { Fahrt = request.Fahrt with { FahrerId = driver, FahrzeugId = await AddVehicleAsync(8) } };
        return await ReadRideAsync((await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides?confirmOverlaps=true", request))).Id);
    }

    private async Task StopAsync(int user, string how)
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        if (how == "blocked")
        {
            var profile = (await admin.GetFromJsonAsync<JsonObject>($"/api/v1/users/{user}"))!;
            profile["aktiv"] = false;
            await ApiAssert.StatusAsync(HttpStatusCode.OK, await admin.PutAsJsonAsync($"/api/v1/users/{user}", profile));
        }
        else if (how == "without role")
        {
            await ApiAssert.StatusAsync(HttpStatusCode.OK, await admin.PutAsJsonAsync($"/api/v1/users/{user}/roles", new { roles = new[] { AuthUtils.GastRole }, activeRole = AuthUtils.GastRole }));
        }
        else
        {
            // From before drivers with planned rides had to stay.
            await api.WithDbAsync(db => db.Benutzer.Where(item => item.Id == user).ExecuteUpdateAsync(set => set.SetProperty(item => item.InitiativeId, api.Data.InitiativeB)));
        }
    }

    // As the calendar loads it, which is the same as the ride on its own.
    private async Task<JsonElement> ReadAsync(TestAccount account, FahrtenDto ride)
    {
        var client = await api.ClientAsync(account);
        var single = await client.GetFromJsonAsync<JsonElement>($"/api/v1/rides/{ride.Id}");
        var listed = (await client.GetFromJsonAsync<JsonElement>($"/api/v1/rides?from={ride.Datum:yyyy-MM-dd}&to={ride.Datum:yyyy-MM-dd}"))
            .EnumerateArray().Single(item => item.GetProperty("id").GetInt32() == ride.Id);
        Assert.Equal(single.GetRawText(), listed.GetRawText());
        return listed;
    }
}
