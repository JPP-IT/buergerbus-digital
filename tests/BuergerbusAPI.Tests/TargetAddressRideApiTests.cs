using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// The target addresses only help to fill in a ride. The ride keeps the text itself, not a link to the entry.
[Trait("Bereich", "Zieladressen")]
[Trait("Anforderung", "F03")]
public sealed class TargetAddressRideApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    private const string Url = "/api/v1/target-addresses";
    private const string Clinic = "Teststraße 5, 00000 Testort";

    [MariaDbTheory]
    [InlineData("geändert")]
    [InlineData("in andere Initiative verschoben")]
    [InlineData("gelöscht")]
    public async Task RidesAndTheirHistoryStayWhenATargetAddressIs(string change)
    {
        var target = await AddTargetAddressAsync();
        // Years ago and already checked off, still to come, and a theme ride, which has the destination itself too.
        var past = await CreateRideToAsync(target.Adresse, NextStart().AddYears(-10));
        await CheckOffAsync(past.Teilnehmer[0].Id);
        var planned = await CreateRideToAsync(target.Adresse, NextStart());
        var theme = await CreateRideToAsync(target.Adresse, NextStart(), "theme");
        FahrtenDto[] rides = [await ReadRideAsync(past.Id), planned, theme];
        Assert.All(rides, ride => Assert.Equal(ThereAndBack(target.Adresse), PlacesOf(ride)));
        var histories = await ReadHistoriesAsync(rides);

        var changed = new SaveZieladresseRequest("Testklinik Neubau", "Neue Straße 1, 00000 Testort", "Umgezogen", target.InitiativeId);
        using var response = change switch
        {
            "geändert" => await (await DispatcherAsync()).PutAsJsonAsync($"{Url}/{target.Id}", changed),
            "gelöscht" => await (await DispatcherAsync()).DeleteAsync($"{Url}/{target.Id}"),
            _ => await (await api.ClientAsync(TestAccounts.AdminA)).PutAsJsonAsync($"{Url}/{target.Id}", changed with { InitiativeId = api.Data.InitiativeB })
        };
        Assert.True(response.IsSuccessStatusCode);

        // Also the version, who changed it last and every entry of the history.
        foreach (var ride in rides)
            AssertSame(ride, await ReadRideAsync(ride.Id));
        Assert.Equal(histories, await ReadHistoriesAsync(rides));

        // The ride can still be edited, although nobody can choose its address any more.
        var edited = await SaveAsync(Edit(planned) with { Fahrt = Edit(planned).Fahrt with { Bemerkung = "Neu" } }, planned.Id);
        Assert.Equal(PlacesOf(planned), PlacesOf(edited));
    }

    [MariaDbTheory]
    [InlineData("Eigener Weg 7, 00000 Testort")]
    // Close to an entry: it is neither completed nor replaced by it.
    [InlineData("Testklinik")]
    [InlineData($"{Clinic} (Hintereingang)")]
    [InlineData("teststrasse 5")]
    // There is no list of allowed places.
    [InlineData("Weihnachtsmarkt „Oberdorf“ <Halle 3> & Zelt")]
    public async Task AnyAddressCanBeEnteredAndIsKeptAsTyped(string typed)
    {
        await AddTargetAddressAsync();
        var before = await ReadTargetAddressesAsync();

        foreach (var type in new[] { "standard", "theme" })
        {
            var ride = await CreateRideToAsync(typed, NextStart(), type);
            Assert.Equal(ThereAndBack(typed), PlacesOf(ride));

            // In a ride that exists already as well, for the ride and for a single passenger.
            var other = $"{typed} 2";
            var edit = Edit(ride);
            ride = await SaveAsync(new UpdateFahrtRequest(edit.Fahrt with { Zielort = other }, [ToAndFrom(edit.Teilnehmer[0], other)]), ride.Id);
            Assert.Equal(ThereAndBack(other), PlacesOf(ride));
            ride = await ReadAnswerAsync(await ChangeAsync(ride.Teilnehmer[0].Id, ToAndFrom(Edit(ride.Teilnehmer[0]), typed)));
            Assert.Equal([other, .. ThereAndBack(typed)[1..]], PlacesOf(ride));
        }

        // What was typed for one ride is not offered for the next ones.
        Assert.Equal(before, await ReadTargetAddressesAsync());
    }

    [MariaDbFact]
    public async Task EvenTheLongestTargetAddressFitsIntoARide()
    {
        var longest = new string('ö', InputRules.TextLength);
        using var response = await (await DispatcherAsync()).PostAsJsonAsync(Url, new SaveZieladresseRequest("Testklinik", longest, null, null));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var target = (await response.Content.ReadFromJsonAsync<ZieladresseDto>())!;

        foreach (var type in new[] { "standard", "theme" })
            Assert.Equal(ThereAndBack(longest), PlacesOf(await CreateRideToAsync(target.Adresse, NextStart(), type)));
    }

    private async Task<Zieladresse> AddTargetAddressAsync() => await api.WithDbAsync(async db =>
    {
        var address = new Zieladresse { Bezeichnung = "Testklinik", Adresse = Clinic, InitiativeId = api.Data.InitiativeA };
        db.Zieladressen.Add(address);
        await db.SaveChangesAsync();
        return address;
    });

    // There and back again, so the address is the destination and the pickup of the way back.
    private async Task<FahrtenDto> CreateRideToAsync(string address, DateTime start, string type = "standard")
    {
        var request = Request(start, Passenger("Anna"));
        using var response = await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides",
            new CreateFahrtRequest(request.Fahrt with { Zielort = address, Fahrttyp = type }, [ToAndFrom(request.Teilnehmer[0], address)]));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return await ReadRideAsync((await response.Content.ReadFromJsonAsync<FahrtenDto>())!.Id);
    }

    private static CreateFahrtTeilnehmerDto ToAndFrom(CreateFahrtTeilnehmerDto passenger, string address)
        => passenger with { Zieladresse = address, Rueckfahrt = new CreateRueckfahrtDto(address, passenger.Abholadresse, passenger.Startzeit!.Value.AddHours(1), null) };

    private static string[] ThereAndBack(string address) => [address, "Abholstelle Anna", address, address, "Abholstelle Anna"];

    private static IEnumerable<string> PlacesOf(FahrtenDto ride)
        => [ride.Zielort, .. Assert.Single(ride.Teilnehmer).Teilstrecken.SelectMany(leg => new[] { leg.Abholadresse, leg.Zieladresse })];

    private async Task<List<string>> ReadHistoriesAsync(IEnumerable<FahrtenDto> rides)
    {
        var histories = new List<string>();
        foreach (var ride in rides)
            histories.Add(await (await DispatcherAsync()).GetStringAsync($"/api/v1/rides/{ride.Id}/history"));
        return histories;
    }

    private Task<List<string>> ReadTargetAddressesAsync()
        => api.WithDbAsync(db => db.Zieladressen.OrderBy(item => item.Id).Select(item => $"{item.Id}|{item.Bezeichnung}|{item.Adresse}|{item.InitiativeId}").ToListAsync());
}
