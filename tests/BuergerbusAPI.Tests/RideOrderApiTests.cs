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

/// <summary>
/// The order of the passengers of a ride: by pickup time. Somebody can put them in another one, which counts until a
/// pickup time changes or somebody joins.
/// </summary>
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
        var day = $"{ride.Datum:yyyy-MM-dd}";
        foreach (var account in new[] { TestAccounts.DisponentA, TestAccounts.FahrerA })
        {
            var rides = await (await api.ClientAsync(account)).GetFromJsonAsync<List<FahrtenDto>>($"/api/v1/rides?from={day}&to={day}");
            Assert.Equal(["Cora", "Anna", "Bert"], Names(rides!.Single(item => item.Id == ride.Id)));
        }
    }

    [MariaDbFact]
    public async Task TheOrderStaysWhileThePickupTimesDo()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"), Passenger("Cora"), Passenger("Dora"));
        ride = await SaveAsync(InOrder(ride, "Cora", "Anna", "Dora", "Bert"), ride.Id);

        var phone = Edit(ride.Teilnehmer[0]) with { Telefonnummer = "+49 000 222", Endzeit = ride.Startzeit.AddMinutes(50) };
        ride = await ReadAnswerAsync(await ChangeAsync(ride.Teilnehmer[0].Id, phone));
        Assert.Equal(["Cora", "Anna", "Dora", "Bert"], Names(ride));

        ride = await ReadAnswerAsync(await RemoveAsync(ride.Teilnehmer[1].Id));
        Assert.Equal(["Cora", "Dora", "Bert"], Names(ride));

        // On another day everybody is picked up at the same time of the day.
        var form = Edit(ride);
        form = form with
        {
            Fahrt = form.Fahrt with { Datum = form.Fahrt.Datum.AddYears(5), Startzeit = form.Fahrt.Startzeit.AddYears(5), Endzeit = form.Fahrt.Endzeit?.AddYears(5) },
            Teilnehmer = [.. form.Teilnehmer.Select(passenger => passenger with { Startzeit = passenger.Startzeit?.AddYears(5), Endzeit = passenger.Endzeit?.AddYears(5) })]
        };
        Assert.Equal(["Cora", "Dora", "Bert"], Names(await SaveAsync(form, ride.Id)));
    }

    [MariaDbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnotherPickupTimeSortsThePassengersAgain(bool wholeRide)
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"), Passenger("Cora"));
        ride = await SaveAsync(InOrder(ride, "Cora", "Anna", "Bert"), ride.Id);
        var anna = Edit(ride.Teilnehmer[1]) with { Startzeit = ride.Startzeit.AddMinutes(15) };

        var saved = wholeRide
            ? await SaveAsync(Edit(ride) with { Teilnehmer = [Edit(ride.Teilnehmer[0]), anna, Edit(ride.Teilnehmer[2])] }, ride.Id)
            : await ReadAnswerAsync(await ChangeAsync(ride.Teilnehmer[1].Id, anna));

        Assert.Equal(["Bert", "Anna", "Cora"], Names(saved));
        Assert.All(saved.Teilnehmer, passenger => Assert.Null(Leg(passenger).Reihenfolge));
        Assert.Equal(["Abholung", "Reihenfolge"], await LatestChangesAsync(ride.Id));
    }

    [MariaDbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SomebodyNewSortsThePassengersAgain(bool wholeRide)
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        ride = await SaveAsync(InOrder(ride, "Bert", "Anna"), ride.Id);
        var dora = Passenger("Dora") with { Startzeit = ride.Startzeit.AddMinutes(5) };

        var saved = wholeRide
            ? await SaveAsync(Edit(ride) with { Teilnehmer = [.. Edit(ride).Teilnehmer, dora] }, ride.Id)
            : await ReadAnswerAsync(await AddAsync(ride.Id, dora));

        Assert.Equal(["Anna", "Dora", "Bert"], Names(saved));
        Assert.All(saved.Teilnehmer, passenger => Assert.Null(Leg(passenger).Reihenfolge));
    }

    [MariaDbFact]
    public async Task WhoeverMovesSomebodyTogetherWithANewPickupTimeDecides()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"), Passenger("Cora"));
        ride = await SaveAsync(InOrder(ride, "Cora", "Anna", "Bert"), ride.Id);

        // Also if they are where they were.
        var form = InOrder(ride, "Cora", "Anna", "Bert");
        var saved = await SaveAsync(form with { Teilnehmer = [form.Teilnehmer[0], form.Teilnehmer[1] with { Startzeit = ride.Startzeit.AddMinutes(15) }, form.Teilnehmer[2]] }, ride.Id);

        Assert.Equal(["Cora", "Anna", "Bert"], Names(saved));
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
    public async Task AnotherPickupTimeOfTheSeriesSortsEveryDateAgain()
    {
        var series = await SeriesOfThreeAsync();
        await ChangeSeriesAsync(series[0], InOrder(series[0], "Cora", "Anna", "Bert"));

        var form = Edit(await ReadRideAsync(series[0].Id));
        await ChangeSeriesAsync(series[0], form with
        {
            Teilnehmer = [form.Teilnehmer[0], form.Teilnehmer[1] with { Startzeit = series[0].Startzeit.AddMinutes(15) }, form.Teilnehmer[2]]
        });

        Assert.Equal(["Bert Anna Cora", "Bert Anna Cora", "Bert Anna Cora"], await OrdersAsync(series));
    }

    [MariaDbFact]
    public async Task ADateWhosePickupTimesStayKeepsItsOrder()
    {
        var series = await SeriesOfThreeAsync();
        await SaveAsync(InOrder(series[1], "Bert", "Anna", "Cora"), series[1].Id);

        var form = Edit(series[0]);
        await ChangeSeriesAsync(series[0], form with { Teilnehmer = [form.Teilnehmer[0] with { Telefonnummer = "+49 000 222" }, form.Teilnehmer[1], form.Teilnehmer[2]] }, includeChanged: true);
        Assert.Equal(["Anna Bert Cora", "Bert Anna Cora", "Anna Bert Cora"], await OrdersAsync(series));

        await ChangeSeriesAsync(series[0], form with { Teilnehmer = [form.Teilnehmer[0], form.Teilnehmer[1], form.Teilnehmer[2] with { Startzeit = series[0].Startzeit.AddMinutes(5) }] }, includeChanged: true);
        Assert.Equal(["Anna Cora Bert", "Anna Cora Bert", "Anna Cora Bert"], await OrdersAsync(series));
    }

    // Somebody who moves a passenger there and back has put them in this order, on every date.
    [MariaDbFact]
    public async Task PlacesOfTheSeriesCountOnEveryDateAlsoWithANewPickupTime()
    {
        var series = await SeriesOfThreeAsync();
        await ChangeSeriesAsync(series[0], InOrder(series[0], "Cora", "Anna", "Bert"));

        var form = InOrder(await ReadRideAsync(series[0].Id), "Cora", "Anna", "Bert");
        await ChangeSeriesAsync(series[0], form with
        {
            Teilnehmer = [form.Teilnehmer[0], form.Teilnehmer[1] with { Startzeit = series[0].Startzeit.AddMinutes(15) }, form.Teilnehmer[2]]
        });

        Assert.Equal(["Cora Anna Bert", "Cora Anna Bert", "Cora Anna Bert"], await OrdersAsync(series));
    }

    [MariaDbFact]
    public async Task WhoeverJoinsTheSeriesLaterComesLaterOnEveryDate()
    {
        var series = await SeriesOfThreeAsync();
        await ChangeSeriesAsync(series[0], InOrder(series[0], "Bert", "Anna", "Cora"));

        // The form numbers everybody, and Emil is picked up earlier than Dora.
        foreach (var (name, place, minutes) in new[] { ("Dora", 4, 40), ("Emil", 5, 30) })
        {
            var form = Edit(await ReadRideAsync(series[0].Id));
            var joining = Passenger(name) with { Startzeit = series[0].Startzeit.AddMinutes(minutes), Reihenfolge = place };
            await ChangeSeriesAsync(series[0], form with { Teilnehmer = [.. form.Teilnehmer, joining] });
        }

        Assert.Equal(["Bert Anna Cora Dora Emil", "Bert Anna Cora Dora Emil", "Bert Anna Cora Dora Emil"], await OrdersAsync(series));
    }

    [MariaDbFact]
    public async Task SomebodyAlreadyRidingAlongOnOneDateGetsThePlaceOfTheForm()
    {
        var series = await SeriesOfThreeAsync();
        await ReadAnswerAsync(await AddAsync(series[2].Id, Passenger("Emil") with { Startzeit = series[2].Startzeit.AddMinutes(40) }));
        var form = InOrder(series[0], "Anna", "Bert", "Cora");
        var emil = Passenger("Emil") with { Startzeit = series[0].Startzeit.AddMinutes(40), Reihenfolge = 2 };

        await ChangeSeriesAsync(series[0], form with
        {
            Teilnehmer = [form.Teilnehmer[0], emil, form.Teilnehmer[1] with { Reihenfolge = 3 }, form.Teilnehmer[2] with { Reihenfolge = 4 }]
        }, includeChanged: true);

        Assert.Equal(["Anna Emil Bert Cora", "Anna Emil Bert Cora", "Anna Emil Bert Cora"], await OrdersAsync(series));
    }

    // Nothing but the aid tells them apart, so the other dates must not mix them up.
    [MariaDbFact]
    public async Task TwoOfTheSameNameStayWhoTheyAreAfterTheyWereMoved()
    {
        var request = Request(NextStart().AddYears(40), Passenger("Max") with { Hilfsmittel = "Rollator" }, Passenger("Max") with { Hilfsmittel = "Stock" }, Passenger("Cora"));
        request = request with { Teilnehmer = [request.Teilnehmer[0], request.Teilnehmer[1] with { Startzeit = request.Teilnehmer[0].Startzeit }, request.Teilnehmer[2]] };
        var series = await CreateMonthlySeriesAsync(request, 3);

        var form = Edit(series[0]);
        CreateFahrtTeilnehmerDto With(string aid) => form.Teilnehmer.Single(passenger => passenger.Hilfsmittel == aid);
        var cora = form.Teilnehmer.Single(passenger => passenger.Vorname == "Cora");
        // The list itself is in the new order, too.
        await ChangeSeriesAsync(series[0], form with { Teilnehmer = [With("Stock") with { Reihenfolge = 1 }, With("Rollator") with { Reihenfolge = 2 }, cora with { Reihenfolge = 3 }] });
        Assert.All(await AidsAsync(series), aids => Assert.Equal("Stock, Rollator, ", aids));

        form = Edit(await ReadRideAsync(series[0].Id));
        await ChangeSeriesAsync(series[0], form with { Teilnehmer = [form.Teilnehmer[0] with { Hilfsmittel = "Rollstuhl" }, form.Teilnehmer[1], form.Teilnehmer[2]] });
        Assert.All(await AidsAsync(series), aids => Assert.Equal("Rollstuhl, Rollator, ", aids));
    }

    // Somebody removed and entered again is the same person: a date keeps what is noted only there.
    [MariaDbFact]
    public async Task SomebodyEnteredAgainKeepsWhatOneDateHasOfTheirOwn()
    {
        var series = await SeriesOfThreeAsync();
        var third = Edit(series[2]);
        await SaveAsync(third with { Teilnehmer = [third.Teilnehmer[0] with { Hinweise = "Nur heute mit Gepäck" }, third.Teilnehmer[1], third.Teilnehmer[2]] }, series[2].Id);

        var form = Edit(series[0]);
        await ChangeSeriesAsync(series[0], form with { Teilnehmer = [form.Teilnehmer[1], form.Teilnehmer[2], form.Teilnehmer[0] with { Id = null }] }, includeChanged: true);

        Assert.Equal("Nur heute mit Gepäck", (await ReadRideAsync(series[2].Id)).Teilnehmer.Single(passenger => passenger.Vorname == "Anna").Hinweise);
    }

    [MariaDbFact]
    public async Task TheHistoryNamesANewOrderEvenIfSomebodyLeaves()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"), Passenger("Cora"));
        var form = InOrder(ride, "Anna", "Bert", "Cora");
        ride = await SaveAsync(form with { Teilnehmer = [form.Teilnehmer[2] with { Reihenfolge = 1 }, form.Teilnehmer[1] with { Reihenfolge = 2 }] }, ride.Id);
        Assert.Equal(["Cora", "Bert"], Names(ride));
        Assert.Equal(["Fahrgast entfernt", "Reihenfolge"], await LatestChangesAsync(ride.Id));

        // Those who stay close the gap, which moves nobody.
        form = InOrder(ride, "Cora", "Bert");
        form = Edit(await SaveAsync(form with { Teilnehmer = [.. form.Teilnehmer, Passenger("Dora") with { Startzeit = ride.Startzeit, Reihenfolge = 3 }] }, ride.Id));
        await SaveAsync(form with { Teilnehmer = [form.Teilnehmer[1] with { Reihenfolge = 1 }, form.Teilnehmer[2] with { Reihenfolge = 2 }] }, ride.Id);
        Assert.Equal(["Fahrgast entfernt"], await LatestChangesAsync(ride.Id));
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

    private Task<List<FahrtenDto>> SeriesOfThreeAsync(int count = 3, int?[]? order = null)
        => CreateMonthlySeriesAsync(Request(NextStart().AddYears(40), [.. new[] { "Anna", "Bert", "Cora" }.Select((name, index) => Passenger(name) with { Reihenfolge = order?[index] })]), count);

    private async Task<List<FahrtenDto>> CreateMonthlySeriesAsync(CreateFahrtRequest request, int count)
    {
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

    private async Task<List<string>> AidsAsync(List<FahrtenDto> rides)
    {
        var aids = new List<string>();
        foreach (var ride in rides)
            aids.Add(string.Join(", ", (await ReadRideAsync(ride.Id)).Teilnehmer.Select(passenger => passenger.Hilfsmittel)));
        return aids;
    }

    private async Task<IEnumerable<string>> LatestChangesAsync(int rideId)
    {
        var history = await (await DispatcherAsync()).GetFromJsonAsync<List<FahrtVerlaufDto>>($"/api/v1/rides/{rideId}/history");
        return history![0].Aenderungen.Select(change => change.Feld).Order();
    }
}
