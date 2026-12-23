using System.Globalization;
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

// Rides as a file for the own calendar (F11): who gets which ride, and what the file says about it. Such calendars
// often belong to somebody else, so the tests search the whole file for everything personal. That guests get neither
// file is tested in EndpointRulesApiTests, the format in CalendarFileTests.
[Trait("Bereich", "Rollen")]
[Trait("Anforderung", "F11")]
public sealed class RideCalendarApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string OwnRides = "/api/v1/rides/mine/calendar";
    private const string NotTheDriver = "Du bist für diese Fahrt nicht als Fahrer eingetragen.";
    private const string NotPlanned = "Diese Fahrt ist nicht fest geplant. Entwürfe und abgesagte Fahrten kommen nicht in den Kalender.";

    private static readonly string[] Personal =
    [
        "Titel mit Namen", "Zielstelle", "Fahrtbemerkung", "Gastvorname", "Gastnachname", "+49 000", "Abholstelle", "Klingel defekt", "Rollator",
        "Wohnanschrift", "gastmail@", "Gastbemerkung", "Test Disponent A", "disponent.a@", "Test Extra", "extra-"
    ];

    private static int lastDay;

    [MariaDbTheory]
    [InlineData("disponent.a")]
    [InlineData("admin.a")]
    [InlineData(null)]
    public async Task TheFileOfARideHasTimesAndVehicleButNothingPersonal(string? planner)
    {
        var (driver, driverId) = await NewDriverAsync();
        var client = planner is null ? driver : await api.ClientAsync(TestAccounts.ByKey(planner));
        var start = NextStart();
        var id = await CreateRideAsync(Request(start, driverId, tour: "Nord, Süd"));

        // The file has whole seconds.
        var before = DateTime.UtcNow.AddSeconds(-1);
        using var response = await client.GetAsync(PathOf(id));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.Equal("text/calendar; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        Assert.Equal($"buergerbus-fahrt-{id}.ics", response.Content.Headers.ContentDisposition?.FileName);
        var ride = Assert.Single(Read(await response.Content.ReadAsByteArrayAsync()));

        Assert.InRange(ride.StampUtc, before, DateTime.UtcNow);
        Assert.Equal((start, start.AddMinutes(30)), (ride.Start, ride.End));
        Assert.Equal("Bürgerbus: Standardfahrt", ride.Title);
        Assert.Equal(["Fahrzeug: Testbus A (TEST-A1)", "Tour: Nord, Süd", "Fahrgäste: 2", AsOf(ride)], ride.Description.Split('\n'));
        Assert.Equal($"fahrt-{id}@example.invalid", ride.Uid);
    }

    [MariaDbFact]
    public async Task EveryOwnRideIsInTheFileWithItsVehicle()
    {
        var (driver, driverId) = await NewDriverAsync();
        var secondVehicle = await api.WithDbAsync(async db =>
        {
            var vehicle = new Fahrzeug
            {
                Bezeichnung = "Testbus, zweiter",
                Kennzeichen = "TEST-A2",
                Kapazitaet = 8,
                Status = "Einsatzbereit",
                Aktiv = true,
                Betriebsaufnahme = new DateTime(2026, 1, 1),
                InitiativeId = api.Data.InitiativeA
            };
            db.Fahrzeuge.Add(vehicle);
            await db.SaveChangesAsync();
            return vehicle.Id;
        });
        int[] ids = [await CreateRideAsync(Request(NextStart(), driverId)), await CreateRideAsync(Request(NextStart(), driverId, vehicleId: secondVehicle))];

        using var response = await driver.GetAsync(OwnRides);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.Equal("text/calendar; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        Assert.Equal("buergerbus-meine-fahrten.ics", response.Content.Headers.ContentDisposition?.FileName);

        var rides = Read(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(ids, rides.Select(IdOf));
        Assert.All(rides, ride => Assert.Equal("Bürgerbus: Standardfahrt", ride.Title));
        Assert.Equal(["Fahrzeug: Testbus A (TEST-A1)", "Fahrzeug: Testbus, zweiter (TEST-A2)"], rides.Select(ride => ride.Description.Split('\n')[0]));
    }

    // The title of a theme ride is meant for everybody, that of a rental is the name of the renter.
    [MariaDbTheory]
    [InlineData("Themenfahrt", "Bürgerbus: Kaffee, Kuchen; „Größe“ \\ Überlingen", true)]
    [InlineData("Vermietung", "Bürgerbus: Vermietung", false)]
    public async Task OnlyAThemeRideKeepsItsTitle(string type, string expected, bool hasPassengers)
    {
        var id = await CreateRideAsync(Request(NextStart(), type: type, title: "Kaffee, Kuchen; „Größe“ \\ Überlingen"));

        var ride = await ReadRideAsync(await api.ClientAsync(TestAccounts.DisponentA), id);

        Assert.Equal(expected, ride.Title);
        Assert.DoesNotContain("Kaffee", ride.Description, StringComparison.Ordinal);
        Assert.Equal(hasPassengers, ride.Description.Contains("Fahrgäste:", StringComparison.Ordinal));
    }

    [MariaDbFact]
    public async Task DriversGetNoFileOfARideThatSomebodyElseDrives()
    {
        var (driver, driverId) = await NewDriverAsync();
        var planner = await api.ClientAsync(TestAccounts.DisponentA);
        var colleague = api.Data.DriverIds[TestAccounts.FahrerA.Key];
        int[] others =
        [
            await CreateRideAsync(Request(NextStart(), colleague)),
            await CreateRideAsync(Request(NextStart())),
            await CreateRideAsync(Request(NextStart(), type: "Vermietung")),
        ];
        var formerlyOwn = await CreateRideAsync(Request(NextStart(), driverId));
        Assert.Equal([formerlyOwn], (await ReadOwnRidesAsync(driver)).Select(IdOf));

        using (var change = await planner.PatchAsync($"/api/v1/rides/{formerlyOwn}/driver/{colleague}", null))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, change);

        foreach (var id in (int[])[.. others, formerlyOwn])
        {
            Assert.Equal(NotTheDriver, await ReadRefusalAsync(driver, PathOf(id), HttpStatusCode.Forbidden));
            Assert.Equal(id, IdOf(await ReadRideAsync(planner, id)));
        }

        await AssertNoOwnRidesAsync(driver);
    }

    // Older data: the role without the profile that belongs to it, see docs/driver-role-coupling.md. Such an account must
    // not count as the driver of the rides that have none.
    [MariaDbFact]
    public async Task ADriverWithoutProfileGetsNoRides()
    {
        var (driver, driverId) = await NewDriverAsync();
        await api.WithDbAsync(db => db.Fahrer.Where(item => item.Id == driverId).ExecuteDeleteAsync());
        var id = await CreateRideAsync(Request(NextStart()));

        Assert.Equal(NotTheDriver, await ReadRefusalAsync(driver, PathOf(id), HttpStatusCode.Forbidden));
        await AssertNoOwnRidesAsync(driver);
    }

    [MariaDbTheory]
    [InlineData("Gespeichert", HttpStatusCode.NotFound)]
    [InlineData("Entwurf", HttpStatusCode.NotFound)]
    [InlineData("Storniert", HttpStatusCode.BadRequest)]
    public async Task DraftsAndCancelledRidesAreInNoFile(string status, HttpStatusCode forDrivers)
    {
        var (driver, driverId) = await NewDriverAsync();
        var id = await CreateRideAsync(Request(NextStart(), driverId));
        await ChangeRideAsync(id, setters => setters.SetProperty(ride => ride.Status, status));

        Assert.Equal(NotPlanned, await ReadRefusalAsync(await api.ClientAsync(TestAccounts.DisponentA), PathOf(id), HttpStatusCode.BadRequest));
        Assert.Equal(forDrivers == HttpStatusCode.NotFound ? "Fahrt wurde nicht gefunden." : NotPlanned, await ReadRefusalAsync(driver, PathOf(id), forDrivers));
        await AssertNoOwnRidesAsync(driver);
    }

    // Older data: a ride that is published without a departure. No calendar has a place for it.
    [MariaDbFact]
    public async Task ARideWithoutADepartureIsInNoFile()
    {
        var (driver, driverId) = await NewDriverAsync();
        var id = await CreateRideAsync(Request(NextStart(), driverId));
        await ChangeRideAsync(id, setters => setters.SetProperty(ride => ride.Startzeit, default(DateTime)).SetProperty(ride => ride.Endzeit, (DateTime?)null));

        Assert.Equal(NotPlanned, await ReadRefusalAsync(driver, PathOf(id), HttpStatusCode.BadRequest));
        await AssertNoOwnRidesAsync(driver);
    }

    [MariaDbFact]
    public async Task ARideWithoutVehicleSaysNothingAboutIt()
    {
        var id = await CreateRideAsync(Request(NextStart()));
        await ChangeRideAsync(id, setters => setters.SetProperty(ride => ride.FahrzeugId, (int?)null));

        var ride = await ReadRideAsync(await api.ClientAsync(TestAccounts.DisponentA), id);

        Assert.Equal(["Fahrgäste: 2", AsOf(ride)], ride.Description.Split('\n'));
    }

    [MariaDbFact]
    public async Task NobodyGetsARideOfAnotherInitiative()
    {
        foreach (var account in new[] { TestAccounts.DisponentB, TestAccounts.FahrerB })
            Assert.Equal("Fahrt wurde nicht gefunden.", await ReadRefusalAsync(await api.ClientAsync(account), PathOf(api.Data.RideA1), HttpStatusCode.NotFound));
        // Admins plan for every initiative.
        Assert.Equal(api.Data.RideB1, IdOf(await ReadRideAsync(await api.ClientAsync(TestAccounts.AdminA), api.Data.RideB1)));

        // Even if a driver is still entered in a ride of another initiative.
        var (driver, driverId) = await NewDriverAsync();
        var own = await CreateRideAsync(Request(NextStart(), driverId));
        var foreign = await CreateRideAsync(Request(NextStart(), vehicleId: api.Data.VehicleB), TestAccounts.DisponentB);
        Assert.Equal(1, await ChangeRideAsync(foreign, setters => setters.SetProperty(ride => ride.FahrerId, driverId)));

        Assert.Equal([own], (await ReadOwnRidesAsync(driver)).Select(IdOf));
        Assert.Equal("Fahrt wurde nicht gefunden.", await ReadRefusalAsync(driver, PathOf(foreign), HttpStatusCode.NotFound));
    }

    [MariaDbFact]
    public async Task TheOwnRidesAreThoseFromTodayOnInTheirOrder()
    {
        var (driver, driverId) = await NewDriverAsync();
        var today = RideTimes.LocalNow().Date;
        Task<int> PlanAsync(DateTime start) => CreateRideAsync(Request(start, driverId), confirmOverlaps: true);
        var later = await PlanAsync(today.AddYears(2).AddHours(18));
        var ofToday = await PlanAsync(today.AddHours(9));
        var completed = await PlanAsync(today.AddHours(6));
        var yesterday = await PlanAsync(today.AddDays(-1).AddHours(9));
        await ChangeRideAsync(completed, setters => setters.SetProperty(ride => ride.Status, "Abgeschlossen"));

        Assert.Equal([completed, ofToday, later], (await ReadOwnRidesAsync(driver)).Select(IdOf));
        // On its own a ride that is over can still be saved.
        Assert.Equal(yesterday, IdOf(await ReadRideAsync(driver, yesterday)));

        // A ride of several days counts until its last day.
        await ChangeRideAsync(yesterday, setters => setters.SetProperty(ride => ride.DatumBis, today));
        Assert.Equal([yesterday, completed, ofToday, later], (await ReadOwnRidesAsync(driver)).Select(IdOf));
    }

    [MariaDbFact]
    public async Task WhoPlansAndDrivesGetsOnlyTheOwnRidesAsOwnRides()
    {
        var (planner, driverId) = await NewDriverAsync(AuthUtils.DisponentRole, AuthUtils.FahrerRole);
        var own = await CreateRideAsync(Request(NextStart(), driverId));
        var other = await CreateRideAsync(Request(NextStart(), api.Data.DriverIds[TestAccounts.FahrerA.Key]));
        // Whoever plans sees drafts, also the own ones.
        var draft = await CreateRideAsync(Request(NextStart(), driverId));
        await ChangeRideAsync(draft, setters => setters.SetProperty(ride => ride.Status, "Gespeichert"));

        Assert.Equal([own], (await ReadOwnRidesAsync(planner)).Select(IdOf));
        Assert.Equal(other, IdOf(await ReadRideAsync(planner, other)));
    }

    // Without an end the ride lasts the usual 60 minutes, or until the last passenger is out.
    [MariaDbTheory]
    [InlineData(20, 60)]
    [InlineData(95, 95)]
    public async Task WithoutAnEndTheAppointmentLastsAsLongAsPlannedAndSaysSo(int dropOffAfter, int expectedMinutes)
    {
        var planner = await api.ClientAsync(TestAccounts.DisponentA);
        var start = NextStart();
        var request = Request(start);
        var id = await CreateRideAsync(request with
        {
            Fahrt = request.Fahrt with { Endzeit = null },
            Teilnehmer = [request.Teilnehmer[0] with { Endzeit = start.AddMinutes(dropOffAfter) }]
        });

        var ride = await ReadRideAsync(planner, id);

        Assert.Equal((start, start.AddMinutes(expectedMinutes)), (ride.Start, ride.End));
        Assert.Contains("\nDas Ende ist geschätzt.\n", ride.Description, StringComparison.Ordinal);
    }

    // Older data: saving a ride rejects such times today.
    [MariaDbTheory]
    // An end before the departure counts as missing. A rental then lasts until the end of its last day.
    [InlineData("Standardfahrt", "2027-02-03 22:00", "2027-02-03 00:30", null, "2027-02-03 22:00", "2027-02-03 23:00", true)]
    [InlineData("Vermietung", "2027-02-06 10:00", "2027-02-06 08:00", "2027-02-08", "2027-02-06 10:00", "2027-02-09 00:00", true)]
    // 02:30 does not exist on 28 March 2027 and becomes 03:30. An end that is not later than that is missing too.
    [InlineData("Standardfahrt", "2027-03-28 02:30", "2027-03-28 05:00", null, "2027-03-28 03:30", "2027-03-28 05:00", false)]
    [InlineData("Standardfahrt", "2027-03-28 02:30", "2027-03-28 03:15", null, "2027-03-28 03:30", "2027-03-28 04:30", true)]
    public async Task TimesOfOlderRidesBecomeAnAppointmentThatCalendarsAccept(
        string type, string start, string end, string? lastDay, string expectedStart, string expectedEnd, bool isEstimated)
    {
        var (from, until) = (Parse(start), Parse(end));
        var id = await CreateRideAsync(Request(NextStart(), type: type));
        await ChangeRideAsync(id, setters => setters
            .SetProperty(ride => ride.Datum, from.Date)
            .SetProperty(ride => ride.DatumBis, lastDay == null ? null : Parse($"{lastDay} 00:00"))
            .SetProperty(ride => ride.Startzeit, from)
            .SetProperty(ride => ride.Endzeit, until));
        await api.WithDbAsync(db => db.Teilstrecken.Where(leg => leg.FahrtId == id).ExecuteDeleteAsync());

        var ride = await ReadRideAsync(await api.ClientAsync(TestAccounts.DisponentA), id);

        Assert.Equal((Parse(expectedStart), Parse(expectedEnd)), (ride.Start, ride.End));
        Assert.Equal(isEstimated, ride.Description.Contains("Das Ende ist geschätzt.", StringComparison.Ordinal));
        // Reading a file changes nothing.
        Assert.Equal(until, await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == id).Select(item => item.Endzeit).SingleAsync()));
    }

    [MariaDbTheory]
    [InlineData("2027-01-15 23:30", "2027-01-16 00:45")]
    [InlineData("2027-03-27 23:30", "2027-03-28 03:30")]
    [InlineData("2027-10-30 23:30", "2027-10-31 03:30")]
    public async Task ARidePastMidnightEndsOnTheNextDay(string start, string end)
    {
        var id = await CreateRideAsync(Request(Parse(start), end: Parse(end)), confirmOverlaps: true);

        var ride = await ReadRideAsync(await api.ClientAsync(TestAccounts.DisponentA), id);

        Assert.Equal((Parse(start), Parse(end)), (ride.Start, ride.End));
    }

    // So that a calendar can recognise the ride when the file is imported again.
    [MariaDbFact]
    public async Task AChangedRideKeepsItsUidAndRaisesTheSequence()
    {
        var (_, driverId) = await NewDriverAsync();
        var planner = await api.ClientAsync(TestAccounts.DisponentA);
        var id = await CreateRideAsync(Request(NextStart()));
        var before = await ReadRideAsync(planner, id);
        Assert.Equal(before.Sequence, (await ReadRideAsync(planner, id)).Sequence);

        using (var change = await planner.PatchAsync($"/api/v1/rides/{id}/driver/{driverId}", null))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, change);

        var after = await ReadRideAsync(planner, id);
        Assert.Equal(before.Uid, after.Uid);
        Assert.True(after.Sequence > before.Sequence, $"{after.Sequence} statt mehr als {before.Sequence}");
    }

    private static string PathOf(int rideId) => $"/api/v1/rides/{rideId}/calendar";

    private static int IdOf(Appointment ride)
        => int.Parse(ride.Uid["fahrt-".Length..ride.Uid.IndexOf('@')], CultureInfo.InvariantCulture);

    private static string AsOf(Appointment ride)
        => $"Stand {RideTimes.ToLocal(ride.StampUtc):dd.MM.yyyy, HH:mm} Uhr. Spätere Änderungen stehen nur in Bürgerbus Digital.";

    // Every file that a test reads, whatever it is about, is searched for personal data.
    private static IReadOnlyList<Appointment> Read(byte[] file)
    {
        // Unfolded, otherwise a name could hide behind the end of a line.
        var text = string.Join("\n", CalendarReader.Unfold(file));
        Assert.All(Personal, value => Assert.DoesNotContain(value, text, StringComparison.OrdinalIgnoreCase));
        return CalendarReader.Read(file);
    }

    private static async Task<IReadOnlyList<Appointment>> ReadAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return Read(await response.Content.ReadAsByteArrayAsync());
    }

    private static async Task<Appointment> ReadRideAsync(HttpClient client, int rideId) => Assert.Single(await ReadAsync(client, PathOf(rideId)));

    private static Task<IReadOnlyList<Appointment>> ReadOwnRidesAsync(HttpClient client) => ReadAsync(client, OwnRides);

    private static async Task AssertNoOwnRidesAsync(HttpClient client)
    {
        using var response = await client.GetAsync(OwnRides);
        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, response);
    }

    private static async Task<string?> ReadRefusalAsync(HttpClient client, string path, HttpStatusCode expected)
    {
        using var response = await client.GetAsync(path);
        await ApiAssert.StatusAsync(expected, response);
        return await response.Content.ReadFromJsonAsync<string>();
    }

    private Task<int> ChangeRideAsync(int rideId, Action<UpdateSettersBuilder<Fahrten>> change)
        => api.WithDbAsync(db => db.Fahrten.Where(ride => ride.Id == rideId).ExecuteUpdateAsync(change));

    // Every ride gets its own day, so drivers and vehicles never overlap.
    private static DateTime NextStart() => new DateTime(2033, 1, 1, 9, 0, 0).AddDays(Interlocked.Increment(ref lastDay));

    private static DateTime Parse(string time) => DateTime.ParseExact(time, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private CreateFahrtRequest Request(
        DateTime start, int? driverId = null, string type = "Standardfahrt", string title = "Titel mit Namen", string? tour = null, DateTime? end = null, int? vehicleId = null)
    {
        var until = end ?? start.AddMinutes(30);
        return new CreateFahrtRequest(
            new FahrtMetaDto(title, start.Date, type == "Vermietung" ? until.Date : null, "Zielstelle 2", type,
                start, until, "Fahrtbemerkung", "Offen", driverId, vehicleId ?? api.Data.VehicleA, null, tour),
            type == "Vermietung"
                ? []
                : [new CreateFahrtTeilnehmerDto(null, "Gastvorname", "Gastnachname", null, "+49 000 111", false, "Abholstelle 1", "Zielstelle 2",
                    start, start.AddMinutes(20), 1, null, Hilfsmittel: "Rollator", Festnetznummer: "+49 000 222", Handynummer: "+49 000 333", Hinweise: "Klingel defekt")]);
    }

    // Enters the passenger twice: once linked with master data, which has more than the ride itself, and once without.
    private async Task<int> CreateRideAsync(CreateFahrtRequest request, TestAccount? planner = null, bool confirmOverlaps = false)
    {
        planner ??= TestAccounts.DisponentA;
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
                InitiativeId = api.Data.InitiativeId(planner.InitiativeKey)
            };
            db.Fahrgaeste.Add(guest);
            await db.SaveChangesAsync();
            return guest.Id;
        });
        var client = await api.ClientAsync(planner);
        using var response = await client.PostAsJsonAsync($"/api/v1/rides{(confirmOverlaps ? "?confirmOverlaps=true" : "")}",
            request with { Teilnehmer = [.. request.Teilnehmer.Select(item => item with { FahrgastId = guestId }), .. request.Teilnehmer] });
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private async Task<(HttpClient Client, int DriverId)> NewDriverAsync(params string[] roles)
    {
        var (id, email) = await api.CreateExtraAccountAsync(roles is [] ? [AuthUtils.FahrerRole] : roles);
        return (await api.LoginAsync(email, SeededApiFixture.Password),
            await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == id).Select(item => item.Id).SingleAsync()));
    }
}
