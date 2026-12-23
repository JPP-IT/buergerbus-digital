using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>The order of the passengers of a ride: by pickup time, until somebody puts them in another one.</summary>
[Trait("Bereich", "Fahrten")]
[Trait("Anforderung", "F07")]
public sealed class RideOrderApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    [MariaDbFact]
    public async Task ThePickupTimeDecidesUntilSomebodySetsAnOrder()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"), Passenger("Cora"));
        Assert.Equal(["Anna", "Bert", "Cora"], Names(ride));

        var anna = Edit(ride.Teilnehmer[0]) with { Startzeit = ride.Startzeit.AddMinutes(15) };
        var saved = await ReadAnswerAsync(await ChangeAsync(ride.Teilnehmer[0].Id, anna));

        Assert.Equal(["Bert", "Anna", "Cora"], Names(saved));
        Assert.All(saved.Teilnehmer, passenger => Assert.Null(Leg(passenger).Reihenfolge));
    }

    [MariaDbFact]
    public async Task ANewOrderChangesNothingElse()
    {
        var driver = api.Data.DriverIds[TestAccounts.FahrerA.Key];
        var ride = await CreateRideAsync(Passenger("Anna") with { HatBegleitperson = true }, Passenger("Bert"), Passenger("Cora"));
        ride = await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrerId = driver } }, ride.Id);
        await CheckOffAsync(ride.Teilnehmer[1].Id);
        var before = await ReadRideAsync(ride.Id);

        var saved = await SaveAsync(InOrder(before, "Cora", "Anna", "Bert"), ride.Id);

        AssertSameContent(before with { Teilnehmer = [At(1, before.Teilnehmer[2]), At(2, before.Teilnehmer[0]), At(3, before.Teilnehmer[1])] }, saved);
        AssertSame(saved, await ReadRideAsync(ride.Id));
        // The driver picks them up in this order, and lists show it too.
        foreach (var account in new[] { TestAccounts.DisponentA, TestAccounts.FahrerA })
        {
            var rides = await (await api.ClientAsync(account)).GetFromJsonAsync<List<FahrtenDto>>("/api/v1/rides");
            Assert.Equal(["Cora", "Anna", "Bert"], Names(rides!.Single(item => item.Id == ride.Id)));
        }
    }

    [MariaDbFact]
    public async Task TheOrderStaysWhenAPassengerIsChangedAddedOrRemoved()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"), Passenger("Cora"));
        ride = await SaveAsync(InOrder(ride, "Cora", "Anna", "Bert"), ride.Id);

        var later = Edit(ride.Teilnehmer[0]) with { Startzeit = ride.Startzeit.AddMinutes(50) };
        ride = await ReadAnswerAsync(await ChangeAsync(ride.Teilnehmer[0].Id, later));
        Assert.Equal(["Cora", "Anna", "Bert"], Names(ride));

        // Somebody new comes last, two of them by pickup time.
        await ReadAnswerAsync(await AddAsync(ride.Id, Passenger("Emil") with { Startzeit = ride.Startzeit.AddMinutes(5) }));
        ride = await ReadAnswerAsync(await AddAsync(ride.Id, Passenger("Dora") with { Startzeit = ride.Startzeit }));
        Assert.Equal(["Cora", "Anna", "Bert", "Dora", "Emil"], Names(ride));

        ride = await ReadAnswerAsync(await RemoveAsync(ride.Teilnehmer[1].Id));
        Assert.Equal(["Cora", "Bert", "Dora", "Emil"], Names(ride));
        Assert.Equal(["Cora", "Bert", "Dora", "Emil"], Names(await SaveAsync(Edit(ride), ride.Id)));
    }

    [MariaDbFact]
    public async Task AFailedChangeKeepsTheOrder()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        ride = await SaveAsync(InOrder(ride, "Bert", "Anna"), ride.Id);

        using var response = await api.WithoutLogEntryAsync("Updated", () => PutAsync(InOrder(ride, "Anna", "Bert"), ride.Id));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        AssertSame(ride, await ReadRideAsync(ride.Id));
    }

    // Both ways belong to the same passenger.
    [MariaDbFact]
    public async Task TheWayBackHasTheSamePlace()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        var form = Edit(ride);
        var back = new CreateRueckfahrtDto("Testziel", "Abholstelle Anna", ride.Startzeit.AddMinutes(60), null);
        ride = await SaveAsync(form with { Teilnehmer = [form.Teilnehmer[0] with { Rueckfahrt = back }, form.Teilnehmer[1]] }, ride.Id);

        ride = await SaveAsync(InOrder(ride, "Bert", "Anna"), ride.Id);

        Assert.Equal([2, 2], ride.Teilnehmer[1].Teilstrecken.Select(leg => leg.Reihenfolge));
    }

    [MariaDbFact]
    public async Task AnotherOrderOnOneDateIsAChangeOfThatDate()
    {
        var series = await SeriesOfThreeAsync();
        var second = series[1];

        // The order they are in anyway is none.
        Assert.False((await SaveAsync(InOrder(second, "Anna", "Bert", "Cora"), second.Id)).SerieEinzelnGeaendert);
        Assert.True((await SaveAsync(InOrder(second, "Bert", "Anna", "Cora"), second.Id)).SerieEinzelnGeaendert);

        Assert.Equal(["Anna Bert Cora", "Bert Anna Cora", "Anna Bert Cora"], await OrdersAsync(series));
    }

    [MariaDbFact]
    public async Task AnotherOrderOfTheSeriesIsTheOneOfEveryDateFromThenOn()
    {
        var series = await SeriesOfThreeAsync(count: 4);
        // Somebody rides along only on the third date and is picked up first there.
        await ReadAnswerAsync(await AddAsync(series[2].Id, Passenger("Emil") with { Startzeit = series[2].Startzeit }));

        await ChangeSeriesAsync(series[1], InOrder(series[1], "Cora", "Anna", "Bert"), includeChanged: true);

        Assert.Equal(["Anna Bert Cora", "Cora Anna Bert", "Cora Anna Bert Emil", "Cora Anna Bert"], await OrdersAsync(series));
    }

    [MariaDbFact]
    public async Task AnotherChangeOfTheSeriesKeepsTheOrderOfEachDate()
    {
        var series = await SeriesOfThreeAsync();
        await SaveAsync(InOrder(series[1], "Bert", "Anna", "Cora"), series[1].Id);
        var form = InOrder(series[0], "Anna", "Bert", "Cora");
        var dora = Passenger("Dora") with { Startzeit = series[0].Startzeit.AddMinutes(25), Reihenfolge = 4 };

        // The form numbers everybody, but only Dora is new, and Cora leaves.
        await ChangeSeriesAsync(series[0], form with
        {
            Teilnehmer = [form.Teilnehmer[0] with { Startzeit = series[0].Startzeit.AddMinutes(5) }, form.Teilnehmer[1], dora with { Reihenfolge = 3 }]
        }, includeChanged: true);

        Assert.Equal(["Anna Bert Dora", "Bert Anna Dora", "Anna Bert Dora"], await OrdersAsync(series));
    }

    [MariaDbFact]
    public async Task SomebodyNewInBetweenIsThereOnEveryDate()
    {
        var series = await SeriesOfThreeAsync();
        var form = InOrder(series[0], "Anna", "Bert", "Cora");
        var dora = Passenger("Dora") with { Startzeit = series[0].Startzeit.AddMinutes(25), Reihenfolge = 2 };

        await ChangeSeriesAsync(series[0], form with
        {
            Teilnehmer = [form.Teilnehmer[0], dora, form.Teilnehmer[1] with { Reihenfolge = 3 }, form.Teilnehmer[2] with { Reihenfolge = 4 }]
        });

        Assert.Equal(["Anna Dora Bert Cora", "Anna Dora Bert Cora", "Anna Dora Bert Cora"], await OrdersAsync(series));
    }

    [MariaDbFact]
    public async Task ANewSeriesHasTheOrderOfTheFormOnEveryDate()
    {
        var series = await SeriesOfThreeAsync(order: [3, 1, 2]);

        Assert.Equal(["Bert Cora Anna", "Bert Cora Anna", "Bert Cora Anna"], await OrdersAsync(series));
    }

    // The passengers used to be numbered as they were entered, which nobody ever saw.
    [MariaDbFact]
    public async Task OldRidesStayInTheOrderOfTheirPickupTimes()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(TestDatabase.CreateIsolatedConnectionString(), ServerVersion.Parse("11.0.0-mariadb"))
            .Options;
        await using var database = new AppDbContext(options);

        try
        {
            await database.GetService<IMigrator>().MigrateAsync("20261222212734_AddBlockedPeriods");
            var start = new DateTime(2026, 6, 1, 9, 0, 0);
            await database.Database.ExecuteSqlAsync($"SET FOREIGN_KEY_CHECKS = 0; INSERT INTO Teilstrecken (Abholadresse, Zieladresse, Art, Startzeit, Reihenfolge, FahrtId) VALUES ('Ab', 'An', 0, {start}, 2, 1), ('Ab', 'An', 0, {start.AddMinutes(10)}, 1, 1), ('Ab', 'An', 0, NULL, NULL, 1); SET FOREIGN_KEY_CHECKS = 1");

            await database.Database.MigrateAsync();

            Assert.Equal([null, null, null], await database.Teilstrecken.IgnoreQueryFilters().Select(leg => leg.Reihenfolge).ToListAsync());
        }
        finally
        {
            await database.Database.EnsureDeletedAsync();
        }
    }

    private static TeilstreckeDto Leg(FahrtTeilnehmerDto passenger) => passenger.Teilstrecken[0];

    private static FahrtTeilnehmerDto At(int place, FahrtTeilnehmerDto passenger)
        => passenger with { Teilstrecken = [.. passenger.Teilstrecken.Select(leg => leg with { Reihenfolge = place })] };

    private static IEnumerable<string> Names(FahrtenDto ride) => ride.Teilnehmer.Select(passenger => passenger.Vorname);

    // As the form sends it after somebody has moved the passengers.
    private static UpdateFahrtRequest InOrder(FahrtenDto ride, params string[] names)
    {
        var form = Edit(ride);
        return form with { Teilnehmer = [.. form.Teilnehmer.Select(passenger => passenger with { Reihenfolge = Array.IndexOf(names, passenger.Vorname) + 1 })] };
    }

    private async Task<List<FahrtenDto>> SeriesOfThreeAsync(int count = 3, int?[]? order = null)
    {
        var request = Request(NextStart().AddYears(40), [.. new[] { "Anna", "Bert", "Cora" }.Select((name, index) => Passenger(name) with { Reihenfolge = order?[index] })]);
        using var response = await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/ride-series?confirmOverlaps=true",
            new CreateFahrtSerieRequest(request.Fahrt, request.Teilnehmer, new SerienRegelDto(SerienRegel.Monatlich, Anzahl: count)));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return [.. (await response.Content.ReadFromJsonAsync<FahrtSerieDto>())!.Fahrten.OrderBy(ride => ride.Datum)];
    }

    private async Task ChangeSeriesAsync(FahrtenDto ride, UpdateFahrtRequest form, bool includeChanged = false)
    {
        using var response = await (await DispatcherAsync()).PutAsJsonAsync($"/api/v1/rides/{ride.Id}/series?confirmOverlaps=true",
            new UpdateFahrtSerieRequest(form.Fahrt, form.Teilnehmer, includeChanged));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
    }

    private async Task<List<string>> OrdersAsync(List<FahrtenDto> rides)
    {
        var orders = new List<string>();
        foreach (var ride in rides)
            orders.Add(string.Join(' ', Names(await ReadRideAsync(ride.Id))));
        return orders;
    }
}
