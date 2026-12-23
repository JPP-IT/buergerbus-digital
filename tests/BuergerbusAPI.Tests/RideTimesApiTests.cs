using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// Departure, pickup, appointment and drop-off per passenger, the optional end and the way back, as they are
// stored, shown and planned.
[Trait("Anforderung", "F08")]
public sealed class RideTimesApiTests(SeededApiFixture fixture) : IClassFixture<SeededApiFixture>
{
    // The usual duration of the seeded settings.
    private const int UsualDuration = 60;

    [MariaDbFact]
    public async Task ARideWithoutAnEndIsSavedAndPlannedWithTheUsualDuration()
    {
        var dispatcher = await fixture.ClientAsync(TestAccounts.DisponentA);
        var vehicleId = await AddVehicleAsync();
        var start = new DateTime(2031, 3, 4, 8, 30, 0);
        var appointment = start.AddMinutes(40);

        var created = await CreateRideAsync(dispatcher, new CreateFahrtRequest(
            Ride(start, null, vehicleId),
            [Passenger("Ada", start.AddMinutes(10)) with { Terminzeit = appointment }]));

        var ride = await dispatcher.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{created.Id}");
        Assert.NotNull(ride);
        Assert.Equal(start, ride.Startzeit);
        Assert.Null(ride.Endzeit);
        Assert.Equal(start.AddMinutes(UsualDuration), ride.GeplantesEnde);
        var leg = Assert.Single(Assert.Single(ride.Teilnehmer).Teilstrecken);
        Assert.Equal(("Hinfahrt", start.AddMinutes(10), appointment, (DateTime?)null), (leg.Art, leg.Startzeit, leg.Terminzeit, leg.Endzeit));
        Assert.Equal(start.AddMinutes(UsualDuration), await ReadEndOfOccupancyAsync(vehicleId, start));
    }

