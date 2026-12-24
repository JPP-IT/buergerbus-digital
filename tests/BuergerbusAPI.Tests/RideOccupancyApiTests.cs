using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Fahrten")]
[Trait("Anforderung", "F05")]
public sealed class RideOccupancyApiTests(SeededApiFixture fixture) : IClassFixture<SeededApiFixture>
{
    [MariaDbFact]
    public async Task PublishedRideStoresSectionOccupancyAndDispatchNotes()
    {
        var dispatcher = await fixture.ClientAsync(TestAccounts.DisponentA);
        var vehicleId = await AddVehicleAsync(2);
        var start = new DateTime(2030, 7, 18, 9, 0, 0);
        var switchTime = start.AddMinutes(20);
        var lastBoarding = start.AddMinutes(30);
        var secondAlighting = start.AddMinutes(40);
        var end = start.AddHours(1);
        var request = new CreateFahrtRequest(
            RideRequest("Fahrt mit Abschnittsbelegung", start, end, vehicleId),
            [
                Passenger("Ada", start, switchTime) with { HatBegleitperson = true },
                Passenger("Emil", switchTime, secondAlighting),
                Passenger("Rita", lastBoarding, end) with { Hilfsmittel = "Rollator" }
            ]);

        var created = await CreateRideAsync(dispatcher, request);
        var detail = await dispatcher.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{created.Id}");
        Assert.NotNull(detail);
        var occupancy = detail.Belegung;
        Assert.NotNull(occupancy);
        Assert.Equal(2, occupancy.Kapazitaet);
        Assert.Equal(2, occupancy.MaximaleBelegung);
        Assert.Equal(
            [(start, switchTime, 2, 0), (switchTime, lastBoarding, 1, 1),
                (lastBoarding, secondAlighting, 2, 0), (secondAlighting, end, 1, 1)],
            occupancy.Abschnitte.Select(section => (section.Startzeit, section.Endzeit, section.Belegt, section.Frei)));
        Assert.True(Assert.Single(detail.Teilnehmer, participant => participant.Vorname == "Ada").HatBegleitperson);
        Assert.Equal("Rollator", Assert.Single(detail.Teilnehmer, participant => participant.Vorname == "Rita").Hilfsmittel);

        var calendar = await dispatcher.GetFromJsonAsync<FahrtenDto[]>(CalendarPaths.Rides(start));
        Assert.NotNull(calendar);
        var calendarRide = Assert.Single(calendar, ride => ride.Id == created.Id);
        Assert.NotNull(calendarRide.Belegung);
        Assert.Equal(occupancy.Abschnitte, calendarRide.Belegung.Abschnitte);
        Assert.Equal("Rollator", Assert.Single(calendarRide.Teilnehmer, participant => participant.Vorname == "Rita").Hilfsmittel);

        var driver = await fixture.ClientAsync(TestAccounts.FahrerA);
        var driverCalendar = await driver.GetFromJsonAsync<FahrtenDto[]>(CalendarPaths.Rides(start));
        Assert.NotNull(driverCalendar);
        var driverRide = Assert.Single(driverCalendar, ride => ride.Id == created.Id);
        Assert.True(driverRide.NurUebersicht);
        Assert.Empty(driverRide.Teilnehmer);
        Assert.Null(driverRide.Belegung);
        var driverDetail = await driver.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{created.Id}");
        Assert.NotNull(driverDetail);
        Assert.True(driverDetail.NurUebersicht);
        Assert.Empty(driverDetail.Teilnehmer);
        Assert.Null(driverDetail.Belegung);

        var driverId = fixture.Data.DriverIds[TestAccounts.FahrerA.Key];
        using var assigned = await dispatcher.PatchAsync($"/api/v1/rides/{created.Id}/driver/{driverId}", null);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, assigned);
        var assignedRide = await driver.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{created.Id}");
        Assert.NotNull(assignedRide);
        Assert.False(assignedRide.NurUebersicht);
        Assert.NotNull(assignedRide.Belegung);
        Assert.Equal(occupancy.Abschnitte, assignedRide.Belegung.Abschnitte);
        Assert.True(Assert.Single(assignedRide.Teilnehmer, participant => participant.Vorname == "Ada").HatBegleitperson);
        Assert.Equal("Rollator", Assert.Single(assignedRide.Teilnehmer, participant => participant.Vorname == "Rita").Hilfsmittel);

