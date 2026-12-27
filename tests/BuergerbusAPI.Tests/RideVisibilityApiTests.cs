using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using Xunit;

namespace BuergerbusAPI.Tests;

// The tests search the raw answer, so a field added later cannot leak unnoticed.
[Trait("Bereich", "Rollen")]
[Trait("Anforderung", "F14")]
public sealed class RideVisibilityApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private static int lastDay;

    // What a driver needs to pick somebody up.
    private static readonly string[] ForTheTour =
        ["Gastvorname", "Gastnachname", "+49 000 111", "Abholstelle 1", "Zielstelle 2", "Fahrtbemerkung", "Test Disponent A"];

    // Master data that stands in the list of the passengers, not in the rides.
    private static readonly string[] OnlyInMasterData = ["gastmail@example.invalid", "Gastbemerkung"];

    // Master data of the passenger, only for planning.
    private static readonly string[] OnlyForPlanning = ["Wohnanschrift 3", .. OnlyInMasterData];

    private static readonly string[] Personal = [.. ForTheTour, .. OnlyForPlanning, "Titel mit Namen"];

    [MariaDbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DriversSeeRidesOfOthersWithoutPersonalData(bool isAssigned)
    {
        var (_, driver) = await LoginWithRolesAsync(AuthUtils.FahrerRole);
        int? colleague = isAssigned ? api.Data.DriverIds[TestAccounts.FahrerA.Key] : null;
        var start = NextStart();
        var rideId = await CreateRideAsync(Request(start, colleague));

        foreach (var ride in await ReadRideAsync(driver, rideId))
        {
            AssertContainsNone(ride, Personal);
            Assert.Equal("Standardfahrt", ride.GetProperty("titel").GetString());
            Assert.Equal(start.Date, ride.GetProperty("datum").GetDateTime());
            Assert.Equal(start, ride.GetProperty("startzeit").GetDateTime());
            Assert.Equal(start.AddMinutes(30), ride.GetProperty("endzeit").GetDateTime());
            Assert.Equal(api.Data.VehicleA, ride.GetProperty("fahrzeugId").GetInt32());
            Assert.Equal(isAssigned ? "Zugewiesen" : "Offen", ride.GetProperty("status").GetString());
            Assert.Equal(2, ride.GetProperty("anzahlFahrgaeste").GetInt32());
            Assert.Equal(isAssigned, ride.GetProperty("fahrerEingetragen").GetBoolean());
            Assert.True(ride.GetProperty("nurUebersicht").GetBoolean());
            // The ids would still tell which colleague drives and who planned the ride.
            Assert.Equal(JsonValueKind.Null, ride.GetProperty("fahrerId").ValueKind);
            Assert.Equal(JsonValueKind.Null, ride.GetProperty("angelegtVonUserId").ValueKind);
        }
    }

    [MariaDbFact]
    public async Task DriversSeeWhatTheyNeedForTheirOwnRides()
    {
        var (id, driver) = await LoginWithRolesAsync(AuthUtils.FahrerRole);
        var driverId = await DriverIdAsync(id);
        var start = NextStart();
        var rideId = await CreateRideAsync(Request(start, driverId));

        foreach (var ride in await ReadRideAsync(driver, rideId))
        {
            AssertContainsAll(ride, [.. ForTheTour, "Titel mit Namen"]);
            AssertContainsNone(ride, OnlyForPlanning);
            Assert.Equal(driverId, ride.GetProperty("fahrerId").GetInt32());
            Assert.False(ride.GetProperty("nurUebersicht").GetBoolean());
            Assert.DoesNotMatch("\"fahrgastId\":\\d", ride.ToString());
            Assert.DoesNotContain("\"istTemporaer\":true", ride.ToString());
            var passengers = ride.GetProperty("teilnehmer");
            Assert.Equal(2, passengers.GetArrayLength());
            var segment = passengers[0].GetProperty("teilstrecken")[0];
            Assert.Equal(start, segment.GetProperty("startzeit").GetDateTime());
            Assert.Equal(start.AddMinutes(30), segment.GetProperty("endzeit").GetDateTime());
        }
    }

    [MariaDbFact]
    public async Task DriversCheckOffWithTheIdTheySee()
    {
        var (id, driver) = await LoginWithRolesAsync(AuthUtils.FahrerRole);
        var rideId = await CreateRideAsync(Request(NextStart(), await DriverIdAsync(id)));
        var passengerId = (await ReadListedRideAsync(driver, rideId)).GetProperty("teilnehmer")[0].GetProperty("id").GetInt32();

        using (var check = await driver.PatchAsJsonAsync($"/api/v1/participants/{passengerId}/completion", new FahrtTeilnehmerCheckDto(true)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, check);

        foreach (var ride in await ReadRideAsync(driver, rideId))
        {
            Assert.True(ride.GetProperty("teilnehmer")[0].GetProperty("istAbgehakt").GetBoolean());
            Assert.Equal(JsonValueKind.String, ride.GetProperty("teilnehmer")[0].GetProperty("abgehaktAm").ValueKind);
        }
    }

    // Checking off passengers leaves the end of the ride as it was planned, for the calendar and the occupancy.
    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARideInProgressKeepsItsEnd(bool withArrival)
    {
        var (_, driver) = await LoginWithRolesAsync(AuthUtils.FahrerRole);
        var guest = await api.ClientAsync(TestAccounts.GastA);
        var start = NextStart();
        var request = Request(start, api.Data.DriverIds[TestAccounts.FahrerA.Key]);
        var passenger = request.Teilnehmer[0] with { Endzeit = null };
        var rideId = await CreateRideAsync(request with
        {
            Fahrt = request.Fahrt with { Endzeit = start.AddHours(3) },
            Teilnehmer = [passenger, passenger with { Startzeit = start.AddMinutes(90), Endzeit = withArrival ? start.AddHours(2) : null }]
        });
        foreach (var ride in await ReadRideAsync(driver, rideId))
            Assert.Equal(start.AddHours(3), ride.GetProperty("endzeit").GetDateTime());
        Assert.Equal(start.AddHours(3), await ReadEndOfOccupancyAsync(guest, start));

        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var passengerId = (await ReadListedRideAsync(dispatcher, rideId)).GetProperty("teilnehmer")[0].GetProperty("id").GetInt32();
        using (var check = await dispatcher.PatchAsJsonAsync($"/api/v1/participants/{passengerId}/completion", new FahrtTeilnehmerCheckDto(true)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, check);

        foreach (var ride in await ReadRideAsync(driver, rideId))
            Assert.Equal(start.AddHours(3), ride.GetProperty("endzeit").GetDateTime());
        Assert.Equal(start.AddHours(3), await ReadEndOfOccupancyAsync(guest, start));
    }

    // Old rides have the pickup address only at the passenger, without a route segment.
    [MariaDbFact]
    public async Task DriversSeeTheAddressOfOldRidesWithoutRouteSegments()
    {
        var (id, driver) = await LoginWithRolesAsync(AuthUtils.FahrerRole);
        var rideId = await CreateRideAsync(Request(NextStart(), await DriverIdAsync(id)));
        await api.WithDbAsync(db => db.Teilstrecken.Where(item => item.FahrtId == rideId).ExecuteDeleteAsync());

        foreach (var ride in await ReadRideAsync(driver, rideId))
        {
            AssertContainsAll(ride, ["Wohnanschrift 3"]);
            Assert.Equal(2, ride.GetProperty("anzahlFahrgaeste").GetInt32());
        }
    }

    [MariaDbFact]
    [Trait("Anforderung", "F18")]
    public async Task PersonalDataAppearsWithTheRegistrationAndDisappearsWithIt()
    {
        var (_, driver) = await LoginWithRolesAsync(AuthUtils.FahrerRole);
        var rideId = await CreateRideAsync(Request(NextStart()));
        var path = $"/api/v1/rides/{rideId}/self-registration";

        using (var registration = await driver.PostAsync(path, null))
        {
            await ApiAssert.StatusAsync(HttpStatusCode.OK, registration);
            AssertContainsNone(await registration.Content.ReadFromJsonAsync<JsonElement>(), Personal);
        }
        foreach (var ride in await ReadRideAsync(driver, rideId))
            AssertContainsAll(ride, ForTheTour);

        using (var withdrawal = await driver.DeleteAsync(path))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, withdrawal);
        foreach (var ride in await ReadRideAsync(driver, rideId))
            AssertContainsNone(ride, Personal);
    }

    // The theme is meant for everybody, the title of a rental is the name of the renter.
    [MariaDbTheory]
    [InlineData("theme", "Titel mit Namen")]
    [InlineData("Themenfahrt", "Titel mit Namen")]
    [InlineData("rental", "Vermietung")]
    [InlineData("Vermietung", "Vermietung")]
    [InlineData("standard", "Standardfahrt")]
    public async Task OnlyTheTitleOfAThemeRideIsForEverybody(string type, string expectedTitle)
    {
        var (_, driver) = await LoginWithRolesAsync(AuthUtils.FahrerRole);
        var request = Request(NextStart(), type: type);
        var rideId = await CreateRideAsync(request);

        foreach (var ride in await ReadRideAsync(driver, rideId))
        {
            Assert.Equal(expectedTitle, ride.GetProperty("titel").GetString());
            Assert.Equal(type, ride.GetProperty("fahrttyp").GetString());
            Assert.Equal(request.Fahrt.DatumBis, ride.GetProperty("datumBis").Deserialize<DateTime?>());
            AssertContainsNone(ride, [.. ForTheTour, .. OnlyForPlanning]);
        }
    }

    [MariaDbTheory]
    [InlineData(AuthUtils.AdminRole)]
    [InlineData(AuthUtils.DisponentRole)]
    [InlineData(AuthUtils.DisponentRole, AuthUtils.FahrerRole)]
    [InlineData(AuthUtils.AdminRole, AuthUtils.GastRole)]
    public async Task PlannersSeeTheWholeRide(params string[] roles)
    {
        var (_, planner) = await LoginWithRolesAsync(roles);
        var colleague = api.Data.DriverIds[TestAccounts.FahrerA.Key];
        var rideId = await CreateRideAsync(Request(NextStart(), colleague));

        foreach (var ride in await ReadRideAsync(planner, rideId))
        {
            AssertContainsAll(ride, [.. ForTheTour, "Wohnanschrift 3", "Titel mit Namen"]);
            // It would come once more with every segment of every ride.
            AssertContainsNone(ride, OnlyInMasterData);
            Assert.Matches("\"fahrgastId\":\\d", ride.ToString());
            Assert.Contains("\"istTemporaer\":true", ride.ToString());
            Assert.Equal(colleague, ride.GetProperty("fahrerId").GetInt32());
            Assert.Equal(2, ride.GetProperty("anzahlFahrgaeste").GetInt32());
            Assert.False(ride.GetProperty("nurUebersicht").GetBoolean());
        }
    }

    // The driver profile stays in the database when the role is taken away.
    [MariaDbFact]
    public async Task FormerDriversSeeOnlyWhatGuestsSeeOfTheirOldRides()
    {
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var start = NextStart();
        var rideId = await CreateRideAsync(Request(start, await DriverIdAsync(id)));
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        using (var change = await admin.PutAsJsonAsync($"/api/v1/users/{id}/roles", new UpdateRolesRequest([AuthUtils.GastRole], null)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, change);
        var guest = await api.LoginAsync(email, SeededApiFixture.Password);

        foreach (var path in new[] { CalendarPaths.Rides(start), $"/api/v1/rides/{rideId}" })
        {
            using var response = await guest.GetAsync(path);
            await ApiAssert.StatusAsync(HttpStatusCode.Forbidden, response);
        }
        AssertOnlyVehicleAndTime(Assert.Single(await ReadOccupancyAsync(guest, start)));
    }

    [MariaDbTheory]
    [InlineData("standard")]
    [InlineData("theme")]
    [InlineData("rental")]
    public async Task GuestsSeeWhichVehicleIsTakenAndWhen(string type)
    {
        var guest = await api.ClientAsync(TestAccounts.GastA);
        var start = NextStart();
        var request = Request(start, type: type);
        await CreateRideAsync(request with { Fahrt = request.Fahrt with { Endzeit = start.AddHours(20) } });

        var entry = Assert.Single(await ReadOccupancyAsync(guest, start));

        AssertOnlyVehicleAndTime(entry);
        Assert.Equal(api.Data.VehicleA, entry.GetProperty("fahrzeugId").GetInt32());
        Assert.Equal(start.AddHours(20), entry.GetProperty("bis").GetDateTime());
    }

    [MariaDbTheory]
    [InlineData("Gespeichert")]
    [InlineData("Entwurf")]
    [InlineData("Storniert")]
    [InlineData("Cancelled")]
    public async Task DraftsAndCancelledRidesDoNotTakeAVehicle(string status)
    {
        var start = NextStart();
        var rideId = await CreateRideAsync(Request(start));

        // The calendar of the guests is the same for everybody, also for those who see the drafts elsewhere.
        foreach (var account in new[] { TestAccounts.GastA, TestAccounts.FahrerA, TestAccounts.DisponentA })
        {
            var client = await api.ClientAsync(account);
            await ChangeRideAsync(rideId, setters => setters.SetProperty(ride => ride.Status, "Abgeschlossen"));
            Assert.Single(await ReadOccupancyAsync(client, start));
            await ChangeRideAsync(rideId, setters => setters.SetProperty(ride => ride.Status, status));
            Assert.Empty(await ReadOccupancyAsync(client, start));
        }
    }

    [MariaDbFact]
    public async Task RidesWithoutAVehicleOrAStartTakeNoVehicle()
    {
        var guest = await api.ClientAsync(TestAccounts.GastA);
        var start = NextStart();
        var rideId = await CreateRideAsync(Request(start));
        Assert.Single(await ReadOccupancyAsync(guest, start));

        // A draft can be published by assigning a driver, before anybody has entered the start.
        await ChangeRideAsync(rideId, setters => setters.SetProperty(ride => ride.Startzeit, default(DateTime)));
        Assert.Empty(await ReadOccupancyAsync(guest, default));

        await ChangeRideAsync(rideId, setters => setters
            .SetProperty(ride => ride.FahrzeugId, (int?)null)
            .SetProperty(ride => ride.Startzeit, start));
        Assert.Empty(await ReadOccupancyAsync(guest, start));
    }

    // Rides from earlier versions can lack an end.
    [MariaDbTheory]
    [InlineData("standard")]
    [InlineData("rental")]
    [InlineData("Vermietung")]
    public async Task WithoutAnEndTheUsualDurationCounts(string type)
    {
        var guest = await api.ClientAsync(TestAccounts.GastA);
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var settings = await admin.GetFromJsonAsync<SystemSettingsDto>("/api/v1/admin/settings");
        using (var change = await admin.PutAsJsonAsync("/api/v1/admin/settings", settings! with { DefaultRideDurationMinutes = 75 }))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, change);
        var start = NextStart();
        var nextDay = NextStart(); // A rental lasts until then.
        var rideId = await CreateRideAsync(Request(start, type: type));

        await ChangeRideAsync(rideId, setters => setters.SetProperty(ride => ride.Endzeit, (DateTime?)null));

        Assert.Equal(type == "standard" ? start.AddMinutes(75) : nextDay.Date.AddDays(1), await ReadEndOfOccupancyAsync(guest, start));

        await ChangeRideAsync(rideId, setters => setters.SetProperty(ride => ride.DatumBis, (DateTime?)null));

        Assert.Equal(type == "standard" ? start.AddMinutes(75) : start.Date.AddDays(1), await ReadEndOfOccupancyAsync(guest, start));
    }

    // The last check mark notes its moment in UTC, apart from the end. The passengers may have been checked off
    // days later or too early.
    [MariaDbTheory]
    [InlineData(-3)]
    [InlineData(3)]
    public async Task TheMomentOfTheLastCheckMarkIsNotTheEnd(int daysFromToday)
    {
        var guest = await api.ClientAsync(TestAccounts.GastA);
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var start = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(daysFromToday).ToDateTime(new TimeOnly(9, 0));
        var request = Request(start);
        var rideId = await CreateRideAsync(request with
        {
            Teilnehmer = [request.Teilnehmer[0] with { Startzeit = start.AddHours(4), Endzeit = null }],
            Fahrt = request.Fahrt with { Endzeit = start.AddHours(5) }
        });

        foreach (var passenger in (await ReadListedRideAsync(dispatcher, rideId)).GetProperty("teilnehmer").EnumerateArray())
        {
            using var check = await dispatcher.PatchAsJsonAsync(
                $"/api/v1/participants/{passenger.GetProperty("id").GetInt32()}/completion", new FahrtTeilnehmerCheckDto(true));
            await ApiAssert.StatusAsync(HttpStatusCode.OK, check);
        }

        var completed = await ReadListedRideAsync(dispatcher, rideId);
        Assert.Equal("Abgeschlossen", completed.GetProperty("status").GetString());
        Assert.Equal(start.AddHours(5), completed.GetProperty("endzeit").GetDateTime());
        Assert.Equal(start.AddHours(5), await ReadEndOfOccupancyAsync(guest, start));
        Assert.NotNull(await api.WithDbAsync(db => db.Fahrten.Where(ride => ride.Id == rideId).Select(ride => ride.AbgeschlossenAm).SingleAsync()));
    }

    // Saving a ride rejects such an end today, but it can be in older data.
    [MariaDbFact]
    public async Task AnEndBeforeTheStartDoesNotCount()
    {
        var guest = await api.ClientAsync(TestAccounts.GastA);
        var start = NextStart();
        var rideId = await CreateRideAsync(Request(start));

        await ChangeRideAsync(rideId, setters => setters.SetProperty(ride => ride.Endzeit, start.AddHours(-8)));

        Assert.True(await ReadEndOfOccupancyAsync(guest, start) > start);
    }

    [MariaDbFact]
    public async Task GuestsSeeOnlyTheVehiclesOfTheirInitiative()
    {
        // The test data has one ride in each initiative at the same time.
        foreach (var (account, vehicle) in new[] { (TestAccounts.GastA, api.Data.VehicleA), (TestAccounts.GastB, api.Data.VehicleB) })
        {
            var occupancy = await ReadAsync(await api.ClientAsync(account), CalendarPaths.Occupancy(TestData.FirstDay));

            Assert.Equal([vehicle], occupancy.EnumerateArray().Select(entry => entry.GetProperty("fahrzeugId").GetInt32()).Distinct());
        }
    }

    private static void AssertOnlyVehicleAndTime(JsonElement entry)
        => Assert.Equal(["fahrzeugId", "von", "bis"], entry.EnumerateObject().Select(field => field.Name));

    private static async Task<JsonElement[]> ReadOccupancyAsync(HttpClient client, DateTime start)
        => (await ReadAsync(client, CalendarPaths.Occupancy(start))).EnumerateArray().Where(entry => entry.GetProperty("von").GetDateTime() == start).ToArray();

    private static async Task<DateTime> ReadEndOfOccupancyAsync(HttpClient client, DateTime start)
        => Assert.Single(await ReadOccupancyAsync(client, start)).GetProperty("bis").GetDateTime();

    private Task<int> ChangeRideAsync(int rideId, Action<UpdateSettersBuilder<Fahrten>> change)
        => api.WithDbAsync(db => db.Fahrten.Where(ride => ride.Id == rideId).ExecuteUpdateAsync(change));

    private static void AssertContainsAll(JsonElement ride, string[] values)
    {
        var text = ride.ToString();
        Assert.All(values, value => Assert.Contains(value, text));
    }

    private static void AssertContainsNone(JsonElement ride, string[] values)
    {
        var text = ride.ToString();
        Assert.All(values, value => Assert.DoesNotContain(value, text));
    }

    private static async Task<JsonElement> ReadListedRideAsync(HttpClient client, int rideId)
        => (await ReadRideAsync(client, rideId))[0];

    // The ride as it stands in the list of its day and on its own.
    private static async Task<JsonElement[]> ReadRideAsync(HttpClient client, int rideId)
    {
        var single = await ReadAsync(client, $"/api/v1/rides/{rideId}");
        var list = await ReadAsync(client, CalendarPaths.Rides(single.GetProperty("datum").GetDateTime()));
        return [list.EnumerateArray().Single(ride => ride.GetProperty("id").GetInt32() == rideId), single];
    }

    // Without escaping, so that the texts can be found as they were entered.
    private static async Task<JsonElement> ReadAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return JsonSerializer.Deserialize<JsonElement>(JsonSerializer.Serialize(json, Readable));
    }

    private static readonly JsonSerializerOptions Readable = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // Every ride gets its own day, so drivers and vehicles never overlap.
    private static DateTime NextStart() => new DateTime(2032, 1, 1, 9, 0, 0).AddDays(Interlocked.Increment(ref lastDay));

    private CreateFahrtRequest Request(DateTime start, int? driverId = null, string type = "standard")
    {
        var end = start.AddMinutes(30);
        var isRental = type is "rental" or "Vermietung";
        return new CreateFahrtRequest(
            new FahrtMetaDto("Titel mit Namen", start.Date, isRental ? start.Date.AddDays(1) : null, "Zielstelle 2", type,
                start, end, "Fahrtbemerkung", "Offen", driverId, api.Data.VehicleA, null),
            isRental
                ? []
                : [new CreateFahrtTeilnehmerDto(null, "Gastvorname", "Gastnachname", null, "+49 000 111", false,
                    "Abholstelle 1", "Zielstelle 2", start, end, 1, null)]);
    }

    // Enters the first passenger twice: once linked with master data, which has more than the ride itself, and once without.
    private async Task<int> CreateRideAsync(CreateFahrtRequest request)
    {
        var guestId = await api.WithDbAsync(async db =>
        {
            var guest = new Fahrgast
            {
                Vorname = "Gastvorname",
                Nachname = "Gastnachname",
                Adresse = "Wohnanschrift 3",
                Email = "gastmail@example.invalid",
                Telefonnummer = "+49 000 111",
                Bemerkung = "Gastbemerkung",
                AngelegtAm = DateTime.UtcNow,
                Aktiv = true,
                InitiativeId = api.Data.InitiativeA
            };
            db.Fahrgaeste.Add(guest);
            await db.SaveChangesAsync();
            return guest.Id;
        });
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        using var response = await dispatcher.PostAsJsonAsync("/api/v1/rides",
            request with { Teilnehmer = [.. request.Teilnehmer.Take(1).Select(item => item with { FahrgastId = guestId }), .. request.Teilnehmer] });
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private async Task<(int Id, HttpClient Client)> LoginWithRolesAsync(params string[] roles)
    {
        var (id, email) = await api.CreateExtraAccountAsync(roles);
        return (id, await api.LoginAsync(email, SeededApiFixture.Password));
    }

    private Task<int> DriverIdAsync(int userId)
        => api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == userId).Select(item => item.Id).SingleAsync());
}
