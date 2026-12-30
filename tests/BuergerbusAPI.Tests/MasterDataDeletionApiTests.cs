using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>Vehicles and regular passengers that are deleted although rides are still planned with them.</summary>
[Trait("Bereich", "Stammdaten")]
[Trait("Anforderung", "F13")]
public sealed class MasterDataDeletionApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    [MariaDbTheory]
    [InlineData("vehicle", "Das Fahrzeug ist noch für", "kein Fahrzeug mehr")]
    [InlineData("passenger", "Der Fahrgast ist noch für", "„Gelöschter Fahrgast“ ohne Adressen und Telefonnummern")]
    public async Task PlannedRidesAreNamedBeforeTheDeletion(string what, string reason, string consequence)
    {
        var (vehicle, passenger) = (await AddVehicleAsync(8), await AddRegularPassengerAsync("Anna", "Testgast"));
        var now = RideTimes.LocalNow();
        await PlanFormerRidesAsync(vehicle, passenger);
        // Without an end the ride is still on its way.
        var running = await PlanAsync(vehicle, passenger, now.AddMinutes(-5), withEnd: false);
        var draft = await PlanAsync(vehicle, passenger, NextStart(), "Gespeichert");
        var planned = await PlanAsync(vehicle, passenger, NextStart());

        var (detail, rides) = await ReadQuestionAsync(await DeleteAsync(what, vehicle, passenger));

        Assert.StartsWith($"{reason} 3 Fahrten eingeplant. ", detail);
        Assert.Contains(consequence, detail);
        Assert.Equal(3, rides);
        AssertSame(planned, await ReadRideAsync(planned.Id));

        foreach (var ride in new[] { running, draft })
            await ApiAssert.StatusAsync(HttpStatusCode.OK, await DeleteAsync(ride.Id));
        Assert.StartsWith($"{reason} 1 Fahrt eingeplant. ", (await ReadQuestionAsync(await DeleteAsync(what, vehicle, passenger))).Detail);

        await DeletedAsync(what, await DeleteAsync(what, vehicle, passenger, "?confirmPlannedRides=true"));
        var after = await ReadRideAsync(planned.Id);
        Assert.Equal(what == "vehicle" ? (null, "Anna") : (vehicle, "Gelöschter"), (after.FahrzeugId, after.Teilnehmer[0].Vorname));
    }

    [MariaDbTheory]
    [InlineData("vehicle")]
    [InlineData("passenger")]
    public async Task RidesThatAreOverCompletedOrCancelledAreNoQuestion(string what)
    {
        var (vehicle, passenger) = (await AddVehicleAsync(8), await AddRegularPassengerAsync("Anna", "Testgast"));
        await PlanFormerRidesAsync(vehicle, passenger);

        await DeletedAsync(what, await DeleteAsync(what, vehicle, passenger));
    }

    // Another page still lists them. The rides stay with them, but there is nothing left that could be lost.
    [MariaDbFact]
    public async Task APassengerWhoIsAlreadyDeletedIsNoQuestionAnyMore()
    {
        var (vehicle, passenger) = (await AddVehicleAsync(8), await AddRegularPassengerAsync("Anna", "Testgast"));
        await PlanAsync(vehicle, passenger, NextStart());
        await DeletedAsync("passenger", await DeleteAsync("passenger", vehicle, passenger, "?confirmPlannedRides=true"));

        await DeletedAsync("passenger", await DeleteAsync("passenger", vehicle, passenger));
    }

    // They are to be fetched after all, and the disposition has entered in the ride where from and where to.
    [MariaDbFact]
    public async Task WhatWasEnteredInTheRideAfterTheDeletionStays()
    {
        var (vehicle, passenger) = (await AddVehicleAsync(8), await AddRegularPassengerAsync("Anna", "Testgast"));
        var ride = await PlanAsync(vehicle, passenger, NextStart());
        await DeletedAsync("passenger", await DeleteAsync("passenger", vehicle, passenger, "?confirmPlannedRides=true"));
        var edit = Edit(await ReadRideAsync(ride.Id));
        var entered = await SaveAsync(edit with { Teilnehmer = [edit.Teilnehmer[0] with { Abholadresse = "Neue Abholstelle", Zieladresse = "Neues Ziel", Hinweise = "Neuer Hinweis" }] }, ride.Id);

        await DeletedAsync("passenger", await DeleteAsync("passenger", vehicle, passenger));

        AssertSame(entered, await ReadRideAsync(ride.Id));
    }

    // Whoever rents the vehicle is not told, so the disposition has to know about it.
    [MariaDbFact]
    [Trait("Anforderung", "F16")]
    public async Task RentalsOfTheVehicleAreNamedOnTheirOwn()
    {
        var vehicle = await AddVehicleAsync(8);
        var start = RideTimes.LocalNow().Date.AddDays(-2).AddHours(9);
        // It lasts until today.
        await SaveAsync(Request(start) with { Fahrt = Request(start).Fahrt with { Fahrttyp = "Vermietung", DatumBis = start.Date.AddDays(2), Endzeit = null, FahrzeugId = vehicle } });

        var (detail, rides) = await ReadQuestionAsync(await DeleteAsync("vehicle", vehicle, 0));
        Assert.StartsWith("Das Fahrzeug ist noch für 1 Vermietung eingeplant. ", detail);
        Assert.Contains("Mieter bekommen keine Mail", detail);
        Assert.Equal(1, rides);

        await PlanAsync(vehicle, await AddRegularPassengerAsync(), NextStart());
        await PlanAsync(vehicle, await AddRegularPassengerAsync(), NextStart());
        Assert.StartsWith("Das Fahrzeug ist noch für 2 Fahrten und 1 Vermietung eingeplant. ", (await ReadQuestionAsync(await DeleteAsync("vehicle", vehicle, 0))).Detail);
    }

    [MariaDbTheory]
    [InlineData("vehicle")]
    [InlineData("passenger")]
    public async Task ARidePlannedAtThisMomentCounts(string what)
    {
        var (vehicle, passenger) = (await AddVehicleAsync(8), await AddRegularPassengerAsync("Anna", "Testgast"));
        var ride = await CreateRideAsync(Passenger("Anna"));
        var path = what == "vehicle" ? $"/api/v1/vehicles/{vehicle}" : $"/api/v1/passengers/{passenger}";

        Assert.Equal([HttpStatusCode.Conflict], await DuringAsync(
            async db =>
            {
                if (what == "vehicle")
                {
                    await RideOccupancyService.LockVehicleAsync(db, vehicle);
                    await db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(set => set.SetProperty(item => item.FahrzeugId, vehicle));
                }
                else
                {
                    await db.Database.ExecuteSqlAsync($"SELECT Id FROM Fahrgaeste WHERE Id = {passenger} FOR UPDATE");
                    await db.FahrtTeilnehmer.Where(item => item.FahrtId == ride.Id).ExecuteUpdateAsync(set => set.SetProperty(item => item.FahrgastId, passenger));
                }
            },
            admin => [admin.DeleteAsync(path)]));

        var after = await ReadRideAsync(ride.Id);
        Assert.Equal("Anna", after.Teilnehmer[0].Vorname);
        Assert.Equal(what == "vehicle" ? vehicle : passenger, what == "vehicle" ? after.FahrzeugId : after.Teilnehmer[0].FahrgastId);
    }

    private async Task PlanFormerRidesAsync(int vehicle, int passenger)
    {
        await PlanAsync(vehicle, passenger, RideTimes.LocalNow().Date.AddDays(-3).AddHours(9));
        var cancelled = await PlanAsync(vehicle, passenger, NextStart());
        await api.WithDbAsync(db => db.Fahrten.Where(ride => ride.Id == cancelled.Id).ExecuteUpdateAsync(set => set.SetProperty(ride => ride.Status, "Storniert")));
        await CheckOffAsync((await PlanAsync(vehicle, passenger, NextStart())).Teilnehmer[0].Id);
    }

    private async Task<FahrtenDto> PlanAsync(int vehicle, int passenger, DateTime start, string status = "Offen", bool withEnd = true)
    {
        var request = Request(start, Passenger("Anna") with { FahrgastId = passenger });
        return await SaveAsync(request with { Fahrt = request.Fahrt with { Status = status, FahrzeugId = vehicle, Endzeit = withEnd ? request.Fahrt.Endzeit : null } });
    }

    private async Task<FahrtenDto> SaveAsync(CreateFahrtRequest request)
        => await ReadRideAsync((await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides?confirmOverlaps=true", request))).Id);

    private async Task<HttpResponseMessage> DeleteAsync(string what, int vehicle, int passenger, string query = "")
        => await (await DispatcherAsync()).DeleteAsync((what == "vehicle" ? $"/api/v1/vehicles/{vehicle}" : $"/api/v1/passengers/{passenger}") + query);

    private static async Task DeletedAsync(string what, HttpResponseMessage response)
    {
        using (response)
            await ApiAssert.StatusAsync(what == "vehicle" ? HttpStatusCode.NoContent : HttpStatusCode.OK, response);
    }

    private static async Task<(string Detail, int Rides)> ReadQuestionAsync(HttpResponseMessage response)
    {
        using (response)
        {
            await ApiAssert.StatusAsync(HttpStatusCode.Conflict, response);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("Noch eingeplant", body.RootElement.GetProperty("title").GetString());
            return (body.RootElement.GetProperty("detail").GetString()!, body.RootElement.GetProperty("geplanteFahrten").GetInt32());
        }
    }
}
