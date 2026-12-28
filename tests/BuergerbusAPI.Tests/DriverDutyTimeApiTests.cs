using System.Net;
using System.Net.Http.Json;
using System.Text;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// Which role may call the endpoints at all is covered by EndpointRulesApiTests, the separation of the table by InitiativeFilterTests.
[Trait("Bereich", "Fahrerverwaltung")]
[Trait("Anforderung", "F04")]
public sealed class DriverDutyTimeApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    private const int Monday = 1, Tuesday = 2, Thursday = 4, Sunday = 7;

    [Theory]
    [InlineData(new[] { Monday, Sunday }, 8, 12, null)]
    [InlineData(null, 8, 12, "Bitte wähle mindestens einen Wochentag aus.")]
    [InlineData(new int[0], 8, 12, "Bitte wähle mindestens einen Wochentag aus.")]
    [InlineData(new[] { Monday, 0 }, 8, 12, "Bitte wähle mindestens einen Wochentag aus.")]
    [InlineData(new[] { 8 }, 8, 12, "Bitte wähle mindestens einen Wochentag aus.")]
    [InlineData(new[] { Monday }, 12, 12, "Das Ende muss nach dem Beginn liegen.")]
    [InlineData(new[] { Monday }, 12, 8, "Das Ende muss nach dem Beginn liegen.")]
    public void EntryIsChecked(int[]? days, int from, int to, string? error)
        => Assert.Equal(error, DutyTimeRules.Validate(Entry(from, to, days)));

    [MariaDbTheory]
    [InlineData(AuthUtils.FahrerRole)]
    [InlineData(AuthUtils.DisponentRole)]
    [InlineData(AuthUtils.AdminRole)]
    public async Task DriverAndDispositionEnterAndDeleteDutyTimes(string role)
    {
        var driver = await CreateDriverAsync();
        var sender = role == AuthUtils.FahrerRole ? driver.Client
            : await api.ClientAsync(role == AuthUtils.AdminRole ? TestAccounts.AdminA : TestAccounts.DisponentA);

        await AddDutyAsync(sender, driver.Id, 13, 17, Tuesday);
        // The same day named twice is one entry.
        var all = await AddDutyAsync(sender, driver.Id, 8, 12, Thursday, Tuesday, Tuesday);

        Assert.Equal([(Tuesday, At(8), At(12)), (Tuesday, At(13), At(17)), (Thursday, At(8), At(12))], all.Select(Times));
        // Whoever entered them, the driver sees them, and the list of the drivers holds them as well.
        Assert.Equal(all, await ReadDutyAsync(driver.Client, driver.Id));
        var listed = await (await DispatcherAsync()).GetFromJsonAsync<FahrerListItemDto[]>("/api/v1/drivers");
        Assert.Equal(all, listed!.Single(item => item.FahrerId == driver.Id).Dienstzeiten);

        using var deleted = await sender.DeleteAsync($"/api/v1/duty-times/{all[0].Id}");
        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, deleted);
        Assert.Equal(all[1..], await ReadDutyAsync(driver.Client, driver.Id));
        using var again = await sender.DeleteAsync($"/api/v1/duty-times/{all[0].Id}");
        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, again);
    }

    [MariaDbFact]
    public async Task TimesOfADayDoNotOverlap()
    {
        var driver = await CreateDriverAsync();
        var first = await AddDutyAsync(driver.Client, driver.Id, 8, 12, Tuesday);

        // One of the days is taken, so none of them is entered.
        using var overlap = await PostDutyAsync(driver.Client, driver.Id, Entry(11, 14, Monday, Tuesday));
        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, overlap);
        Assert.Equal("Am Dienstag ist schon 08:00 bis 12:00 Uhr eingetragen. Bitte lösche diese Zeit oder wähle eine andere.",
            await overlap.Content.ReadFromJsonAsync<string>());
        Assert.Equal(first, await ReadDutyAsync(driver.Client, driver.Id));

        // One may start when the other ends, and another driver may have the same times.
        Assert.Equal(2, (await AddDutyAsync(driver.Client, driver.Id, 12, 14, Tuesday)).Length);
        var other = await CreateDriverAsync();
        Assert.Single(await AddDutyAsync(other.Client, other.Id, 8, 12, Tuesday));
    }

    [MariaDbFact]
    public async Task TheSameTimeSentTwiceAtOnceIsEnteredOnce()
    {
        var driver = await CreateDriverAsync();
        var disposition = await DispatcherAsync();

        var answers = await Task.WhenAll(new[] { driver.Client, disposition, driver.Client, disposition }
            .Select(sender => PostDutyAsync(sender, driver.Id, Entry(8, 12, Monday))));

        Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.OK);
        Assert.Equal(3, answers.Count(answer => answer.StatusCode == HttpStatusCode.Conflict));
        Assert.Single(await ReadDutyAsync(driver.Client, driver.Id));
    }

    // As the browser sends it: hours and minutes.
    [MariaDbTheory]
    [InlineData("""{"wochentage":[2],"von":"08:30","bis":"12:15"}""", HttpStatusCode.OK)]
    [InlineData("""{"wochentage":[],"von":"08:30","bis":"12:15"}""", HttpStatusCode.BadRequest)]
    [InlineData("""{"von":"08:30","bis":"12:15"}""", HttpStatusCode.BadRequest)]
    [InlineData("""{"wochentage":[2],"von":"abends","bis":"12:15"}""", HttpStatusCode.BadRequest)]
    [InlineData("""{"wochentage":[2]}""", HttpStatusCode.BadRequest)]
    public async Task RequestOfTheBrowserIsRead(string json, HttpStatusCode expected)
    {
        var driver = await CreateDriverAsync();

        using var response = await driver.Client.PostAsync($"/api/v1/drivers/{driver.Id}/duty-times", new StringContent(json, Encoding.UTF8, "application/json"));

        await ApiAssert.StatusAsync(expected, response);
        var stored = await driver.Client.GetStringAsync($"/api/v1/drivers/{driver.Id}/duty-times");
        if (expected == HttpStatusCode.OK)
            Assert.Contains("\"wochentag\":2,\"von\":\"08:30:00\",\"bis\":\"12:15:00\"", stored);
        else
            Assert.Equal("[]", stored);
    }

    [MariaDbFact]
    public async Task DriversReachOnlyTheirOwnDutyTimes()
    {
        var driver = await CreateDriverAsync();
        var time = (await AddDutyAsync(driver.Client, driver.Id, 8, 12, Monday))[0];

        foreach (var account in new[] { TestAccounts.FahrerA, TestAccounts.FahrerB, TestAccounts.DisponentB })
        {
            var other = await api.ClientAsync(account);
            using var read = await other.GetAsync($"/api/v1/drivers/{driver.Id}/duty-times");
            await ApiAssert.StatusAsync(HttpStatusCode.NotFound, read);
            using var added = await PostDutyAsync(other, driver.Id, Entry(13, 17, Monday));
            await ApiAssert.StatusAsync(HttpStatusCode.NotFound, added);
            using var deleted = await other.DeleteAsync($"/api/v1/duty-times/{time.Id}");
            await ApiAssert.StatusAsync(HttpStatusCode.NotFound, deleted);
        }

        Assert.Equal([time], await ReadDutyAsync(driver.Client, driver.Id));
    }

    [MariaDbFact]
    [Trait("Anforderung", "F18")]
    public async Task ADriverCanTakeAndGetRidesOutsideTheDutyTimes()
    {
        var driver = await CreateDriverAsync();
        var start = NextStart();
        var dayOfRide = start.DayOfWeek == DayOfWeek.Sunday ? Sunday : (int)start.DayOfWeek;
        // On the day of the ride, but later, and on another day at the time of the ride.
        await AddDutyAsync(driver.Client, driver.Id, 15, 18, dayOfRide);
        await AddDutyAsync(driver.Client, driver.Id, 8, 12, dayOfRide % 7 + 1);

        // On the own initiative, without a question.
        var open = await PlanAsync(start, null);
        using (var registered = await driver.Client.PostAsync($"/api/v1/rides/{open.Id}/self-registration", null))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, registered);
        Assert.Equal(driver.Id, (await ReadRideAsync(open.Id)).FahrerId);

        // By the disposition, with a new ride and with an existing one.
        Assert.Equal(driver.Id, (await PlanAsync(start.AddHours(2), driver.Id)).FahrerId);
        var assigned = await PlanAsync(start.AddHours(4), null);
        using (var response = await AssignAsync(assigned.Id, $"driver/{driver.Id}"))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.Equal(driver.Id, (await ReadRideAsync(assigned.Id)).FahrerId);
    }

    [MariaDbFact]
    public async Task DutyTimesMoveWithTheAccountToAnotherInitiative()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var driver = await CreateDriverAsync();
        var time = (await AddDutyAsync(admin, driver.Id, 8, 12, Monday))[0];
        Assert.Equal(api.Data.InitiativeA, await InitiativeOfAsync(time.Id));

        using var response = await admin.PutAsJsonAsync($"/api/v1/users/{driver.UserId}/initiative", new { InitiativeId = api.Data.InitiativeB });

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.Equal(api.Data.InitiativeB, await InitiativeOfAsync(time.Id));
        // The disposition there works with them.
        Assert.Equal([time], await ReadDutyAsync(await api.ClientAsync(TestAccounts.DisponentB), driver.Id));
    }

    [MariaDbFact]
    public async Task DutyTimesMoveWithTheAccountWhenItsInitiativeIsDeleted()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var initiativeId = await api.AddDeletableInitiativeAsync();
        // An admin who also drives, because an admin can be left in an initiative that is deleted.
        var driver = await CreateDriverAsync(AuthUtils.AdminRole);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == driver.UserId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.InitiativeId, initiativeId)));
        // The admin works in every initiative, and the entry takes the one of the driver.
        var time = (await AddDutyAsync(admin, driver.Id, 8, 12, Monday))[0];
        Assert.Equal(initiativeId, await InitiativeOfAsync(time.Id));

        using var response = await admin.DeleteAsync($"/api/v1/admin/initiatives/{initiativeId}");

        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, response);
        var defaultInitiativeId = await api.WithDbAsync(db => db.Initiativen.Where(item => item.Name == "Default").Select(item => item.Id).SingleAsync());
        Assert.Equal(defaultInitiativeId, await InitiativeOfAsync(time.Id));
    }

    [MariaDbFact]
    public async Task DeletedAccountTakesOnlyItsOwnDutyTimesAlong()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var (driver, other) = (await CreateDriverAsync(), await CreateDriverAsync());
        await AddDutyAsync(admin, driver.Id, 8, 12, Monday);
        var kept = await AddDutyAsync(admin, other.Id, 8, 12, Monday);

        using var response = await admin.DeleteAsync($"/api/v1/users/{driver.UserId}");

        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, response);
        Assert.Equal(0, await api.WithDbAsync(db => db.Dienstzeiten.CountAsync(item => item.FahrerId == driver.Id)));
        Assert.Equal(kept, await ReadDutyAsync(admin, other.Id));
    }

    [MariaDbFact]
    public async Task LogNamesPersonDaysAndTimes()
    {
        var driver = await CreateDriverAsync();
        var disposition = await DispatcherAsync();
        var added = await AddDutyAsync(disposition, driver.Id, 8, 12, Monday, Thursday);
        using var deleted = await driver.Client.DeleteAsync($"/api/v1/duty-times/{added[0].Id}");

        var entries = await api.WithDbAsync(db => db.AuditLogs.AsNoTracking()
            .Where(entry => entry.EntityType == "DriverDutyTime" && entry.EntityId == driver.Id.ToString())
            .OrderBy(entry => entry.Id).ToListAsync());

        Assert.Equal(["Created", "Deleted"], entries.Select(entry => entry.Action));
        Assert.Equal(driver.UserId, entries[1].UserId);
        Assert.NotEqual(driver.UserId, entries[0].UserId);
        Assert.All(entries, entry => Assert.Equal(api.Data.InitiativeA, entry.InitiativeId));
        Assert.Contains("\"days\":[1,4]", entries[0].MetadataJson);
        Assert.Contains("\"days\":[1]", entries[1].MetadataJson);
    }

    private static TimeOnly At(int hour) => new(hour, 0);

    private static CreateDienstzeitenRequest Entry(int from, int to, params int[]? days) => new(days, At(from), At(to));

    private static (int, TimeOnly, TimeOnly) Times(DienstzeitDto time) => (time.Wochentag, time.Von, time.Bis);

    private async Task<(int UserId, int Id, HttpClient Client)> CreateDriverAsync(params string[] otherRoles)
    {
        var (userId, email) = await api.CreateExtraAccountAsync([AuthUtils.FahrerRole, .. otherRoles]);
        var id = await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == userId).Select(item => item.Id).SingleAsync());
        return (userId, id, await api.LoginAsync(email, SeededApiFixture.Password));
    }

    private static Task<HttpResponseMessage> PostDutyAsync(HttpClient client, int driverId, CreateDienstzeitenRequest request)
        => client.PostAsJsonAsync($"/api/v1/drivers/{driverId}/duty-times", request);

    private static async Task<DienstzeitDto[]> AddDutyAsync(HttpClient client, int driverId, int from, int to, params int[] days)
    {
        using var response = await PostDutyAsync(client, driverId, Entry(from, to, days));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<DienstzeitDto[]>())!;
    }

    private static async Task<DienstzeitDto[]> ReadDutyAsync(HttpClient client, int driverId)
        => (await client.GetFromJsonAsync<DienstzeitDto[]>($"/api/v1/drivers/{driverId}/duty-times"))!;

    private Task<int> InitiativeOfAsync(int id)
        => api.WithDbAsync(db => db.Dienstzeiten.Where(item => item.Id == id).Select(item => item.InitiativeId).SingleAsync());

    private async Task<FahrtenDto> PlanAsync(DateTime departure, int? driverId)
        => await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", new CreateFahrtRequest(
            new FahrtMetaDto("Testfahrt", departure.Date, null, "Testziel", "standard", departure, null, null, "Offen", driverId, await AddVehicleAsync(8), null),
            [Passenger("Ada") with { Startzeit = departure }])));
}
