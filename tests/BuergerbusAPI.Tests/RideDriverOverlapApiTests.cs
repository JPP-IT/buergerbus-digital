using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// A driver who takes a ride, or is assigned to one, is asked first when they are planned elsewhere or absent at that
// time. Confirmed, the ride is taken anyway.
[Trait("Anforderung", "F18")]
public sealed class RideDriverOverlapApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    private sealed record Driver(int Id, HttpClient Client);

    // An account of its own for each test, so that the rides of the others do not count.
    private async Task<Driver> CreateDriverAsync()
    {
        var (userId, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var id = await api.WithDbAsync(db => db.Fahrer.Where(driver => driver.BenutzerId == userId).Select(driver => driver.Id).SingleAsync());
        return new Driver(id, await api.LoginAsync(email, SeededApiFixture.Password));
    }

    // Without an end of its own the ride takes the default hour after the departure.
    private async Task<FahrtenDto> PlanAsync(DateTime departure, int? driverId = null, int? vehicleId = null, string? tour = null, string status = "Offen", string type = "standard")
        => await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides?confirmOverlaps=true", new CreateFahrtRequest(
            new FahrtMetaDto("Testfahrt", departure.Date, type == "rental" ? departure.Date : null, "Testziel", type, departure, null, null, status, driverId, vehicleId ?? await AddVehicleAsync(8), null, tour),
            type == "rental" ? [] : [Passenger("Ada") with { Startzeit = departure }])));

    private Task AddAbsenceAsync(int driverId, DateTime from, DateTime to) => api.WithDbAsync(db =>
    {
        db.Abwesenheiten.Add(new Abwesenheit { FahrerId = driverId, InitiativeId = api.Data.InitiativeA, Von = from, Bis = to, Art = AbwesenheitsArt.Urlaub });
        return db.SaveChangesAsync();
    });

    private static Task<HttpResponseMessage> RegisterAsync(Driver driver, int rideId, bool confirm = false)
        => driver.Client.PostAsync($"/api/v1/rides/{rideId}/self-registration{(confirm ? "?confirmOverlaps=true" : "")}", null);

    private async Task AssertTakenAsync(HttpResponseMessage response, int rideId, int driverId)
    {
        using (response)
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.Equal(driverId, (await ReadRideAsync(rideId)).FahrerId);
    }

    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADriverWithAnotherRideAtThatTimeTakesItOnlyWhenConfirmed(bool isSelf)
    {
        var driver = await CreateDriverAsync();
        var start = NextStart();
        // Also in the same vehicle, where the planner is told about the vehicle and not about the driver.
        var vehicle = await AddVehicleAsync(8);
        var first = await PlanAsync(start, driver.Id, vehicle);
        var second = await PlanAsync(start.AddMinutes(30), vehicleId: vehicle);
        Task<HttpResponseMessage> TakeAsync(bool confirm) => isSelf ? RegisterAsync(driver, second.Id, confirm)
            : AssignAsync(second.Id, $"driver/{driver.Id}{(confirm ? "?confirmOverlaps=true" : "")}");

        var overlaps = await ReadOverlapsAsync(await TakeAsync(false),
            isSelf ? "Du bist in diesem Zeitraum bereits eingeplant." : "Der ausgewählte Fahrer ist in diesem Zeitraum bereits eingeplant.");

        Assert.Equal([new RideOverlapDto("Fahrer",
            $"{(isSelf ? "Du bist" : "Der Fahrer ist")} am {start:dd.MM.yyyy} von 09:00 bis 10:00 Uhr schon für eine andere Fahrt eingeplant.",
            first.Id, start, start.AddHours(1))], overlaps);
        var unchanged = await ReadRideAsync(second.Id);
        Assert.Equal((null, "Offen", second.Version), (unchanged.FahrerId, unchanged.Status, unchanged.Version));

        await AssertTakenAsync(await TakeAsync(true), second.Id, driver.Id);
    }

    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAbsentDriverTakesARideOnlyWhenConfirmed(bool isSelf)
    {
        var driver = await CreateDriverAsync();
        var start = NextStart();
        await AddAbsenceAsync(driver.Id, start.Date, start.Date.AddDays(1));
        var ride = await PlanAsync(start);
        Task<HttpResponseMessage> TakeAsync(bool confirm) => isSelf ? RegisterAsync(driver, ride.Id, confirm)
            : AssignAsync(ride.Id, $"driver/{driver.Id}{(confirm ? "?confirmOverlaps=true" : "")}");

        var overlaps = await ReadOverlapsAsync(await TakeAsync(false),
            isSelf ? "Du bist in diesem Zeitraum abwesend." : "Der ausgewählte Fahrer ist in diesem Zeitraum abwesend.");

        Assert.Equal([new RideOverlapDto("Abwesenheit", $"{(isSelf ? "Du bist" : "Der Fahrer ist")} am {start:dd.MM.yyyy} abwesend (Urlaub).",
            null, start.Date, start.Date.AddDays(1))], overlaps);
        Assert.Null((await ReadRideAsync(ride.Id)).FahrerId);

        await AssertTakenAsync(await TakeAsync(true), ride.Id, driver.Id);
    }

    [MariaDbFact]
    public async Task NothingIsAskedWithoutAnOverlap()
    {
        var driver = await CreateDriverAsync();
        var start = NextStart();
        var vehicle = await AddVehicleAsync(8);
        // Directly before and after, an absence that begins with the end, a draft, and the vehicle in another ride.
        await PlanAsync(start.AddHours(-1), driver.Id);
        await PlanAsync(start.AddHours(1), driver.Id);
        await AddAbsenceAsync(driver.Id, start.AddHours(1), start.AddHours(5));
        await PlanAsync(start, driver.Id, status: "Gespeichert");
        await PlanAsync(start, (await CreateDriverAsync()).Id, vehicle);
        var cancelled = await PlanAsync(start, driver.Id);
        await api.WithDbAsync(db => db.Fahrten.Where(ride => ride.Id == cancelled.Id).ExecuteUpdateAsync(set => set.SetProperty(ride => ride.Status, "Storniert")));

        var ride = await PlanAsync(start, vehicleId: vehicle);
        await AssertTakenAsync(await RegisterAsync(driver, ride.Id), ride.Id, driver.Id);
        // Tapped twice: the ride does not overlap with itself.
        await AssertTakenAsync(await RegisterAsync(driver, ride.Id), ride.Id, driver.Id);

        using (var left = await driver.Client.DeleteAsync($"/api/v1/rides/{ride.Id}/self-registration"))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, left);
        await AssertTakenAsync(await AssignAsync(ride.Id, $"driver/{driver.Id}"), ride.Id, driver.Id);
    }

    [MariaDbFact]
    public async Task ThePassengersDecideHowLongBothRidesTake()
    {
        var driver = await CreateDriverAsync();
        var start = NextStart();
        var first = await PlanAsync(start, driver.Id);
        // Brought back until 11:30, although the ride has no end.
        using (var added = await AddAsync(first.Id, Passenger("Bert") with { Startzeit = start.AddMinutes(30), Endzeit = start.AddMinutes(150) }))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, added);
        var second = await PlanAsync(start.AddHours(2));

        var overlap = Assert.Single(await ReadOverlapsAsync(await RegisterAsync(driver, second.Id)));

        Assert.Equal((first.Id, start, start.AddMinutes(150)), (overlap.FahrtId, overlap.Startzeit, overlap.Ende));
    }

    // The other way round: the ride that is taken is the long one and reaches what the driver has later that day.
    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALongRideReachesWhatTheDriverHasLater(bool isSelf)
    {
        var driver = await CreateDriverAsync();
        var start = NextStart();
        var later = await PlanAsync(start.AddHours(2), driver.Id);
        await AddAbsenceAsync(driver.Id, start.AddMinutes(135), start.AddHours(5));
        var ride = await PlanAsync(start);
        using (var added = await AddAsync(ride.Id, Passenger("Bert") with { Startzeit = start.AddMinutes(30), Endzeit = start.AddMinutes(150) }))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, added);

        var overlaps = await ReadOverlapsAsync(isSelf ? await RegisterAsync(driver, ride.Id) : await AssignAsync(ride.Id, $"driver/{driver.Id}"),
            isSelf ? "Du bist in diesem Zeitraum bereits eingeplant." : "Der ausgewählte Fahrer ist in diesem Zeitraum bereits eingeplant.");

        Assert.Equal([(RideConflictService.Driver, later.Id), (RideConflictService.Absence, null)], overlaps.Select(overlap => (overlap.Art, overlap.FahrtId)));
    }

    [MariaDbFact]
    public async Task ATourHasOneDriver()
    {
        var (driver, colleague) = (await CreateDriverAsync(), await CreateDriverAsync());
        var start = NextStart();
        var vehicle = await AddVehicleAsync(8);
        var first = await PlanAsync(start, driver.Id, vehicle, "Vormittag");
        var second = await PlanAsync(start.AddMinutes(30), null, vehicle, " vormittag ");

        // Somebody else drives the vehicle at that time.
        var overlap = Assert.Single(await ReadOverlapsAsync(await RegisterAsync(colleague, second.Id), "In derselben Tour ist schon ein anderer Fahrer eingeplant."));
        Assert.Equal(("Fahrzeug", first.Id, $"In derselben Tour ist am {start:dd.MM.yyyy} von 09:00 bis 10:00 Uhr ein anderer Fahrer eingeplant."),
            (overlap.Art, overlap.FahrtId, overlap.Hinweis));
        await ReadOverlapsAsync(await AssignAsync(second.Id, $"driver/{colleague.Id}"), "In derselben Tour ist schon ein anderer Fahrer eingeplant.");

        // The driver of the tour takes the next ride of it without a question.
        await AssertTakenAsync(await RegisterAsync(driver, second.Id), second.Id, driver.Id);
    }

    // Whoever comes second is asked, no matter whether the driver of the other ride took it or was assigned to it.
    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoDriversOfOneTourAtTheSameMomentAreNoticed(bool isSelf)
    {
        var (driver, colleague) = (await CreateDriverAsync(), await CreateDriverAsync());
        for (var round = 0; round < 5; round++)
        {
            var (start, vehicle) = (NextStart(), await AddVehicleAsync(8));
            var (first, second) = (await PlanAsync(start, null, vehicle, "Vormittag"), await PlanAsync(start, null, vehicle, "Vormittag"));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], await TogetherAsync(RegisterAsync(driver, first.Id),
                isSelf ? RegisterAsync(colleague, second.Id) : AssignAsync(second.Id, $"driver/{colleague.Id}")));
        }
    }

    [MariaDbFact]
    public async Task ARideWithoutAVehicleIsCheckedToo()
    {
        var driver = await CreateDriverAsync();
        var start = NextStart();
        var first = await PlanAsync(start, driver.Id);
        // The vehicles of these two have been deleted. The other one is not a ride of the driver.
        var (second, other) = (await PlanAsync(start), await PlanAsync(start));
        await api.WithDbAsync(db => db.Fahrten.Where(ride => ride.Id == second.Id || ride.Id == other.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(ride => ride.FahrzeugId, (int?)null)));

        Assert.Equal([first.Id], (await ReadOverlapsAsync(await RegisterAsync(driver, second.Id))).Select(item => item.FahrtId));
    }

    // The other ride began the evening before. The passenger is brought home after midnight, and the ride has no end.
    [MariaDbFact]
    public async Task ARidePastMidnightReachesTheNextDay()
    {
        var driver = await CreateDriverAsync();
        var day = NextStart().Date;
        var late = await PlanAsync(day.AddHours(23), driver.Id);
        using (var added = await AddAsync(late.Id, Passenger("Bert") with { Startzeit = day.AddHours(23), Endzeit = day.AddHours(25) }))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, added);
        var (early, later) = (await PlanAsync(day.AddHours(24.5)), await PlanAsync(day.AddHours(25)));

        var overlap = Assert.Single(await ReadOverlapsAsync(await RegisterAsync(driver, early.Id), "Du bist in diesem Zeitraum bereits eingeplant."));

        Assert.Equal((late.Id, day.AddHours(23), day.AddHours(25)), (overlap.FahrtId, overlap.Startzeit, overlap.Ende));
        await AssertTakenAsync(await RegisterAsync(driver, later.Id), later.Id, driver.Id);
    }

    // Duty times say when somebody usually drives. They never stand against a ride (F04).
    [MariaDbFact]
    public async Task ARideOutsideTheDutyTimesIsTakenWithoutAQuestion()
    {
        var driver = await CreateDriverAsync();
        var start = NextStart();
        using (var entered = await driver.Client.PostAsJsonAsync($"/api/v1/drivers/{driver.Id}/duty-times", new CreateDienstzeitenRequest([1, 2, 3, 4, 5, 6, 7], new(14, 0), new(18, 0))))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, entered);
        var ride = await PlanAsync(start);

        await AssertTakenAsync(await RegisterAsync(driver, ride.Id), ride.Id, driver.Id);
    }

    // At the same moment the disposition plans the driver elsewhere, or an absence is entered. The question must not be left out.
    [MariaDbTheory]
    [InlineData(RideConflictService.Driver)]
    [InlineData(RideConflictService.Absence)]
    public async Task WhatIsEnteredAtTheSameMomentCountsToo(string kind)
    {
        var driver = await CreateDriverAsync();
        var start = NextStart();
        var (first, second) = (await PlanAsync(start), await PlanAsync(start));

        using var answer = await api.WithDbAsync(async db =>
        {
            await using var other = await db.Database.BeginTransactionAsync();
            if (kind == RideConflictService.Driver)
            {
                await RideOccupancyService.LockDriverAsync(db, driver.Id);
                await db.Fahrten.Where(ride => ride.Id == first.Id).ExecuteUpdateAsync(set => set.SetProperty(ride => ride.FahrerId, driver.Id));
            }
            else
            {
                // As in AbwesenheitEndpoints.LockAsync.
                await db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = (SELECT BenutzerId FROM Fahrer WHERE Id = {driver.Id}) FOR UPDATE");
                db.Abwesenheiten.Add(new Abwesenheit { FahrerId = driver.Id, InitiativeId = api.Data.InitiativeA, Von = start, Bis = start.AddHours(1), Art = AbwesenheitsArt.Urlaub });
                await db.SaveChangesAsync();
            }

            var request = RegisterAsync(driver, second.Id);
            await SeededApiFixture.SomebodyWaitsAsync(db);
            await other.CommitAsync();
            return await request;
        });

        Assert.Equal([kind], (await ReadOverlapsAsync(answer)).Select(overlap => overlap.Art));
        Assert.Null((await ReadRideAsync(second.Id)).FahrerId);
    }

    // Without an end the last passenger decides how long the driver is needed. Whoever adds one is asked as well.
    [MariaDbFact]
    public async Task ARideTakenWhileAnotherOneGetsLongerCountsToo()
    {
        var driver = await CreateDriverAsync();
        var start = NextStart();
        var (first, second) = (await PlanAsync(start, driver.Id), await PlanAsync(start.AddHours(3)));

        using var answer = await api.WithDbAsync(async db =>
        {
            await using var taking = await db.Database.BeginTransactionAsync();
            await RideOccupancyService.LockDriverAsync(db, driver.Id, isTaking: true);
            await db.Fahrten.Where(ride => ride.Id == second.Id).ExecuteUpdateAsync(set => set.SetProperty(ride => ride.FahrerId, driver.Id));

            var request = AddAsync(first.Id, Passenger("Bert") with { Startzeit = start.AddHours(3), Endzeit = start.AddHours(4) });
            await SeededApiFixture.SomebodyWaitsAsync(db);
            await taking.CommitAsync();
            return await request;
        });

        Assert.Contains(RideConflictService.Driver, (await ReadOverlapsAsync(answer)).Select(overlap => overlap.Art));
    }

    // With two devices. Whichever comes second is asked.
    [MariaDbFact]
    public async Task OfTwoRidesAtTheSameMomentOneIsAskedAbout()
    {
        var driver = await CreateDriverAsync();
        for (var round = 0; round < 5; round++)
        {
            var start = NextStart();
            var (first, second) = (await PlanAsync(start), await PlanAsync(start));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], await TogetherAsync(RegisterAsync(driver, first.Id), RegisterAsync(driver, second.Id)));

            Assert.Single(new[] { (await ReadRideAsync(first.Id)).FahrerId, (await ReadRideAsync(second.Id)).FahrerId }, id => id == driver.Id);
        }
    }

    [MariaDbFact]
    public async Task TheVersionAndTheOtherDriverComeBeforeTheOverlap()
    {
        var (driver, colleague) = (await CreateDriverAsync(), await CreateDriverAsync());
        var start = NextStart();
        await PlanAsync(start, driver.Id);
        var ride = await PlanAsync(start);
        var path = $"/api/v1/rides/{ride.Id}/self-registration?confirmOverlaps=true&version={ride.Version}";

        // Changed after the question: the confirmation was for the ride as it was before.
        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Bemerkung = "Geändert" } }, ride.Id);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "inzwischen geändert", await driver.Client.PostAsync(path, null));
        await AssertTakenAsync(await RegisterAsync(colleague, ride.Id), ride.Id, colleague.Id);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "schon jemand anderes übernommen", await RegisterAsync(driver, ride.Id, confirm: true));
    }
}