    [MariaDbFact]
    public async Task AWayBackIsStoredPerPassengerAndShownToTheDriver()
    {
        var dispatcher = await fixture.ClientAsync(TestAccounts.DisponentA);
        var vehicleId = await AddVehicleAsync();
        var driverId = fixture.Data.DriverIds[TestAccounts.FahrerA.Key];
        var start = new DateTime(2031, 3, 5, 8, 0, 0);
        var meta = Ride(start, null, vehicleId) with { FahrerId = driverId };
        var guest = Passenger("Ada", start.AddMinutes(10)) with
        {
            FahrgastId = fixture.Data.PassengerA,
            Terminzeit = start.AddMinutes(45),
            Rueckfahrt = new CreateRueckfahrtDto("Praxis Dr. Test", "Am Markt 1", start.AddHours(3), start.AddHours(3).AddMinutes(25))
        };
        var visitor = Passenger("Emil", start.AddMinutes(20)) with
        {
            Endzeit = start.AddMinutes(50),
            Rueckfahrt = new CreateRueckfahrtDto("Rathaus", "Lindenweg 2", start.AddHours(4), null)
        };

        var created = await CreateRideAsync(dispatcher, new CreateFahrtRequest(meta, [guest, visitor]));

        var ride = await dispatcher.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{created.Id}");
        Assert.NotNull(ride);
        // Emil is picked up for the way back at 12:00 and rides the usual duration.
        Assert.Equal(start.AddHours(4).AddMinutes(UsualDuration), ride.GeplantesEnde);
        // Ada is a regular guest, the ride shows her name from the master data.
        var ada = Assert.Single(ride.Teilnehmer, participant => participant.FahrgastId == fixture.Data.PassengerA);
        Assert.Equal(
            [("Hinfahrt", "Abholort", "Zielort", start.AddMinutes(10), start.AddMinutes(45), (DateTime?)null),
                ("Rueckfahrt", "Praxis Dr. Test", "Am Markt 1", start.AddHours(3), null, start.AddHours(3).AddMinutes(25))],
            ada.Teilstrecken.Select(leg => (leg.Art, leg.Abholadresse, leg.Zieladresse, leg.Startzeit, leg.Terminzeit, leg.Endzeit)));
        Assert.All(ada.Teilstrecken, leg => Assert.Equal(fixture.Data.PassengerA, leg.FahrgastId));
        var emil = Assert.Single(ride.Teilnehmer, participant => participant.Vorname == "Emil");
        Assert.Equal(["Hinfahrt", "Rueckfahrt"], emil.Teilstrecken.Select(leg => leg.Art));
        // Both are on the way there together, nobody rides while they are at their appointments.
        Assert.NotNull(ride.Belegung);
        Assert.Equal(2, ride.Belegung.MaximaleBelegung);
        Assert.Contains(ride.Belegung.Abschnitte, section => section.Startzeit == start.AddMinutes(50) && section.Endzeit == start.AddHours(3) && section.Belegt == 0);
        Assert.Equal(start.AddHours(5), await ReadEndOfOccupancyAsync(vehicleId, start));

        var driver = await fixture.ClientAsync(TestAccounts.FahrerA);
        var own = await driver.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{created.Id}");
        Assert.NotNull(own);
        Assert.False(own.NurUebersicht);
        var adaForDriver = Assert.Single(own.Teilnehmer, participant => participant.Vorname != "Emil");
        Assert.Equal(
            [("Hinfahrt", start.AddMinutes(45)), ("Rueckfahrt", (DateTime?)null)],
            adaForDriver.Teilstrecken.Select(leg => (leg.Art, leg.Terminzeit)));
        Assert.Equal("Praxis Dr. Test", adaForDriver.Teilstrecken[1].Abholadresse);

        // Without the way back the ride ends earlier again.
        using var update = await dispatcher.PutAsJsonAsync($"/api/v1/rides/{created.Id}",
            new UpdateFahrtRequest(meta, [guest with { Rueckfahrt = null }, visitor with { Rueckfahrt = null }]));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, update);
        var updated = await update.Content.ReadFromJsonAsync<FahrtenDto>();
        Assert.NotNull(updated);
        Assert.All(updated.Teilnehmer, participant => Assert.Equal("Hinfahrt", Assert.Single(participant.Teilstrecken).Art));
        Assert.Equal(start.AddMinutes(UsualDuration), updated.GeplantesEnde);
    }

    [MariaDbFact]
    public async Task AWayBackKeepsTheVehicleBusyUntilItEnds()
    {
        var dispatcher = await fixture.ClientAsync(TestAccounts.DisponentA);
        var vehicleId = await AddVehicleAsync();
        var start = new DateTime(2031, 3, 6, 8, 0, 0);
        await CreateRideAsync(dispatcher, new CreateFahrtRequest(Ride(start, null, vehicleId),
            [Passenger("Ada", start) with { Rueckfahrt = new CreateRueckfahrtDto("Praxis", "Haus", start.AddHours(4), null) }]));

        using var during = await dispatcher.PostAsJsonAsync("/api/v1/rides", new CreateFahrtRequest(
            Ride(start.AddHours(4).AddMinutes(30), null, vehicleId), [Passenger("Emil", start.AddHours(4).AddMinutes(30))]));
        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, during);

        await CreateRideAsync(dispatcher, new CreateFahrtRequest(
            Ride(start.AddHours(5), null, vehicleId), [Passenger("Emil", start.AddHours(5))]));
    }

    [MariaDbFact]
    public async Task ContradictoryTimesAreRejected()
    {
        var dispatcher = await fixture.ClientAsync(TestAccounts.DisponentA);
        var vehicleId = await AddVehicleAsync();
        var start = new DateTime(2031, 3, 7, 9, 0, 0);
        var meta = Ride(start, null, vehicleId);
        var passenger = Passenger("Ada", start.AddMinutes(10)) with { Terminzeit = start.AddMinutes(40) };

        await AssertRejectedAsync(dispatcher, meta, passenger with { Terminzeit = start.AddMinutes(5) }, "Termin- bzw. Ankunftszeit");
        await AssertRejectedAsync(dispatcher, meta, passenger with { Endzeit = start.AddMinutes(45) }, "Ausstiegszeit");
        await AssertRejectedAsync(dispatcher, meta,
            passenger with { Rueckfahrt = new CreateRueckfahrtDto("Praxis", "Haus", start.AddMinutes(30), null) }, "Ankunft der Hinfahrt");
        await AssertRejectedAsync(dispatcher, meta,
            passenger with { Rueckfahrt = new CreateRueckfahrtDto("Praxis", "Haus", null, null) }, "fehlt die Abholzeit");
        await AssertRejectedAsync(dispatcher, meta,
            passenger with { Rueckfahrt = new CreateRueckfahrtDto(" ", "Haus", start.AddHours(2), null) }, "Abholort und Ziel");
        await AssertRejectedAsync(dispatcher, meta with { Endzeit = start.AddHours(1) },
            passenger with { Rueckfahrt = new CreateRueckfahrtDto("Praxis", "Haus", start.AddHours(2), null) }, "Endzeit anpassen oder leer lassen");

        var springForward = new DateTime(2027, 3, 28, 1, 30, 0);
        await AssertRejectedAsync(dispatcher, Ride(springForward, null, vehicleId),
            Passenger("Ada", new DateTime(2027, 3, 28, 2, 30, 0)), "Sommerzeit");
    }

    [MariaDbFact]
    public async Task OnlyADraftMayGoWithoutDepartureAndItBlocksNothing()
    {
        var dispatcher = await fixture.ClientAsync(TestAccounts.DisponentA);
        var vehicleId = await AddVehicleAsync();
        var day = new DateTime(2031, 3, 8);
        // An appointment alone gives no departure, and the form no longer sends midnight in its place.
        var passenger = Passenger("Ada", null) with { Terminzeit = day.AddHours(10) };
        var ride = Ride(day, null, vehicleId);

        using (var rejected = await PostWithoutDepartureAsync(dispatcher, new CreateFahrtRequest(ride, [passenger])))
        {
            await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, rejected);
            Assert.Contains("Abfahrtszeit ist erforderlich", await rejected.Content.ReadAsStringAsync());
        }

        using var created = await PostWithoutDepartureAsync(dispatcher,
            new CreateFahrtRequest(ride with { Status = "Gespeichert" }, [passenger]));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, created);
        var draft = await dispatcher.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{(await created.Content.ReadFromJsonAsync<FahrtenDto>())!.Id}");
        Assert.NotNull(draft);
        Assert.Equal(("Gespeichert", day), (draft.Status, draft.Startzeit));

        // The draft neither occupies the vehicle nor keeps another ride from it.
        var morning = day.AddHours(8);
        await CreateRideAsync(dispatcher, new CreateFahrtRequest(Ride(morning, null, vehicleId), [Passenger("Bea", morning.AddMinutes(10))]));
        var guest = await fixture.ClientAsync(TestAccounts.GastA);
        var occupancy = await guest.GetFromJsonAsync<FahrzeugBelegungDto[]>(CalendarPaths.Occupancy(day));
        Assert.Equal(new[] { morning }, occupancy!.Where(item => item.FahrzeugId == vehicleId).Select(item => item.Von));
    }

    [MariaDbFact]
    public async Task RidesAroundMidnightAndOnTheDaysOfTheClockChangeKeepTheirClockTimes()
    {
        var dispatcher = await fixture.ClientAsync(TestAccounts.DisponentA);
        var vehicleId = await AddVehicleAsync();

        // 28 March 2027: the night has an hour less, 01:30 plus the usual hour is 03:30.
        var springForward = new DateTime(2027, 3, 28, 1, 30, 0);
        var spring = await CreateRideAsync(dispatcher, new CreateFahrtRequest(Ride(springForward, null, vehicleId),
            [Passenger("Ada", springForward.AddMinutes(15)) with { Endzeit = new DateTime(2027, 3, 28, 3, 10, 0) }]));
        var springRide = await dispatcher.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{spring.Id}");
        Assert.NotNull(springRide);
        var springLeg = Assert.Single(Assert.Single(springRide.Teilnehmer).Teilstrecken);
        Assert.Equal((springForward, new DateTime(2027, 3, 28, 1, 45, 0), new DateTime(2027, 3, 28, 3, 10, 0)),
            (springRide.Startzeit, springLeg.Startzeit!.Value, springLeg.Endzeit!.Value));
        Assert.Equal(new DateTime(2027, 3, 28, 3, 30, 0), springRide.GeplantesEnde);
        Assert.Equal(new DateTime(2027, 3, 28, 3, 30, 0), await ReadEndOfOccupancyAsync(vehicleId, springForward));

        // 31 October 2027: the night has an hour more. The clock times stay as entered, the pickup at 01:40
        // plus the usual hour is 02:40 summer time.
        var fallBack = new DateTime(2027, 10, 31, 1, 30, 0);
        var autumn = await CreateRideAsync(dispatcher, new CreateFahrtRequest(Ride(fallBack, null, vehicleId),
            [Passenger("Ada", fallBack.AddMinutes(10))]));
        var autumnRide = await dispatcher.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{autumn.Id}");
        Assert.NotNull(autumnRide);
        Assert.Equal(fallBack, autumnRide.Startzeit);
        Assert.Equal(fallBack.AddMinutes(10), Assert.Single(Assert.Single(autumnRide.Teilnehmer).Teilstrecken).Startzeit);
        Assert.Equal(new DateTime(2027, 10, 31, 2, 40, 0), autumnRide.GeplantesEnde);

        // New Year's Eve: the appointment and the way back are on the next day.
        var lateDeparture = new DateTime(2031, 12, 31, 23, 40, 0);
        var appointment = new DateTime(2032, 1, 1, 0, 20, 0);
        var pickupBack = new DateTime(2032, 1, 1, 1, 15, 0);
        var midnight = await CreateRideAsync(dispatcher, new CreateFahrtRequest(Ride(lateDeparture, null, vehicleId),
            [Passenger("Ada", lateDeparture.AddMinutes(5)) with
            {
                Terminzeit = appointment,
                Rueckfahrt = new CreateRueckfahrtDto("Festsaal", "Haus", pickupBack, pickupBack.AddMinutes(20))
            }]));
        var midnightRide = await dispatcher.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{midnight.Id}");
        Assert.NotNull(midnightRide);
        Assert.Equal(lateDeparture.Date, midnightRide.Datum);
        Assert.Equal(
            [(lateDeparture.AddMinutes(5), appointment, (DateTime?)null), (pickupBack, null, pickupBack.AddMinutes(20))],
            Assert.Single(midnightRide.Teilnehmer).Teilstrecken.Select(leg => (leg.Startzeit!.Value, leg.Terminzeit, leg.Endzeit)));
        Assert.Equal(pickupBack.AddMinutes(20), midnightRide.GeplantesEnde);
    }

    [MariaDbFact]
    public async Task CheckingOffKeepsThePlannedEndAndNotesTheMoment()
    {
        var dispatcher = await fixture.ClientAsync(TestAccounts.DisponentA);
        var vehicleId = await AddVehicleAsync();
        var start = new DateTime(2031, 3, 8, 9, 0, 0);
        var created = await CreateRideAsync(dispatcher, new CreateFahrtRequest(Ride(start, start.AddHours(2), vehicleId),
            [Passenger("Ada", start)]));
        var participantId = Assert.Single(created.Teilnehmer).Id;

        var done = await CheckOffAsync(dispatcher, participantId, true);
        Assert.Equal("Abgeschlossen", done.GetProperty("fahrtStatus").GetString());
        Assert.Equal(start.AddHours(2), done.GetProperty("endzeit").GetDateTime());
        Assert.True((DateTime.UtcNow - done.GetProperty("abgeschlossenAm").GetDateTime()).Duration() < TimeSpan.FromMinutes(5));
        Assert.Equal(start.AddHours(2), (await dispatcher.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{created.Id}"))!.Endzeit);

        var reopened = await CheckOffAsync(dispatcher, participantId, false);
        Assert.Equal(start.AddHours(2), reopened.GetProperty("endzeit").GetDateTime());
        Assert.Equal(JsonValueKind.Null, reopened.GetProperty("abgeschlossenAm").ValueKind);
    }

    private static async Task<JsonElement> CheckOffAsync(HttpClient client, int participantId, bool done)
    {
        using var response = await client.PatchAsJsonAsync($"/api/v1/participants/{participantId}/completion", new FahrtTeilnehmerCheckDto(done));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    // As the form sends a ride without departure: without the field.
    private static Task<HttpResponseMessage> PostWithoutDepartureAsync(HttpClient client, CreateFahrtRequest request)
    {
        var body = JsonSerializer.SerializeToNode(request, JsonSerializerOptions.Web)!;
        body["fahrt"]!.AsObject().Remove("startzeit");
        return client.PostAsJsonAsync("/api/v1/rides", body);
    }

    private static async Task AssertRejectedAsync(HttpClient client, FahrtMetaDto meta, CreateFahrtTeilnehmerDto passenger, string message)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/rides", new CreateFahrtRequest(meta, [passenger]));
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.Contains(message, await response.Content.ReadAsStringAsync());
    }

    private async Task<DateTime> ReadEndOfOccupancyAsync(int vehicleId, DateTime start)
    {
        var guest = await fixture.ClientAsync(TestAccounts.GastA);
        var occupancy = await guest.GetFromJsonAsync<FahrzeugBelegungDto[]>(CalendarPaths.Occupancy(start));
        Assert.NotNull(occupancy);
        return Assert.Single(occupancy, item => item.FahrzeugId == vehicleId && item.Von == start).Bis;
    }

    private static FahrtMetaDto Ride(DateTime start, DateTime? end, int vehicleId)
        => new("Arztfahrt", start.Date, null, "Praxis", "standard", start, end, null, "Offen", null, vehicleId, null);

    private static CreateFahrtTeilnehmerDto Passenger(string name, DateTime? pickup)
        => new(null, name, "Testperson", null, null, false, "Abholort", "Zielort", pickup, null, null, null);

    private static async Task<FahrtenDto> CreateRideAsync(HttpClient client, CreateFahrtRequest request)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/rides", request);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var ride = await response.Content.ReadFromJsonAsync<FahrtenDto>();
        Assert.NotNull(ride);
        return ride;
    }

    private Task<int> AddVehicleAsync() => fixture.WithDbAsync(async db =>
    {
        var vehicle = new Fahrzeug
        {
            InitiativeId = fixture.Data.InitiativeA,
            Kennzeichen = $"F08-{Guid.NewGuid():N}"[..12],
            Bezeichnung = "F08-Testbus",
            Kapazitaet = 4,
            Status = "Einsatzbereit",
            Aktiv = true,
            Betriebsaufnahme = new DateTime(2026, 1, 1)
        };
        db.Fahrzeuge.Add(vehicle);
        await db.SaveChangesAsync();
        return vehicle.Id;
    });
}
