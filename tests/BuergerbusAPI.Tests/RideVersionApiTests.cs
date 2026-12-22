using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuergerbusAPI.Tests;

// Nobody overwrites what somebody else has changed since: every change of a ride names the version it is based on.
[Trait("Anforderung", "F13")]
public sealed class RideVersionApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    // Every way to change an existing ride. The first passenger of the ride is in the path or the body where one is needed.
    private static readonly Write[] Writes =
    [
        new("PUT /api/v1/rides/{id:int}", Body: ride => Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Bemerkung = "Von mir" } }),
        new("DELETE /api/v1/rides/{id:int}"),
        new("PUT /api/v1/rides/{id:int}/series", InSeries: true, Body: ride => new UpdateFahrtSerieRequest(Edit(ride).Fahrt with { Bemerkung = "Von mir" }, Edit(ride).Teilnehmer, false)),
        new("DELETE /api/v1/rides/{id:int}/series", InSeries: true),
        new("PATCH /api/v1/rides/{id:int}/driver/{fahrerId:int}"),
        new("PATCH /api/v1/rides/{id:int}/vehicle/{fahrzeugId:int}"),
        new("POST /api/v1/rides/{fahrtId:int}/self-registration", ByDriver: true),
        new("DELETE /api/v1/rides/{fahrtId:int}/self-registration", ByDriver: true, WithDriver: true),
        new("POST /api/v1/rides/{fahrtId:int}/participants", Body: _ => Passenger("Cora")),
        new("PUT /api/v1/participants/{id:int}", Body: ride => Edit(ride.Teilnehmer[0]) with { Telefonnummer = "+49 000 333" }),
        new("DELETE /api/v1/participants/{id:int}"),
        new("PATCH /api/v1/participants/{id:int}/completion", ByDriver: true, WithDriver: true, Body: _ => new FahrtTeilnehmerCheckDto(true))
    ];

    public static TheoryData<string> AllWrites => [.. Writes.Select(write => write.Endpoint)];

    private int DriverA => api.Data.DriverIds[TestAccounts.FahrerA.Key];

    [MariaDbFact]
    public void EveryWriteOnAnExistingRideIsInTheTable()
    {
        var endpoints = api.Host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => Regex.IsMatch(endpoint.RoutePattern.RawText!, "^/api/v1/(rides|participants)/{"))
            .SelectMany(endpoint => endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Select(method => $"{method} {endpoint.RoutePattern.RawText}"))
            .Where(endpoint => !endpoint.StartsWith("GET "));

        Assert.Equal(Writes.Select(write => write.Endpoint).Order(), endpoints.Order());
    }

    [MariaDbTheory]
    [MemberData(nameof(AllWrites))]
    public async Task AWriteBasedOnAnOlderVersionChangesNothing(string endpoint)
    {
        var write = Writes.Single(item => item.Endpoint == endpoint);
        var seen = await RideForAsync(write);
        await SaveAsync(Edit(seen) with { Fahrt = Edit(seen).Fahrt with { Bemerkung = "Von jemand anderem" } }, seen.Id, TestAccounts.AdminA);
        var current = await ReadRideAsync(seen.Id);
        var entries = await CountEntriesAsync();
        Assert.NotEqual(seen.Version, current.Version);

        foreach (var missing in new[] { "", "abc", "-1.0.0", "1.2.3.4" })
            await AssertRefusedAsync(HttpStatusCode.PreconditionRequired, "lade die Seite neu", await SendAsync(write, seen, missing));
        Assert.False(await ReadConflictAsync(await SendAsync(write, seen, seen.Version), "inzwischen geändert"));

        AssertSame(current, await ReadRideAsync(seen.Id));
        Assert.Equal(entries, await CountEntriesAsync());

        using var saved = await SendAsync(write, current, current.Version);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
    }

    // Both saw the same ride. Whoever comes second gets the hint, whatever the two of them do.
    [MariaDbTheory]
    [MemberData(nameof(AllWrites))]
    public async Task OfTwoWritesAtTheSameTimeOnlyTheFirstIsSaved(string endpoint)
    {
        var write = Writes.Single(item => item.Endpoint == endpoint);
        for (var round = 0; round < 5; round++)
        {
            var seen = await RideForAsync(write);
            var edit = Edit(seen) with { Fahrt = Edit(seen).Fahrt with { Bemerkung = "Von jemand anderem" } };

            var answers = await Task.WhenAll(
                SendAsync(write, seen, seen.Version),
                (await api.ClientAsync(TestAccounts.AdminA)).PutAsJsonAsync($"/api/v1/rides/{seen.Id}?version={seen.Version}", edit));
            var (mine, other) = (answers[0].StatusCode, answers[1].StatusCode);

            // A check mark does not touch what is in the form, so the form can still be saved after it.
            var expected = mine == HttpStatusCode.OK
                ? endpoint.EndsWith("/completion") ? HttpStatusCode.OK : endpoint.StartsWith("DELETE /api/v1/rides/{id") ? HttpStatusCode.NotFound : HttpStatusCode.Conflict
                : HttpStatusCode.OK;
            Assert.Equal((mine == HttpStatusCode.OK ? mine : HttpStatusCode.Conflict, expected), (mine, other));
            var ride = await api.WithDbAsync(db => db.Fahrten.AsNoTracking().SingleOrDefaultAsync(item => item.Id == seen.Id));
            Assert.Equal(other == HttpStatusCode.OK, ride?.Bemerkung == "Von jemand anderem");
        }
    }

    [MariaDbFact]
    public async Task OfTwoDriversExactlyOneTakesTheRide()
    {
        for (var round = 0; round < 10; round++)
        {
            var ride = await CreateRideAsync(Passenger("Anna"));
            var path = $"/api/v1/rides/{ride.Id}/self-registration?version={ride.Version.Split('.')[0]}";
            var drivers = new[] { await api.ClientAsync(TestAccounts.FahrerA), await api.ClientAsync(TestAccounts.DisponentFahrerA) };

            var answers = await Task.WhenAll(drivers.Select(driver => driver.PostAsync(path, null)));

            var winner = answers[0].StatusCode == HttpStatusCode.OK ? 0 : 1;
            await ApiAssert.StatusAsync(HttpStatusCode.OK, answers[winner]);
            Assert.False(await ReadConflictAsync(answers[1 - winner], "jemand anderes übernommen"));
            Assert.Equal(api.Data.DriverIds[(winner == 0 ? TestAccounts.FahrerA : TestAccounts.DisponentFahrerA).Key], (await ReadRideAsync(ride.Id)).FahrerId);

            // The answer got lost on the way, so the driver taps again. That is no conflict and no second entry.
            using (var again = await drivers[winner].PostAsync(path, null))
                await ApiAssert.StatusAsync(HttpStatusCode.OK, again);
            Assert.Equal(1, await api.WithDbAsync(db => db.AuditLogs.CountAsync(entry => entry.Action == "DriverSelfRegistered" && entry.EntityId == ride.Id.ToString())));
        }
    }

    // The ride is still free, but it is not the one the driver said yes to.
    [MariaDbFact]
    public async Task ADriverOnlyTakesTheRideTheySaw()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        var edit = Edit(ride);
        await SaveAsync(edit with { Fahrt = edit.Fahrt with { Startzeit = ride.Startzeit.AddMinutes(-30) } }, ride.Id);

        var driver = await api.ClientAsync(TestAccounts.FahrerA);
        Assert.False(await ReadConflictAsync(await driver.PostAsync($"/api/v1/rides/{ride.Id}/self-registration?version={ride.Version}", null), "inzwischen geändert"));

        Assert.Null((await ReadRideAsync(ride.Id)).FahrerId);
    }

    // The first answer was lost on the way. The form still has the old version, but the last change was made with it.
    [MariaDbFact]
    public async Task SavingTheSameFormAgainSaysThatItIsAlreadySaved()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        var edit = Edit(ride) with { Teilnehmer = [.. Edit(ride).Teilnehmer, Passenger("Bert")] };
        var path = $"/api/v1/rides/{ride.Id}?version={ride.Version}";
        var client = await DispatcherAsync();
        await ReadAnswerAsync(await client.PutAsJsonAsync(path, edit));

        Assert.True(await ReadConflictAsync(await client.PutAsJsonAsync(path, edit), "Du hast diese Fahrt"));
        // For everybody else it is a change like any other, and so it is if there was more than the one change.
        Assert.False(await ReadConflictAsync(await (await api.ClientAsync(TestAccounts.AdminA)).PutAsJsonAsync(path, edit), "inzwischen geändert"));
        var saved = await ReadRideAsync(ride.Id);
        await SaveAsync(Edit(saved) with { Fahrt = Edit(saved).Fahrt with { Bemerkung = "Noch etwas" } }, ride.Id);
        Assert.False(await ReadConflictAsync(await client.PutAsJsonAsync(path, edit), "inzwischen geändert"));
        Assert.Equal(2, (await ReadRideAsync(ride.Id)).AnzahlFahrgaeste);
    }

    [MariaDbFact]
    public async Task SavingWithoutAChangeIsNoChange()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));

        AssertSame(ride, await SaveAsync(Edit(ride), ride.Id));
        AssertSame(ride, await ReadAnswerAsync(await ChangeAsync(ride.Teilnehmer[0].Id, Edit(ride.Teilnehmer[0]))));
        await AssignAsync(ride.Id, $"vehicle/{ride.FahrzeugId}");
        AssertSame(ride, await ReadRideAsync(ride.Id));
        Assert.Null(ride.GeaendertAm);

        var changed = await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Bemerkung = "Neu" } }, ride.Id, TestAccounts.AdminA);
        AssertSame(changed, await ReadRideAsync(ride.Id));
        Assert.Equal("Test Admin A", changed.GeaendertVon);
        Assert.InRange(changed.GeaendertAm!.Value, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow);
        Assert.Equal(DateTimeKind.Utc, changed.GeaendertAm!.Value.Kind);
        Assert.True((await SaveAsync(Edit(changed), ride.Id)).Version == changed.Version);
    }

    // Somebody may be on the way already. What would lose a check mark has to know about it.
    [MariaDbFact]
    public async Task ACheckMarkIsNotLostUnnoticed()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        var (anna, bert) = (Edit(ride).Teilnehmer[0], Edit(ride).Teilnehmer[1]);
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        var client = await DispatcherAsync();
        var edit = Edit(ride);
        Dictionary<string, Func<string, Task<HttpResponseMessage>>> calls = new()
        {
            ["löschen"] = version => client.DeleteAsync($"/api/v1/rides/{ride.Id}?version={version}"),
            ["entfernen"] = version => client.DeleteAsync($"/api/v1/participants/{ride.Teilnehmer[0].Id}?version={version}"),
            ["entfernen im Formular"] = version => client.PutAsJsonAsync($"/api/v1/rides/{ride.Id}?version={version}", edit with { Teilnehmer = [bert] }),
            ["ersetzen"] = version => client.PutAsJsonAsync($"/api/v1/participants/{ride.Teilnehmer[0].Id}?version={version}", anna with { Vorname = "Dora", Nachname = "Anders" }),
            ["Entwurf"] = version => client.PutAsJsonAsync($"/api/v1/rides/{ride.Id}?version={version}", edit with { Fahrt = edit.Fahrt with { Status = "Gespeichert" } })
        };

        var before = await ReadRideAsync(ride.Id);
        foreach (var call in calls.Values)
            Assert.False(await ReadConflictAsync(await call(ride.Version), "abgehakt"));
        AssertSame(before, await ReadRideAsync(ride.Id));

        // What does not concern the check mark is saved without a hint.
        var saved = await ReadAnswerAsync(await client.PutAsJsonAsync($"/api/v1/rides/{ride.Id}?version={ride.Version}",
            edit with { Fahrt = edit.Fahrt with { Bemerkung = "Neu" }, Teilnehmer = [anna, bert with { Telefonnummer = "+49 000 444" }] }));
        Assert.Equal([true, false], saved.Teilnehmer.Select(passenger => passenger.IstAbgehakt));

        // Who has seen the check mark may do it.
        await ReadAnswerAsync(await calls["ersetzen"](saved.Version));
    }

    // The last check mark completes the ride. Somebody new in the older form would open it again.
    [MariaDbFact]
    public async Task ACompletedRideIsNotOpenedAgainUnnoticed()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        var client = await DispatcherAsync();
        Task<HttpResponseMessage> AddToAsync(string version) => client.PostAsJsonAsync($"/api/v1/rides/{ride.Id}/participants?version={version}", Passenger("Bert"));

        Assert.False(await ReadConflictAsync(await AddToAsync(ride.Version), "abgehakt"));
        Assert.Equal("Abgeschlossen", (await ReadRideAsync(ride.Id)).Status);

        Assert.Equal("Offen", (await ReadAnswerAsync(await AddToAsync((await ReadRideAsync(ride.Id)).Version))).Status);
    }

    [MariaDbFact]
    public async Task SeveralPassengersCanBeCheckedOffWithTheSameVersion()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        var client = await DispatcherAsync();
        Task<HttpResponseMessage> MarkAsync(FahrtTeilnehmerDto passenger, bool isChecked) => client.PatchAsJsonAsync(
            $"/api/v1/participants/{passenger.Id}/completion?version={ride.Version}", new FahrtTeilnehmerCheckDto(isChecked));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], await TogetherAsync(MarkAsync(ride.Teilnehmer[0], true), MarkAsync(ride.Teilnehmer[1], true)));
        var completed = await ReadRideAsync(ride.Id);
        Assert.Equal("Abgeschlossen", completed.Status);

        // Tapped twice: the moment of the check mark stays, and so does the version.
        Assert.Equal([HttpStatusCode.OK], await TogetherAsync(MarkAsync(ride.Teilnehmer[1], true)));
        AssertSame(completed, await ReadRideAsync(ride.Id));
        Assert.Equal([HttpStatusCode.OK], await TogetherAsync(MarkAsync(ride.Teilnehmer[1], false)));
        Assert.Equal("Offen", (await ReadRideAsync(ride.Id)).Status);
    }

    [MariaDbFact]
    public async Task AChangeOfTheSeriesDoesNotOverwriteALaterDateUnnoticed()
    {
        var rides = await CreateSeriesAsync(4);
        var client = await DispatcherAsync();
        var form = await ReadRideAsync(rides[0].Id);
        Task<HttpResponseMessage> SaveSeriesAsync(string version, bool includeChanged) => client.PutAsJsonAsync($"/api/v1/rides/{form.Id}/series?version={version}",
            new UpdateFahrtSerieRequest(Edit(form).Fahrt with { Bemerkung = "Für alle" }, Edit(form).Teilnehmer, includeChanged));

        // Somebody changes the third date alone while the form of the first one is open.
        await SaveAsync(Edit(rides[2]) with { Fahrt = Edit(rides[2]).Fahrt with { Bemerkung = "Nur hier" } }, rides[2].Id, TestAccounts.AdminA);

        Assert.False(await ReadConflictAsync(await SaveSeriesAsync(form.Version, includeChanged: true), $"Termin am {rides[2].Datum:dd.MM.yyyy}"));
        Assert.False(await ReadConflictAsync(await client.DeleteAsync($"/api/v1/rides/{form.Id}/series?version={form.Version}"), $"Termin am {rides[2].Datum:dd.MM.yyyy}"));

        // All of them are named. Loading the ride of the form again confirms the changes of every date.
        await SaveAsync(Edit(rides[1]) with { Fahrt = Edit(rides[1]).Fahrt with { Bemerkung = "Auch hier" } }, rides[1].Id, TestAccounts.AdminA);
        Assert.False(await ReadConflictAsync(await SaveSeriesAsync(form.Version, includeChanged: true), $"Die Termine am {rides[1].Datum:dd.MM.yyyy} und {rides[2].Datum:dd.MM.yyyy} wurden inzwischen geändert."));
        Assert.Equal(["Testbemerkung", "Auch hier", "Nur hier", "Testbemerkung"], await RemarksAsync(rides));

        // Dates changed on their own are left out, so there is nothing to overwrite.
        using (var saved = await SaveSeriesAsync(form.Version, includeChanged: false))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        Assert.Equal(["Für alle", "Auch hier", "Nur hier", "Für alle"], await RemarksAsync(rides));

        // Whoever loads the ride after the change may include it.
        form = await ReadRideAsync(form.Id);
        using (var saved = await SaveSeriesAsync(form.Version, includeChanged: true))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        // The form of a later date is outdated by the change of the series, too.
        Assert.True(await ReadConflictAsync(await client.PutAsJsonAsync($"/api/v1/rides/{rides[3].Id}?version={rides[3].Version}", Edit(rides[3])), "Du hast diese Fahrt"));

        using var deleted = await client.DeleteAsync($"/api/v1/rides/{form.Id}/series?all=true&version={(await ReadRideAsync(form.Id)).Version}");
        await ApiAssert.StatusAsync(HttpStatusCode.OK, deleted);
    }

    [MariaDbTheory]
    [InlineData(11, "")]
    [InlineData(13, " und 3 weitere")]
    public async Task ManyChangedDatesAreNotAllNamed(int count, string others)
    {
        var rides = await CreateSeriesAsync(count + 1);
        await api.WithDbAsync(db => db.Fahrten.Where(ride => ride.SerieId == rides[0].SerieId && ride.Id != rides[0].Id).ExecuteUpdateAsync(setters => setters.SetProperty(ride => ride.SerieStand, 1)));
        var dates = rides.Skip(1).Select(ride => $"{ride.Datum:dd.MM.yyyy}").ToList();
        var named = others.Length == 0 ? $"{string.Join(", ", dates.SkipLast(1))} und {dates[^1]}" : string.Join(", ", dates.Take(10)) + others;

        await ReadConflictAsync(await (await DispatcherAsync()).DeleteAsync($"/api/v1/rides/{rides[0].Id}/series?version={rides[0].Version}"), $"Die Termine am {named} wurden inzwischen geändert.");
    }

    // The earlier date is not changed itself, but its form would overwrite the later ones.
    [MariaDbFact]
    public async Task ASeriesChangedFromALaterDateIsNotOverwrittenFromAnEarlierOne()
    {
        var rides = await CreateSeriesAsync(3);
        var client = await DispatcherAsync();
        Task<HttpResponseMessage> SaveSeriesAsync(FahrtenDto ride, string remark) => client.PutAsJsonAsync($"/api/v1/rides/{ride.Id}/series?version={ride.Version}",
            new UpdateFahrtSerieRequest(Edit(ride).Fahrt with { Bemerkung = remark }, Edit(ride).Teilnehmer, false));

        using (var later = await SaveSeriesAsync(rides[1], "Neu"))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, later);

        Assert.False(await ReadConflictAsync(await SaveSeriesAsync(rides[0], "Alt"), $"Die Termine am {rides[1].Datum:dd.MM.yyyy} und {rides[2].Datum:dd.MM.yyyy}"));
        Assert.Equal(["Testbemerkung", "Neu", "Neu"], await RemarksAsync(rides));
    }

    [MariaDbFact]
    public async Task AChangeOfTheSeriesDoesNotRemoveACheckMarkUnnoticed()
    {
        var ride = (await CreateSeriesAsync(2))[0];
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        var edit = Edit(ride);

        Assert.False(await ReadConflictAsync(await (await DispatcherAsync()).PutAsJsonAsync($"/api/v1/rides/{ride.Id}/series?version={ride.Version}",
            new UpdateFahrtSerieRequest(edit.Fahrt, [edit.Teilnehmer[0] with { Vorname = "Dora", Nachname = "Anders" }], false)), "abgehakt"));

        var kept = Assert.Single((await ReadRideAsync(ride.Id)).Teilnehmer);
        Assert.Equal(("Anna", true), (kept.Vorname, kept.IstAbgehakt));
    }

    [MariaDbFact]
    public async Task ChangesOfDifferentDatesOfASeriesDoNotDisturbEachOther()
    {
        var rides = await CreateSeriesAsync(6);

        var codes = await TogetherAsync([.. rides.Select(ride => PutAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Bemerkung = "Neu" } }, ride.Id))]);

        Assert.All(codes, code => Assert.Equal(HttpStatusCode.OK, code));
        Assert.Equal(6, await api.WithDbAsync(db => db.FahrtSerien.Where(series => series.Id == rides[0].SerieId).Select(series => series.Version).SingleAsync()));
    }

    [MariaDbFact]
    public async Task ADeletedVehicleIsAChangeOfItsRides()
    {
        var vehicle = await AddVehicleAsync(8);
        var ride = await CreateRideAsync(Passenger("Anna"));
        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrzeugId = vehicle } }, ride.Id);
        ride = await ReadRideAsync(ride.Id);

        using (var deleted = await (await api.ClientAsync(TestAccounts.AdminA)).DeleteAsync($"/api/v1/vehicles/{vehicle}"))
            await ApiAssert.StatusAsync(HttpStatusCode.NoContent, deleted);

        var after = await ReadRideAsync(ride.Id);
        Assert.Equal((null, "Test Admin A"), (after.FahrzeugId, after.GeaendertVon));
        Assert.False(await ReadConflictAsync(await PutAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrzeugId = api.Data.VehicleA } }, ride.Id, version: ride.Version), "inzwischen geändert"));
    }

    [MariaDbFact]
    public async Task ADeletedVehicleWaitsForAChangeOfItsRide()
    {
        var vehicle = await AddVehicleAsync(8);
        var ride = await CreateRideAsync(Passenger("Anna"));
        ride = await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrzeugId = vehicle } }, ride.Id);
        Assert.StartsWith("1.", ride.Version);

        Assert.Equal([HttpStatusCode.NoContent], await DuringAsync(
            db => RideOccupancyService.LockRideAsync(db, ride.Id),
            admin => [admin.DeleteAsync($"/api/v1/vehicles/{vehicle}")],
            db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.Bemerkung, "Neu").SetProperty(item => item.Version, item => item.Version + 1))));

        var after = await ReadRideAsync(ride.Id);
        Assert.Equal((null, "Neu", "3"), (after.FahrzeugId, after.Bemerkung, after.Version.Split('.')[0]));
    }

    // Completed before there was a moment of completion. The names of its passengers are kept until some days after its end.
    [MariaDbTheory]
    [InlineData("vehicles")]
    [InlineData("users")]
    public async Task ADeletionDoesNotCompleteAnOldRideAgain(string kind)
    {
        var (user, driver) = await AddDriverAsync();
        var vehicle = await AddVehicleAsync(8);
        var ride = await CreateRideAsync(Passenger("Anna"));
        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrzeugId = vehicle, FahrerId = driver } }, ride.Id);
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.AbgeschlossenAm, (DateTime?)null)));

        using (var deleted = await (await api.ClientAsync(TestAccounts.AdminA)).DeleteAsync($"/api/v1/{kind}/{(kind == "users" ? user : vehicle)}"))
            await ApiAssert.StatusAsync(HttpStatusCode.NoContent, deleted);

        Assert.Equal(("Abgeschlossen", null), await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id)
            .Select(item => new ValueTuple<string?, DateTime?>(item.Status, item.AbgeschlossenAm)).SingleAsync()));
    }

    // The ride keeps a vehicle that has moved to another initiative.
    [MariaDbFact]
    public async Task AVehicleDeletedInAnotherInitiativeIsNotAnOwnChange()
    {
        var vehicle = await AddVehicleAsync(8);
        var ride = await CreateRideAsync(Passenger("Anna"));
        ride = await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrzeugId = vehicle } }, ride.Id);
        await api.WithDbAsync(db => db.Fahrzeuge.Where(item => item.Id == vehicle).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.InitiativeId, api.Data.InitiativeB)));

        using (var deleted = await (await api.ClientAsync(TestAccounts.DisponentB)).DeleteAsync($"/api/v1/vehicles/{vehicle}"))
            await ApiAssert.StatusAsync(HttpStatusCode.NoContent, deleted);

        Assert.False(await ReadConflictAsync(await PutAsync(Edit(ride), ride.Id, version: ride.Version), "inzwischen geändert"));
        Assert.Equal((null, "Test Disponent B"), (await ReadRideAsync(ride.Id)) is var after ? (after.FahrzeugId, after.GeaendertVon) : default);
    }

    // Before, the ride kept the status of an assigned ride, and nobody was looked for.
    [MariaDbFact]
    public async Task ADeletedDriverIsAChangeOfTheirRides()
    {
        var (user, driver) = await AddDriverAsync();
        var (open, completed) = (await CreateRideAsync(Passenger("Anna")), await CreateRideAsync(Passenger("Anna")));
        foreach (var ride in new[] { open, completed })
            await AssignAsync(ride.Id, $"driver/{driver}");
        await CheckOffAsync(completed.Teilnehmer[0].Id);
        // One of them was planned by the same person, too.
        await api.WithDbAsync(db => db.Fahrten.Where(ride => ride.Id == open.Id).ExecuteUpdateAsync(setters => setters.SetProperty(ride => ride.AngelegtVonUserId, user)));
        open = await ReadRideAsync(open.Id);

        using (var deleted = await (await api.ClientAsync(TestAccounts.AdminA)).DeleteAsync($"/api/v1/users/{user}"))
            await ApiAssert.StatusAsync(HttpStatusCode.NoContent, deleted);

        var after = await ReadRideAsync(open.Id);
        Assert.Equal((null, "Offen", "Test Admin A"), (after.FahrerId, after.Status, after.GeaendertVon));
        Assert.Equal("Abgeschlossen", (await ReadRideAsync(completed.Id)).Status);
        Assert.False(await ReadConflictAsync(await PutAsync(Edit(open), open.Id, version: open.Version), "inzwischen geändert"));
    }

    // The assignment is not finished yet when the deletion looks for the rides of the driver.
    [MariaDbFact]
    public async Task ADriverWhoseAccountIsDeletedDuringTheAssignmentLeavesAnOpenRide()
    {
        var (user, driver) = await AddDriverAsync();
        var ride = await CreateRideAsync(Passenger("Anna"));

        Assert.Equal([HttpStatusCode.NoContent], await DuringAsync(
            db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.FahrerId, driver).SetProperty(item => item.Status, "Zugewiesen").SetProperty(item => item.Version, item => item.Version + 1)),
            admin => [admin.DeleteAsync($"/api/v1/users/{user}")]));

        var after = await ReadRideAsync(ride.Id);
        Assert.Equal((null, "Offen", "Test Admin A"), (after.FahrerId, after.Status, after.GeaendertVon));
    }

    // Everybody locks rides in the order of their ids, and vehicles after them, so nobody waits for each other.
    [MariaDbFact]
    public async Task ADeletedAccountAlsoLocksTheRidesItOnlyChanged()
    {
        var (user, driver) = await AddDriverAsync();
        var (changed, assigned) = (await CreateRideAsync(Passenger("Anna")), await CreateRideAsync(Passenger("Bert")));
        await AssignAsync(assigned.Id, $"driver/{driver}");
        await api.WithDbAsync(db => db.Fahrten.Where(ride => ride.Id == changed.Id).ExecuteUpdateAsync(setters => setters.SetProperty(ride => ride.GeaendertVonUserId, user)));

        Assert.Equal([HttpStatusCode.NoContent], await DuringAsync(
            db => RideOccupancyService.LockRideAsync(db, changed.Id),
            admin => [admin.DeleteAsync($"/api/v1/users/{user}")],
            db => RideOccupancyService.LockRideAsync(db, assigned.Id)));
    }

    [MariaDbFact]
    public async Task ASeriesLocksItsVehiclesInTheOrderOfTheirIds()
    {
        var vehicle = await AddVehicleAsync(8);
        var rides = await CreateSeriesAsync(2);
        await api.WithDbAsync(db => db.Fahrten.Where(ride => ride.Id == rides[0].Id).ExecuteUpdateAsync(setters => setters.SetProperty(ride => ride.FahrzeugId, vehicle)));
        var form = await ReadRideAsync(rides[0].Id);

        Assert.Equal([HttpStatusCode.OK], await DuringAsync(
            db => RideOccupancyService.LockVehicleAsync(db, api.Data.VehicleA),
            admin => [admin.PutAsJsonAsync($"/api/v1/rides/{form.Id}/series?version={form.Version}", new UpdateFahrtSerieRequest(Edit(form).Fahrt with { Bemerkung = "Neu" }, Edit(form).Teilnehmer, true))],
            db => RideOccupancyService.LockVehicleAsync(db, vehicle)));
    }

    [MariaDbTheory]
    [InlineData("vehicles")]
    [InlineData("users")]
    public async Task WhoeverDeletesTheSameAMomentLaterFindsNothing(string kind)
    {
        var (user, driver) = await AddDriverAsync();
        var vehicle = await AddVehicleAsync(8);
        var ride = await CreateRideAsync(Passenger("Anna"));
        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrzeugId = vehicle, FahrerId = driver } }, ride.Id);
        var path = $"/api/v1/{kind}/{(kind == "users" ? user : vehicle)}";

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.NotFound], await DuringAsync(
            db => RideOccupancyService.LockRideAsync(db, ride.Id), admin => [admin.DeleteAsync(path), admin.DeleteAsync(path)]));
    }

    // The form still has the name and the phone number. With a corrected name it would no longer be the deleted passenger.
    [MariaDbFact]
    public async Task ADeletedRegularPassengerDoesNotComeBackWithAnOlderForm()
    {
        var regular = await AddRegularPassengerAsync("Anna", "Testgast");
        var ride = await CreateRideAsync(Passenger("Anna") with { FahrgastId = regular });
        var edit = Edit(ride) with { Teilnehmer = [Edit(ride.Teilnehmer[0]) with { FahrgastId = null, Vorname = "Anne" }] };

        using (var deleted = await (await DispatcherAsync()).DeleteAsync($"/api/v1/passengers/{regular}"))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, deleted);

        Assert.True(await ReadConflictAsync(await PutAsync(edit, ride.Id, version: ride.Version), "Du hast diese Fahrt"));
        Assert.Equal(("Gelöschter", ""), (await api.WithDbAsync(db => db.FahrtTeilnehmer.Where(item => item.FahrtId == ride.Id)
            .Select(item => new { item.Vorname, item.Telefonnummer }).SingleAsync())) is var left ? (left.Vorname, left.Telefonnummer) : default);
    }

    // Who changed a ride is for planning, like who created it. The numbers of check marks and series are not for drivers either.
    [MariaDbFact]
    public async Task OnlyPlannersSeeWhoChangedARide()
    {
        var ride = (await CreateSeriesAsync(2))[0];
        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Bemerkung = "Neu" } }, ride.Id);
        var driver = await api.ClientAsync(TestAccounts.FahrerA);

        foreach (var driverId in new int?[] { null, DriverA })
        {
            if (driverId.HasValue)
                await AssignAsync(ride.Id, $"driver/{driverId}");
            var seen = (await driver.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{ride.Id}"))!;
            var planned = await ReadRideAsync(ride.Id);
            Assert.Equal((null, null, planned.Version.Split('.')[0]), (seen.GeaendertAm, seen.GeaendertVon, seen.Version));
            Assert.NotNull(planned.GeaendertVon);
        }
    }

    // Sends the requests while something else has begun but is not finished, and goes on with that as soon as they wait.
    private async Task<List<HttpStatusCode>> DuringAsync(Func<AppDbContext, Task> begin, Func<HttpClient, Task<HttpResponseMessage>[]> send, Func<AppDbContext, Task>? goOn = null)
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        return await api.WithDbAsync(async db =>
        {
            await using var other = await db.Database.BeginTransactionAsync();
            await begin(db);
            var answers = TogetherAsync(send(admin));
            await Task.WhenAny(answers, Task.Delay(500));
            if (goOn is not null)
                await goOn(db);
            await other.CommitAsync();
            return await answers;
        });
    }

    private async Task<(int User, int Driver)> AddDriverAsync()
    {
        var (user, _) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        return (user, await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == user).Select(item => item.Id).SingleAsync()));
    }

    private Task<List<string?>> RemarksAsync(List<FahrtenDto> rides) => api.WithDbAsync(async db =>
    {
        var ids = rides.Select(ride => ride.Id).ToList();
        return await db.Fahrten.Where(ride => ids.Contains(ride.Id)).OrderBy(ride => ride.Datum).Select(ride => ride.Bemerkung).ToListAsync();
    });

    private Task<int> CountEntriesAsync() => api.WithDbAsync(db => db.AuditLogs.CountAsync());

    private async Task<FahrtenDto> RideForAsync(Write write)
    {
        var ride = write.InSeries ? (await CreateSeriesAsync(2))[0] : await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        if (write.WithDriver)
            await AssignAsync(ride.Id, $"driver/{DriverA}");
        return await ReadRideAsync(ride.Id);
    }

    private async Task<HttpResponseMessage> SendAsync(Write write, FahrtenDto ride, string version)
    {
        var parts = write.Endpoint.Split(' ');
        var path = parts[1].Contains("/participants/{") ? parts[1].Replace("{id:int}", $"{ride.Teilnehmer[0].Id}") : new Regex(@"\{(id|fahrtId):int\}").Replace(parts[1], $"{ride.Id}");
        path = path.Replace("{fahrerId:int}", $"{DriverA}").Replace("{fahrzeugId:int}", $"{await AddVehicleAsync(8)}");
        var body = write.Body?.Invoke(ride);
        using var request = new HttpRequestMessage(HttpMethod.Parse(parts[0]), $"{path}?version={version}")
        {
            Content = body is null ? null : JsonContent.Create(body, body.GetType())
        };
        return await (write.ByDriver ? await api.ClientAsync(TestAccounts.FahrerA) : await DispatcherAsync()).SendAsync(request);
    }


    // The answer to an outdated version. Returns whether the last change came from the own account.
    private static async Task<bool> ReadConflictAsync(HttpResponseMessage response, string reason)
    {
        using (response)
        {
            await ApiAssert.StatusAsync(HttpStatusCode.Conflict, response);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Contains(reason, body.RootElement.GetProperty("detail").GetString());
            Assert.True(body.RootElement.GetProperty("inzwischenGeaendert").GetBoolean());
            return body.RootElement.GetProperty("vonDir").GetBoolean();
        }
    }

    private sealed record Write(string Endpoint, bool ByDriver = false, bool WithDriver = false, bool InSeries = false, Func<FahrtenDto, object>? Body = null);
}
