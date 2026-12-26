using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// Another ride with the same vehicle or driver at the same time is a hint the planner confirms, not a refusal.
// Rides of one tour share their vehicle on purpose.
[Trait("Anforderung", "F09")]
public sealed class RideOverlapApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    private const string VehicleTaken = "Das ausgewählte Fahrzeug ist in diesem Zeitraum bereits belegt.";
    private const string DriverTaken = "Der ausgewählte Fahrer ist in diesem Zeitraum bereits eingeplant.";
    private const string SeatsTaken = "In der Tour sind zeitweise mehr Plätze belegt, als das Fahrzeug hat.";

    private int DriverA => api.Data.DriverIds[TestAccounts.FahrerA.Key];
    private int DriverB => api.Data.DriverIds[TestAccounts.DisponentFahrerA.Key];

    // Without an end of its own the ride takes the default hour after the pickup.
    private static FahrtMetaDto Plan(DateTime departure, int vehicleId, int? driverId = null, string? tour = null, DateTime? end = null) => new(
        "Testfahrt", departure.Date, null, "Testziel", "standard", departure, end, null, "Offen", driverId, vehicleId, null, tour);

    private async Task<HttpResponseMessage> PostAsync(FahrtMetaDto ride, bool confirm = false)
        => await (await DispatcherAsync()).PostAsJsonAsync(Confirmed("/api/v1/rides", confirm),
            new CreateFahrtRequest(ride, IsRental(ride) ? [] : [Passenger("Ada") with { Startzeit = ride.Startzeit }]));

    private async Task<FahrtenDto> PlanAsync(FahrtMetaDto ride, bool confirm = false) => await ReadAnswerAsync(await PostAsync(ride, confirm));

    // A ride with as many passengers as given, all of them from the departure on.
    private async Task<HttpResponseMessage> PostWithAsync(FahrtMetaDto ride, int passengers, bool confirm = false)
        => await (await DispatcherAsync()).PostAsJsonAsync(Confirmed("/api/v1/rides", confirm),
            new CreateFahrtRequest(ride, [.. Enumerable.Range(1, passengers).Select(number => Passenger($"Gast{number}") with { Startzeit = ride.Startzeit })]));

    private async Task<HttpResponseMessage> PutAsync(UpdateFahrtRequest request, int rideId, bool confirm)
        => await (await DispatcherAsync()).PutAsJsonAsync(Confirmed($"/api/v1/rides/{rideId}", confirm), request);

    private static string Confirmed(string path, bool confirm) => confirm ? $"{path}?confirmOverlaps=true" : path;

    private static bool IsRental(FahrtMetaDto ride) => ride.Fahrttyp == "rental";

    [MariaDbFact]
    public async Task AnOverlapIsSavedOnlyWhenConfirmed()
    {
        var vehicle = await AddVehicleAsync(8);
        var otherVehicle = await AddVehicleAsync(8);
        var start = NextStart();
        var first = await PlanAsync(Plan(start, vehicle, DriverA));
        var second = Plan(start.AddMinutes(30), vehicle, DriverB);

        var overlap = Assert.Single(await ReadOverlapsAsync(await PostAsync(second), VehicleTaken));

        Assert.Equal(new RideOverlapDto("Fahrzeug", $"Das Fahrzeug ist am {start:dd.MM.yyyy} von 09:00 bis 10:00 Uhr schon für eine andere Fahrt eingeplant.",
            first.Id, start, start.AddHours(1)), overlap);
        Assert.Equal(1, await api.WithDbAsync(db => db.Fahrten.CountAsync(ride => ride.FahrzeugId == vehicle)));
        var saved = await PlanAsync(second, confirm: true);

        // The same driver on another vehicle.
        overlap = Assert.Single(await ReadOverlapsAsync(await PostAsync(Plan(start.AddMinutes(15), otherVehicle, DriverA)), DriverTaken));
        Assert.Equal(("Fahrer", first.Id), (overlap.Art, overlap.FahrtId));
        Assert.StartsWith("Der Fahrer ist am", overlap.Hinweis);

        // Saved again without a change of time, vehicle or driver, the ride asks no more. With another driver it asks again.
        var form = Edit(saved);
        await SaveAsync(form with { Fahrt = form.Fahrt with { Bemerkung = "Geändert" } }, saved.Id);
        var withDriverA = form with { Fahrt = form.Fahrt with { FahrerId = DriverA } };
        Assert.Equal([first.Id], (await ReadOverlapsAsync(await PutAsync(withDriverA, saved.Id, confirm: false))).Select(item => item.FahrtId));
        Assert.Equal(DriverA, (await ReadAnswerAsync(await PutAsync(withDriverA, saved.Id, confirm: true))).FahrerId);
    }

    [MariaDbFact]
    public async Task ARideMayStartWhenTheLastOneEnds()
    {
        var vehicle = await AddVehicleAsync(8);
        var start = NextStart();
        await PlanAsync(Plan(start, vehicle, DriverA));

        await PlanAsync(Plan(start.AddHours(1), vehicle, DriverA));
        await PlanAsync(Plan(start.AddHours(-1), vehicle, DriverA, end: start));

        Assert.Equal(3, await api.WithDbAsync(db => db.Fahrten.CountAsync(ride => ride.FahrzeugId == vehicle)));
    }

    [MariaDbFact]
    public async Task APassengerWhoMakesTheRideLongerAsksToo()
    {
        var vehicle = await AddVehicleAsync(8);
        var otherVehicle = await AddVehicleAsync(8);
        var start = NextStart();
        var ride = await PlanAsync(Plan(start, vehicle));
        var next = await PlanAsync(Plan(start.AddHours(1), vehicle));
        var late = Passenger("Bert") with { Startzeit = start.AddMinutes(30), Endzeit = start.AddMinutes(90) };

        Assert.Equal([next.Id], (await ReadOverlapsAsync(await AddAsync(ride.Id, late), VehicleTaken)).Select(item => item.FahrtId));
        Assert.Single((await ReadRideAsync(ride.Id)).Teilnehmer);
        using (var added = await (await DispatcherAsync()).PostAsJsonAsync($"/api/v1/rides/{ride.Id}/participants?confirmOverlaps=true", late))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, added);

        // A ride moved to a vehicle that is planned at the same time.
        var elsewhere = await PlanAsync(Plan(start, otherVehicle));
        Assert.Equal([ride.Id], (await ReadOverlapsAsync(await AssignAsync(elsewhere.Id, $"vehicle/{vehicle}"))).Select(item => item.FahrtId));
        Assert.Equal(otherVehicle, (await ReadRideAsync(elsewhere.Id)).FahrzeugId);
        using (var moved = await AssignAsync(elsewhere.Id, $"vehicle/{vehicle}?confirmOverlaps=true"))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, moved);
        Assert.Equal(vehicle, (await ReadRideAsync(elsewhere.Id)).FahrzeugId);
    }

    [MariaDbFact]
    public async Task ARentalIsAHintToo()
    {
        var vehicle = await AddVehicleAsync(8);
        var start = NextStart();
        var rental = await PlanAsync(Plan(start.AddHours(-1), vehicle, tour: "Vormittag", end: start.AddHours(9)) with { Fahrttyp = "rental", Zielort = "", DatumBis = start.Date });

        var overlap = Assert.Single(await ReadOverlapsAsync(await PostAsync(Plan(start, vehicle)), VehicleTaken));

        Assert.Null(rental.Tour);
        Assert.Equal((rental.Id, $"Das Fahrzeug ist am {start:dd.MM.yyyy} von 08:00 bis 18:00 Uhr vermietet."), (overlap.FahrtId, overlap.Hinweis));
        var ride = await PlanAsync(Plan(start, vehicle), confirm: true);

        // A rental over a ride: the vehicle is taken, not rented, as the other line says.
        var overlaps = await ReadOverlapsAsync(await PostAsync(Plan(start.AddDays(-1), vehicle, end: start.AddHours(3)) with
        {
            Fahrttyp = "rental", Zielort = "", Datum = start.AddDays(-1).Date, DatumBis = start.Date
        }), VehicleTaken);
        Assert.Equal([rental.Id, ride.Id], overlaps.Select(item => item.FahrtId));
    }

    [MariaDbFact]
    public async Task RidesOfOneTourCountTheirSeatsTogether()
    {
        var vehicle = await AddVehicleAsync(8);
        var start = NextStart();
        // Six people from 09:00 to 10:00, two more from 09:30 to 10:30: eight seats, as many as the vehicle has.
        var first = await ReadAnswerAsync(await PostWithAsync(Plan(start, vehicle, DriverA, "Vormittag"), 6));
        await ReadAnswerAsync(await PostWithAsync(Plan(start.AddMinutes(30), vehicle, DriverA, "Vormittag"), 2));

        // One more from 09:15 is one too many between 09:30 and 10:00.
        var later = Plan(start.AddMinutes(15), vehicle, DriverA, "Vormittag");
        var overlap = Assert.Single(await ReadOverlapsAsync(await PostWithAsync(later, 1), SeatsTaken));
        Assert.Equal(new RideOverlapDto("Plätze", $"In derselben Tour sind am {start:dd.MM.yyyy} von 09:30 bis 10:00 Uhr 9 Plätze belegt, das Fahrzeug hat 8.",
            first.Id, start.AddMinutes(30), start.AddHours(1)), overlap);
        var saved = await ReadAnswerAsync(await PostWithAsync(later, 1, confirm: true));

        // A passenger added on their own counts too, a new phone number does not.
        var guest = Passenger("Gast2") with { Startzeit = later.Startzeit };
        Assert.Equal(["Plätze"], (await ReadOverlapsAsync(await AddAsync(saved.Id, guest), SeatsTaken)).Select(item => item.Art));
        var form = Edit(saved);
        await SaveAsync(form with { Teilnehmer = [form.Teilnehmer[0] with { Telefonnummer = "+49 000 222" }] }, saved.Id);
    }

    // More passengers than seats, as after the vehicle got fewer of them. Only what the tour adds is a hint of the tour.
    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnOverbookedRideAsksOnlyWhereTheTourAddsSomebody(bool isEmptyBeforeTheNext)
    {
        var vehicle = await AddVehicleAsync(8);
        var start = NextStart();
        var next = start.AddHours(2);
        var plan = Plan(start, vehicle, tour: "Vormittag", end: start.AddHours(3));
        var crowd = Enumerable.Range(1, 4).Select(number => Passenger($"Gast{number}") with { Startzeit = start, Endzeit = isEmptyBeforeTheNext ? start.AddMinutes(30) : null });
        var first = await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", new CreateFahrtRequest(plan, [.. crowd])));
        var second = await PlanAsync(Plan(next, vehicle, tour: "Vormittag", end: start.AddHours(3)));
        await api.WithDbAsync(db => db.Fahrzeuge.Where(item => item.Id == vehicle).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Kapazitaet, 3)));

        var form = Edit(first);
        var withDriver = form with { Fahrt = form.Fahrt with { FahrerId = DriverA } };
        if (!isEmptyBeforeTheNext)
        {
            var overlap = Assert.Single(await ReadOverlapsAsync(await PutAsync(withDriver, first.Id, confirm: false), SeatsTaken));
            Assert.Equal(new RideOverlapDto("Plätze", $"In derselben Tour sind am {start:dd.MM.yyyy} von 11:00 bis 12:00 Uhr 5 Plätze belegt, das Fahrzeug hat 3.",
                second.Id, next, start.AddHours(3)), overlap);
        }

        Assert.Equal(DriverA, (await ReadAnswerAsync(await PutAsync(withDriver, first.Id, confirm: !isEmptyBeforeTheNext))).FahrerId);
    }

    [MariaDbFact]
    public async Task MovingARideIntoATourChecksTheDriverOfTheTour()
    {
        var vehicle = await AddVehicleAsync(8);
        var otherVehicle = await AddVehicleAsync(8);
        var start = NextStart();
        var first = await PlanAsync(Plan(start, vehicle, DriverA, "Vormittag"));
        var second = await PlanAsync(Plan(start.AddMinutes(30), otherVehicle, DriverB, "Vormittag"));

        var overlap = Assert.Single(await ReadOverlapsAsync(await AssignAsync(second.Id, $"vehicle/{vehicle}"), VehicleTaken));

        Assert.Equal(first.Id, overlap.FahrtId);
        Assert.StartsWith("In derselben Tour ist am", overlap.Hinweis);
        Assert.Equal(otherVehicle, (await ReadRideAsync(second.Id)).FahrzeugId);
    }

    [MariaDbFact]
    public async Task RidesOfOneTourShareTheirVehicle()
    {
        var vehicle = await AddVehicleAsync(8);
        var otherVehicle = await AddVehicleAsync(8);
        var start = NextStart();
        var first = await PlanAsync(Plan(start, vehicle, DriverA, "Vormittag"));

        // The same tour, written another way, with the same driver or none yet.
        var second = await PlanAsync(Plan(start.AddMinutes(30), vehicle, DriverA, " vormittag "));
        await PlanAsync(Plan(start.AddMinutes(40), vehicle, tour: "Vormittag"));

        Assert.Equal(("Vormittag", "vormittag"), (first.Tour, second.Tour));
        // Another driver in the tour, another tour or none: the vehicle is taken.
        var otherDriver = await ReadOverlapsAsync(await PostAsync(Plan(start.AddMinutes(45), vehicle, DriverB, "Vormittag")), VehicleTaken);
        Assert.Equal([first.Id, second.Id], otherDriver.Select(item => item.FahrtId));
        Assert.All(otherDriver, item => Assert.StartsWith("In derselben Tour ist am", item.Hinweis));
        foreach (var tour in new[] { "Nachmittag", null })
            Assert.Equal(3, (await ReadOverlapsAsync(await PostAsync(Plan(start.AddMinutes(45), vehicle, tour: tour)), VehicleTaken)).Count);
        // The driver of the tour on another vehicle is taken too.
        Assert.Equal(["Fahrer", "Fahrer"],
            (await ReadOverlapsAsync(await PostAsync(Plan(start.AddMinutes(15), otherVehicle, DriverA, "Vormittag")), DriverTaken)).Select(item => item.Art));
        // A tour has a short name, the same for the planners and the drivers.
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "höchstens 60 Zeichen", await PostAsync(Plan(NextStart(), vehicle, tour: new string('T', 61))));
    }

    [MariaDbTheory]
    [InlineData(1)]
    [InlineData(0)]
    public async Task AnOlderRentalUntilTheLastDateThereIsBlocksItsVehicle(int daysBefore)
    {
        var (start, vehicle, other) = (NextStart(), await AddVehicleAsync(8), await AddVehicleAsync(8));
        var rental = await PlanAsync(Plan(start, vehicle) with { Fahrttyp = "rental", DatumBis = start.Date });
        var last = DateTime.MaxValue.Date.AddDays(-daysBefore);
        await api.WithDbAsync(db => db.Fahrten.Where(ride => ride.Id == rental.Id).ExecuteUpdateAsync(set => set.SetProperty(ride => ride.DatumBis, last)));

        var overlap = Assert.Single(await ReadOverlapsAsync(await PostAsync(Plan(start.AddDays(3), vehicle)), VehicleTaken));
        var edit = Edit(rental with { DatumBis = last });
        var moved = await PutAsync(edit with { Fahrt = edit.Fahrt with { FahrzeugId = other } }, rental.Id, confirm: false);

        Assert.Equal(rental.Id, overlap.FahrtId);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, moved);
    }
}
