using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// The calendar asks for the days it shows, and gets the rides of these days and no others.
[Trait("Anforderung", "F10")]
public sealed class RidePeriodApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    private static int lastMonth;

    // The first day of a month nobody else in this class plans in.
    private static DateTime NextMonth() => new DateTime(2040, 1, 1).AddMonths(2 * Interlocked.Increment(ref lastMonth));

    [MariaDbFact]
    public async Task BothDaysOfThePeriodAreIncluded()
    {
        var day = NextMonth().AddDays(9);
        var rides = new List<int>();
        foreach (var start in new[] { day.AddMinutes(-1), day, day.AddDays(2).AddHours(23).AddMinutes(59), day.AddDays(3) })
            rides.Add(await PlanAsync(start));

        Assert.Equal(rides[1..3], await ReadIdsAsync(day, day.AddDays(2)));
        Assert.Equal([rides[1]], await ReadIdsAsync(day, day));
        Assert.Empty(await ReadIdsAsync(day.AddDays(1), day.AddDays(1)));
    }

    [MariaDbFact]
    public async Task ARentalOfSeveralDaysBelongsToEachOfThem()
    {
        var first = NextMonth().AddDays(9);
        var rental = await PlanAsync(first.AddHours(9), first.AddDays(3));

        foreach (var (from, to, listed) in new[] { (-5, -1, false), (-5, 0, true), (1, 2, true), (3, 9, true), (4, 9, false), (-5, 9, true) })
            Assert.Equal(listed ? [rental] : [], await ReadIdsAsync(first.AddDays(from), first.AddDays(to)));
    }

    // A calendar that has been in use for years answers as fast and as briefly as a new one.
    [MariaDbTheory]
    [InlineData("admin.a")]
    [InlineData("disponent.a")]
    [InlineData("fahrer.a")]
    public async Task TheAnswerForAMonthDoesNotGrowWithTheHistory(string accountKey)
    {
        var client = await api.ClientAsync(TestAccounts.ByKey(accountKey));
        var month = NextMonth();
        await PlanAsync(month.AddDays(4).AddHours(9));
        var paths = new[] { CalendarPaths.Rides(month, month.AddMonths(1).AddDays(-1)), CalendarPaths.Occupancy(month, month.AddMonths(1).AddDays(-1)) };
        var before = await Task.WhenAll(paths.Select(client.GetStringAsync));

        for (var year = 1; year <= 10; year++)
        {
            await PlanAsync(month.AddYears(-year).AddDays(4).AddHours(9));
            await PlanAsync(month.AddYears(-year).AddDays(4).AddHours(12), month.AddYears(-year).AddDays(6));
        }

        Assert.Equal(before, await Task.WhenAll(paths.Select(client.GetStringAsync)));
        Assert.All(before, answer => Assert.StartsWith("[{", answer));
    }

    [MariaDbFact]
    public async Task ThePeriodDoesNotShowAnybodyMoreThanBefore()
    {
        var day = NextMonth().AddDays(9);
        var published = await PlanAsync(day.AddHours(9));
        var draft = await PlanAsync(day.AddHours(10), status: "Gespeichert");
        var passenger = "Testgast";

        Assert.Equal([published, draft], await ReadIdsAsync(day, day, TestAccounts.DisponentA));
        Assert.Equal([published, draft], await ReadIdsAsync(day, day, TestAccounts.AdminA));
        Assert.Equal([published], await ReadIdsAsync(day, day, TestAccounts.FahrerA));
        Assert.Empty(await ReadIdsAsync(day, day, TestAccounts.DisponentB));
        Assert.Empty(await ReadIdsAsync(day, day, TestAccounts.FahrerB));

        Assert.Contains(passenger, await (await DispatcherAsync()).GetStringAsync(CalendarPaths.Rides(day)));
        Assert.DoesNotContain(passenger, await (await api.ClientAsync(TestAccounts.FahrerA)).GetStringAsync(CalendarPaths.Rides(day)));
    }

    [MariaDbTheory]
    [InlineData("", "from und to")]
    [InlineData("from=2030-07-15", "from und to")]
    [InlineData("to=2030-07-15", "from und to")]
    [InlineData("from=2030-07-16&to=2030-07-15", "nicht vor dem Beginn")]
    [InlineData("from=2030-01-01&to=2031-01-02", "höchstens 366 Tage")]
    [InlineData("from=15.07.2030&to=16.07.2030", null)]
    public async Task APeriodIsRequiredAndHasToMakeSense(string query, string? reason)
    {
        var dispatcher = await DispatcherAsync();

        await AssertRefusedAsync(HttpStatusCode.BadRequest, reason ?? "", await dispatcher.GetAsync($"/api/v1/rides?{query}"));

        // The occupancy may go on without an end, the form for a rental needs it like this.
        if (query != "from=2030-07-15")
            await AssertRefusedAsync(HttpStatusCode.BadRequest, reason ?? "", await dispatcher.GetAsync($"/api/v1/vehicles/occupancy?{query}"));
    }

    [MariaDbTheory]
    [InlineData("from=2030-01-01&to=2031-01-01")]
    [InlineData("from=0001-01-01&to=0001-01-01")]
    [InlineData("from=9999-01-01&to=9999-12-31")]
    public async Task PeriodsUpToTheLimitsWork(string query)
    {
        var dispatcher = await DispatcherAsync();

        foreach (var list in new[] { "rides", "vehicles/occupancy" })
        {
            using var response = await dispatcher.GetAsync($"/api/v1/{list}?{query}");
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        }
    }

    // Guests learn nothing about the list, not even how to ask for it.
    [MariaDbFact]
    public async Task GuestsAreRefusedBeforeThePeriodIsRead()
    {
        using var response = await (await api.ClientAsync(TestAccounts.GastA)).GetAsync("/api/v1/rides");

        await ApiAssert.StatusAsync(HttpStatusCode.Forbidden, response);
    }

    [MariaDbFact]
    public async Task ThePeriodOfTheOccupancyCountsEveryTimeThatReachesIntoIt()
    {
        var vehicle = await AddVehicleAsync(8);
        var day = NextMonth().AddDays(9);
        var starts = new Dictionary<string, DateTime>
        {
            ["endet am Vortag"] = day.AddHours(-3),
            ["endet um Mitternacht"] = day.AddHours(-2),
            ["über Mitternacht"] = day.AddHours(-1),
            ["am Tag"] = day.AddHours(9),
            ["beginnt am Folgetag"] = day.AddDays(1)
        };
        foreach (var start in starts.Values)
            await PlanAsync(start, vehicleId: vehicle);
        var rental = day.AddDays(-20).AddHours(9);
        await PlanAsync(rental, day.AddDays(1), vehicle);
        await PlanAsync(day.AddDays(-20).AddHours(10), day.AddDays(-1), vehicle);

        Assert.Equal([rental, starts["über Mitternacht"], starts["am Tag"]], await ReadOccupiedFromAsync(vehicle, CalendarPaths.Occupancy(day)));
        Assert.Equal([rental, starts["über Mitternacht"], starts["am Tag"], starts["beginnt am Folgetag"]],
            await ReadOccupiedFromAsync(vehicle, $"/api/v1/vehicles/occupancy?from={day:yyyy-MM-dd}"));
    }

    [MariaDbFact]
    public async Task ABlockedVehicleIsTakenOnlyOnTheDaysAskedFor()
    {
        var vehicle = await AddVehicleAsync(8);
        var day = NextMonth().AddDays(9);
        await api.WithDbAsync(async db =>
        {
            foreach (var (from, to) in new[]
            {
                (day.AddDays(-3), day), (day.AddDays(-1), day.AddHours(1)), (day.AddHours(9), day.AddHours(12)), (day.AddDays(1), day.AddDays(2))
            })
                db.Sperrzeiten.Add(new Models.Sperrzeit { InitiativeId = api.Data.InitiativeA, FahrzeugId = vehicle, Von = from, Bis = to, Grund = "Testwerkstatt" });
            return await db.SaveChangesAsync();
        });

        Assert.Equal([day.AddDays(-1), day.AddHours(9)], await ReadOccupiedFromAsync(vehicle, CalendarPaths.Occupancy(day)));
        Assert.Equal([day.AddDays(-1), day.AddHours(9), day.AddDays(1)], await ReadOccupiedFromAsync(vehicle, $"/api/v1/vehicles/occupancy?from={day:yyyy-MM-dd}"));
    }

    // The planned end of a ride without one comes from its passengers, so the server cannot leave it to the database.
    [MariaDbFact]
    public async Task ARideWithoutAnEndOccupiesTheVehicleAsLongAsItsPassengersNeed()
    {
        var vehicle = await AddVehicleAsync(8);
        var day = NextMonth().AddDays(9);
        var start = day.AddHours(-3);
        var request = Request(start, Passenger("Anna"));
        request = request with
        {
            Fahrt = request.Fahrt with { Endzeit = null, FahrzeugId = vehicle },
            Teilnehmer = [request.Teilnehmer[0] with { Endzeit = day.AddMinutes(30) }]
        };
        await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", request));

        Assert.Equal([start], await ReadOccupiedFromAsync(vehicle, CalendarPaths.Occupancy(day)));
        Assert.Empty(await ReadOccupiedFromAsync(vehicle, CalendarPaths.Occupancy(day.AddDays(1))));
    }

    [Fact]
    public void APeriodStartsWithTheFirstDayAndEndsAfterTheLastOne()
    {
        Assert.Null(CalendarPeriod.Read(new DateOnly(2030, 2, 1), new DateOnly(2030, 2, 28), out var february));
        Assert.Equal((new DateTime(2030, 2, 1), new DateTime(2030, 3, 1)), (february.Start, february.End));

        Assert.Null(CalendarPeriod.ReadOpenEnded(new DateOnly(2030, 2, 1), null, out var open));
        Assert.Equal((new DateTime(2030, 2, 1), DateTime.MaxValue), (open.Start, open.End));
    }

    /// <summary>With a last day it is a rental, otherwise a ride of two hours.</summary>
    private Task<int> PlanAsync(DateTime start, DateTime? lastDay = null, int? vehicleId = null, string status = "Offen") => api.WithDbAsync(async db =>
    {
        // Straight into the database: the rules for planning, for example about overlaps, do not matter here.
        var template = await db.Fahrten.AsNoTracking().SingleAsync(ride => ride.Id == api.Data.RideA1);
        var ride = new Models.Fahrten
        {
            Titel = "Testfahrt", Datum = start.Date, DatumBis = lastDay, Zielort = "Testziel", Fahrttyp = lastDay is null ? "standard" : "rental",
            Startzeit = start, Endzeit = lastDay is null ? start.AddHours(2) : null, Status = lastDay is null ? status : "Vermietung", AngelegtAm = DateTime.UtcNow,
            AngelegtVonUserId = template.AngelegtVonUserId, InitiativeId = api.Data.InitiativeA, FahrzeugId = vehicleId ?? api.Data.VehicleA,
            Teilnehmer = [new Models.FahrtTeilnehmer { Vorname = "Testgast", Nachname = "Mitfahrt" }]
        };
        db.Fahrten.Add(ride);
        await db.SaveChangesAsync();
        return ride.Id;
    });

    private async Task<List<int>> ReadIdsAsync(DateTime from, DateTime to, TestAccount? account = null)
        => [.. (await (await api.ClientAsync(account ?? TestAccounts.DisponentA)).GetFromJsonAsync<List<FahrtenDto>>(CalendarPaths.Rides(from, to)))!.Select(ride => ride.Id)];

    private async Task<List<DateTime>> ReadOccupiedFromAsync(int vehicleId, string path)
        => [.. (await (await api.ClientAsync(TestAccounts.GastA)).GetFromJsonAsync<List<FahrzeugBelegungDto>>(path))!
            .Where(entry => entry.FahrzeugId == vehicleId).Select(entry => entry.Von)];
}
