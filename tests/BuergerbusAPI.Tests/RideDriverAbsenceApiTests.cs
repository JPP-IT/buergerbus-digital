using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// A ride with a driver who is absent at that time is saved only once the planner confirms it, like an overlap.
[Trait("Bereich", "Fahrerverwaltung")]
[Trait("Anforderung", "F04")]
public sealed class RideDriverAbsenceApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    private const string DriverAbsent = "Der ausgewählte Fahrer ist in diesem Zeitraum abwesend.";

    private int DriverA => api.Data.DriverIds[TestAccounts.FahrerA.Key];
    private int DriverB => api.Data.DriverIds[TestAccounts.DisponentFahrerA.Key];

    // Without an end of its own the ride takes the default hour after the departure.
    private static CreateFahrtRequest Plan(DateTime departure, int vehicleId, int? driverId, string status = "Offen") => new(
        new FahrtMetaDto("Testfahrt", departure.Date, null, "Testziel", "standard", departure, null, null, status, driverId, vehicleId, null),
        [Passenger("Ada") with { Startzeit = departure }]);

    private async Task<HttpResponseMessage> PostAsync(CreateFahrtRequest ride, bool confirm = false)
        => await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides" + (confirm ? "?confirmOverlaps=true" : ""), ride);

    // Straight into the database, because the days of these tests are too far ahead for an entry by hand.
    private async Task<RideOverlapDto> AddAbsenceAsync(DateTime from, DateTime to, string period, int? driverId = null)
    {
        await api.WithDbAsync(async db =>
        {
            db.Abwesenheiten.Add(new Abwesenheit
            {
                FahrerId = driverId ?? DriverA, InitiativeId = api.Data.InitiativeA, Von = from, Bis = to, Art = AbwesenheitsArt.Fortbildung
            });
            return await db.SaveChangesAsync();
        });
        return new RideOverlapDto("Abwesenheit", $"Der Fahrer ist {period} abwesend (Fortbildung).", null, from, to);
    }

    [MariaDbFact]
    public async Task ARideWithAnAbsentDriverIsSavedOnlyWhenConfirmed()
    {
        var vehicle = await AddVehicleAsync(8);
        var start = NextStart();
        var absence = await AddAbsenceAsync(start.AddHours(1), start.AddHours(5), $"am {start:dd.MM.yyyy} von 10:00 bis 14:00 Uhr");

        // The ride ends when the absence begins, starts when it ends, or has another driver.
        await ReadAnswerAsync(await PostAsync(Plan(start, vehicle, DriverA)));
        await ReadAnswerAsync(await PostAsync(Plan(start.AddHours(5), vehicle, DriverA)));
        await ReadAnswerAsync(await PostAsync(Plan(start.AddHours(3), vehicle, DriverB)));

        var ride = Plan(start.AddHours(1), vehicle, DriverA);
        Assert.Equal([absence], await ReadOverlapsAsync(await PostAsync(ride), DriverAbsent));
        Assert.Equal(3, await api.WithDbAsync(db => db.Fahrten.CountAsync(item => item.FahrzeugId == vehicle)));

        var saved = await ReadAnswerAsync(await PostAsync(ride, confirm: true));
        Assert.Equal(DriverA, saved.FahrerId);
        // Accepted once, it is not asked again until the plan of the ride changes.
        var form = Edit(saved);
        await SaveAsync(form with { Fahrt = form.Fahrt with { Bemerkung = "Geändert" } }, saved.Id);
        Assert.Equal([absence], await ReadOverlapsAsync(await PutAsync(form with { Fahrt = form.Fahrt with { Endzeit = start.AddMinutes(150) } }, saved.Id)));
    }

    [MariaDbFact]
    public async Task ADriverWhoIsPlannedElsewhereAndAbsentGivesBothHints()
    {
        // Several days, so away from the days of the other tests.
        var start = NextStart().AddYears(10);
        await ReadAnswerAsync(await PostAsync(Plan(start, await AddVehicleAsync(8), DriverA)));
        await AddAbsenceAsync(start.Date, start.Date.AddDays(3), "");

        var overlaps = await ReadOverlapsAsync(await PostAsync(Plan(start, await AddVehicleAsync(8), DriverA)),
            "Der ausgewählte Fahrer ist in diesem Zeitraum bereits eingeplant.");

        Assert.Equal(["Fahrer", "Abwesenheit"], overlaps.Select(item => item.Art));
        Assert.Equal($"Der Fahrer ist vom {start:dd.MM.yyyy} bis {start.AddDays(2):dd.MM.yyyy} abwesend (Fortbildung).", overlaps[1].Hinweis);
    }

    [MariaDbFact]
    public async Task ADraftIsSavedWithAnAbsentDriver()
    {
        var start = NextStart();
        await AddAbsenceAsync(start.Date, start.Date.AddDays(1), "");

        var draft = await ReadAnswerAsync(await PostAsync(Plan(start, await AddVehicleAsync(8), DriverA, "Gespeichert")));

        // Published, it is a ride like any other.
        var form = Edit(draft);
        await ReadOverlapsAsync(await PutAsync(form with { Fahrt = form.Fahrt with { Status = "Offen" } }, draft.Id), DriverAbsent);
    }

    [MariaDbFact]
    public async Task ASeriesNamesTheDatesOnWhichTheDriverIsAbsent()
    {
        var start = NextStart().AddYears(20);
        var absence = await AddAbsenceAsync(start.Date.AddDays(1), start.Date.AddDays(2), $"am {start.AddDays(1):dd.MM.yyyy}");
        var ride = Plan(start, await AddVehicleAsync(8), DriverA);

        var overlaps = await ReadOverlapsAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/ride-series",
            new CreateFahrtSerieRequest(ride.Fahrt, ride.Teilnehmer, new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 3))), DriverAbsent);

        Assert.Equal([absence with { Termin = start.Date.AddDays(1) }], overlaps);
    }

    [MariaDbFact]
    public async Task AssigningAnAbsentDriverIsConfirmedButAnotherVehicleIsNot()
    {
        var start = NextStart();
        var absence = await AddAbsenceAsync(start.AddMinutes(30), start.AddHours(5), $"am {start:dd.MM.yyyy} von 09:30 bis 14:00 Uhr");
        var ride = await ReadAnswerAsync(await PostAsync(Plan(start, await AddVehicleAsync(8), null)));

        Assert.Equal([absence], await ReadOverlapsAsync(await AssignAsync(ride.Id, $"driver/{DriverA}"), DriverAbsent));
        Assert.Null((await ReadRideAsync(ride.Id)).FahrerId);
        using var assigned = await AssignAsync(ride.Id, $"driver/{DriverA}?confirmOverlaps=true");
        await ApiAssert.StatusAsync(HttpStatusCode.OK, assigned);
        Assert.Equal(DriverA, (await ReadRideAsync(ride.Id)).FahrerId);

        // That the driver is absent does not change with the vehicle.
        using var moved = await AssignAsync(ride.Id, $"vehicle/{await AddVehicleAsync(8)}");
        await ApiAssert.StatusAsync(HttpStatusCode.OK, moved);
    }

    [MariaDbFact]
    public async Task APassengerWhoMakesTheRideLongerReachesAnAbsence()
    {
        var start = NextStart();
        var absence = await AddAbsenceAsync(start.AddHours(1), start.AddHours(5), $"am {start:dd.MM.yyyy} von 10:00 bis 14:00 Uhr");
        var ride = await ReadAnswerAsync(await PostAsync(Plan(start, await AddVehicleAsync(8), DriverA)));

        Assert.Equal([absence], await ReadOverlapsAsync(await AddAsync(ride.Id, Passenger("Bert") with { Startzeit = start.AddMinutes(30) }), DriverAbsent));
    }
}