        var guest = await fixture.ClientAsync(TestAccounts.GastA);
        using var guestCalendar = await guest.GetAsync(CalendarPaths.Rides(start));
        await ApiAssert.StatusAsync(HttpStatusCode.Forbidden, guestCalendar);
        using var guestDetail = await guest.GetAsync($"/api/v1/rides/{created.Id}");
        await ApiAssert.StatusAsync(HttpStatusCode.Forbidden, guestDetail);
        var guestOccupancy = await guest.GetFromJsonAsync<JsonElement[]>(CalendarPaths.Occupancy(start));
        Assert.NotNull(guestOccupancy);
        var guestVehicle = Assert.Single(guestOccupancy, item => item.GetProperty("fahrzeugId").GetInt32() == vehicleId);
        Assert.Equal(["fahrzeugId", "von", "bis"], guestVehicle.EnumerateObject().Select(property => property.Name));
        Assert.Equal(start, guestVehicle.GetProperty("von").GetDateTime());
        Assert.Equal(end, guestVehicle.GetProperty("bis").GetDateTime());
    }

    [MariaDbFact]
    public async Task CreateAndUpdateRejectOverbookingAndInvalidTimes()
    {
        var dispatcher = await fixture.ClientAsync(TestAccounts.DisponentA);
        var vehicleId = await AddVehicleAsync(2);
        var start = new DateTime(2030, 7, 19, 9, 0, 0);
        var switchTime = start.AddMinutes(30);
        var end = start.AddHours(1);
        var meta = RideRequest("Fahrt mit voller Belegung", start, end, vehicleId);
        var first = Passenger("Ada", start, switchTime) with { HatBegleitperson = true };
        var second = Passenger("Emil", switchTime, end);
        List<CreateFahrtTeilnehmerDto> overbooked = [first, second with { Startzeit = switchTime.AddMinutes(-1) }];

        using var rejectedCreate = await dispatcher.PostAsJsonAsync("/api/v1/rides",
            new CreateFahrtRequest(meta, overbooked));
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, rejectedCreate);

        var created = await CreateRideAsync(dispatcher, new CreateFahrtRequest(meta, [first, second]));
        var path = $"/api/v1/rides/{created.Id}";

        using var rejectedUpdate = await dispatcher.PutAsJsonAsync(path, new UpdateFahrtRequest(meta, overbooked));
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, rejectedUpdate);

        using var invalidTime = await dispatcher.PutAsJsonAsync(path,
            new UpdateFahrtRequest(meta, [first, second with { Endzeit = second.Startzeit }]));
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, invalidTime);

        var saved = await dispatcher.GetFromJsonAsync<FahrtenDto>(path);
        Assert.NotNull(saved);
        var participant = Assert.Single(saved.Teilnehmer, participant => participant.Vorname == "Emil");
        Assert.Equal(switchTime, Assert.Single(participant.Teilstrecken).Startzeit);
        Assert.Equal(end, Assert.Single(participant.Teilstrecken).Endzeit);

        using var acceptedUpdate = await dispatcher.PutAsJsonAsync(path,
            new UpdateFahrtRequest(meta, [first, second with { HatBegleitperson = true, Hilfsmittel = "Rollstuhl" }]));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, acceptedUpdate);
        var updated = await acceptedUpdate.Content.ReadFromJsonAsync<FahrtenDto>();
        Assert.NotNull(updated);
        var updatedPassenger = Assert.Single(updated.Teilnehmer, participant => participant.Vorname == "Emil");
        Assert.True(updatedPassenger.HatBegleitperson);
        Assert.Equal("Rollstuhl", updatedPassenger.Hilfsmittel);
    }

    [MariaDbFact]
    public async Task VehicleAssignmentRejectsInadequateCapacity()
    {
        var dispatcher = await fixture.ClientAsync(TestAccounts.DisponentA);
        var originalVehicle = await AddVehicleAsync(2);
        var smallVehicle = await AddVehicleAsync(1);
        var largeVehicle = await AddVehicleAsync(3);
        var start = new DateTime(2030, 7, 20, 9, 0, 0);
        var end = start.AddHours(1);
        var request = new CreateFahrtRequest(
            RideRequest("Fahrzeugwechsel mit Begleitperson", start, end, originalVehicle),
            [Passenger("Ada", start, end) with { HatBegleitperson = true }]);
        var created = await CreateRideAsync(dispatcher, request);
        var path = $"/api/v1/rides/{created.Id}";

        using var rejected = await dispatcher.PatchAsync($"{path}/vehicle/{smallVehicle}", null);
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, rejected);
        var unchanged = await dispatcher.GetFromJsonAsync<FahrtenDto>(path);
        Assert.NotNull(unchanged);
        Assert.Equal(originalVehicle, unchanged.FahrzeugId);

        using var accepted = await dispatcher.PatchAsync($"{path}/vehicle/{largeVehicle}", null);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, accepted);
        var reassigned = await dispatcher.GetFromJsonAsync<FahrtenDto>(path);
        Assert.NotNull(reassigned);
        Assert.Equal(largeVehicle, reassigned.FahrzeugId);
        Assert.NotNull(reassigned.Belegung);
        Assert.Equal(1, Assert.Single(reassigned.Belegung.Abschnitte).Frei);
    }

    [MariaDbFact]
    public async Task ReducingVehicleCapacityProtectsAlreadyBookedSections()
    {
        var dispatcher = await fixture.ClientAsync(TestAccounts.DisponentA);
        var vehicleId = await AddVehicleAsync(3);
        var vehicle = await fixture.WithDbAsync(db => db.Fahrzeuge.SingleAsync(vehicle => vehicle.Id == vehicleId));
        var start = DateTime.Today.AddDays(30).AddHours(9);
        var end = start.AddHours(1);
        await CreateRideAsync(dispatcher, new CreateFahrtRequest(
            RideRequest("Fahrt bei reduzierter Kapazität", start, end, vehicleId),
            [Passenger("Ada", start, end) with { HatBegleitperson = true }]));
        var changedVehicle = new UpdateFahrzeugRequest(vehicle.Kennzeichen, vehicle.Bezeichnung, 1,
            vehicle.Kilometerstand, vehicle.Betriebsaufnahme, vehicle.InitiativeId, null, vehicle.Status);
        var path = $"/api/v1/vehicles/{vehicleId}";

        using var rejected = await dispatcher.PutAsJsonAsync(path, changedVehicle);
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, rejected);
        Assert.Equal((byte)3, await fixture.WithDbAsync(db =>
            db.Fahrzeuge.Where(vehicle => vehicle.Id == vehicleId).Select(vehicle => vehicle.Kapazitaet).SingleAsync()));

        using var accepted = await dispatcher.PutAsJsonAsync(path, changedVehicle with { Kapazitaet = 2 });
        await ApiAssert.StatusAsync(HttpStatusCode.OK, accepted);
        var updated = await accepted.Content.ReadFromJsonAsync<FahrzeugDto>();
        Assert.NotNull(updated);
        Assert.Equal((byte)2, updated.Kapazitaet);
    }

    private Task<int> AddVehicleAsync(byte capacity) => fixture.WithDbAsync(async db =>
    {
        var vehicle = new Fahrzeug
        {
            InitiativeId = fixture.Data.InitiativeA,
            Kennzeichen = $"F05-{Guid.NewGuid():N}"[..12],
            Bezeichnung = "F05-Testbus",
            Kapazitaet = capacity,
            Status = "Einsatzbereit",
            Aktiv = true,
            Betriebsaufnahme = new DateTime(2026, 1, 1)
        };
        db.Fahrzeuge.Add(vehicle);
        await db.SaveChangesAsync();
        return vehicle.Id;
    });

    private static FahrtMetaDto RideRequest(string title, DateTime start, DateTime end, int vehicleId)
        => new(title, start.Date, null, "Testziel", "standard", start, end, null, "Offen", null, vehicleId, null);

    private static CreateFahrtTeilnehmerDto Passenger(string name, DateTime start, DateTime end)
        => new(null, name, "Testperson", null, null, false, "Abholort", "Zielort", start, end, null, null);

    private static async Task<FahrtenDto> CreateRideAsync(HttpClient client, CreateFahrtRequest request)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/rides", request);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var ride = await response.Content.ReadFromJsonAsync<FahrtenDto>();
        Assert.NotNull(ride);
        return ride;
    }
}
