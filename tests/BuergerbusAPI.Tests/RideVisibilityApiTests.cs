using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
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

    // Master data of the passenger, only for planning.
    private static readonly string[] OnlyForPlanning = ["Wohnanschrift 3", "gastmail@example.invalid", "Gastbemerkung"];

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

    // The first check mark empties the end of the ride. The calendar then takes the last time of the
    // passengers, which the overview does not contain.
    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheOverviewKeepsTheEndOfARideInProgress(bool withArrival)
    {
        var (_, driver) = await LoginWithRolesAsync(AuthUtils.FahrerRole);
        var start = NextStart();
        var request = Request(start, api.Data.DriverIds[TestAccounts.FahrerA.Key]);
        var passenger = request.Teilnehmer[0] with { Endzeit = null };
        var rideId = await CreateRideAsync(request with
        {
            Fahrt = request.Fahrt with { Endzeit = start.AddHours(3) },
            Teilnehmer = [passenger, passenger with { Startzeit = start.AddHours(1), Endzeit = withArrival ? start.AddHours(2) : null }]
        });
        foreach (var ride in await ReadRideAsync(driver, rideId))
            Assert.Equal(start.AddHours(3), ride.GetProperty("endzeit").GetDateTime());

        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var passengerId = (await ReadListedRideAsync(dispatcher, rideId)).GetProperty("teilnehmer")[0].GetProperty("id").GetInt32();
        using (var check = await dispatcher.PatchAsJsonAsync($"/api/v1/participants/{passengerId}/completion", new FahrtTeilnehmerCheckDto(true)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, check);

        foreach (var ride in await ReadRideAsync(driver, rideId))
            Assert.Equal(start.AddHours(withArrival ? 2 : 1), ride.GetProperty("endzeit").Deserialize<DateTime?>());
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
    public async Task PlannersSeeEverything(params string[] roles)
    {
        var (_, planner) = await LoginWithRolesAsync(roles);
        var colleague = api.Data.DriverIds[TestAccounts.FahrerA.Key];
        var rideId = await CreateRideAsync(Request(NextStart(), colleague));

        foreach (var ride in await ReadRideAsync(planner, rideId))
        {
            AssertContainsAll(ride, Personal);
            Assert.Matches("\"fahrgastId\":\\d", ride.ToString());
            Assert.Contains("\"istTemporaer\":true", ride.ToString());
            Assert.Equal(colleague, ride.GetProperty("fahrerId").GetInt32());
            Assert.Equal(2, ride.GetProperty("anzahlFahrgaeste").GetInt32());
            Assert.False(ride.GetProperty("nurUebersicht").GetBoolean());
        }
    }

    // The driver profile stays in the database when the role is taken away.
    [MariaDbFact]
    public async Task FormerDriversSeeNoPersonalDataOfTheirOldRides()
    {
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var rideId = await CreateRideAsync(Request(NextStart(), await DriverIdAsync(id)));
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        using (var change = await admin.PutAsJsonAsync($"/api/v1/users/{id}/roles", new UpdateRolesRequest([AuthUtils.GastRole], null)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, change);
        var guest = await api.LoginAsync(email, SeededApiFixture.Password);

        AssertContainsNone(await ReadListedRideAsync(guest, rideId), Personal);
    }

    [MariaDbTheory]
    [InlineData("standard", "Standardfahrt")]
    [InlineData("rental", "Vermietung")]
    public async Task GuestsSeeNeitherPersonalDataNorTheNumberOfPassengers(string type, string expectedTitle)
    {
        var guest = await api.ClientAsync(TestAccounts.GastA);
        var ride = await ReadListedRideAsync(guest, await CreateRideAsync(Request(NextStart(), type: type)));

        AssertContainsNone(ride, Personal);
        Assert.Equal(expectedTitle, ride.GetProperty("titel").GetString());
        Assert.Equal(JsonValueKind.Null, ride.GetProperty("anzahlFahrgaeste").ValueKind);
    }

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
        => (await ReadAsync(client, "/api/v1/rides")).EnumerateArray().Single(ride => ride.GetProperty("id").GetInt32() == rideId);

    // The ride as it stands in the list and on its own.
    private static async Task<JsonElement[]> ReadRideAsync(HttpClient client, int rideId)
        => [await ReadListedRideAsync(client, rideId), await ReadAsync(client, $"/api/v1/rides/{rideId}")];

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
