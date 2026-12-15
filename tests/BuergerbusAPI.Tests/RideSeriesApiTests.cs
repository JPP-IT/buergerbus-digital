using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// Series of recurring rides: create them, change one date or the series from one date on, and delete them.
[Trait("Anforderung", "F09")]
public sealed class RideSeriesApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    private static int lastWeek;

    // The Monday of a week nobody else in this class plans in, with room for a few weeks of rides.
    private static DateTime NextMonday() => new DateTime(2035, 1, 1).AddDays(70 * Interlocked.Increment(ref lastWeek));

    private int DriverA => api.Data.DriverIds[TestAccounts.FahrerA.Key];
    private int DriverB => api.Data.DriverIds[TestAccounts.DisponentFahrerA.Key];

    private static FahrtMetaDto Ride(DateTime departure, int vehicleId, int? driverId = null) => new(
        "Standardfahrt", departure.Date, null, "Testziel", "standard", departure, null, null, driverId.HasValue ? "Zugewiesen" : "Offen",
        driverId, vehicleId, null);

    private static CreateFahrtTeilnehmerDto Guest(string firstName, DateTime pickup) => new(
        null, firstName, "Testgast", null, "+49 000 100", false, $"Abholstelle {firstName}", "Praxis Test", pickup, null, null, null,
        Terminzeit: pickup.AddMinutes(30));

    private async Task<HttpResponseMessage> CreateSeriesAsync(CreateFahrtSerieRequest request, bool confirm = false)
        => await (await DispatcherAsync()).PostAsJsonAsync($"/api/v1/ride-series{(confirm ? "?confirmOverlaps=true" : "")}", request);

    private async Task<FahrtSerieDto> SeriesAsync(CreateFahrtSerieRequest request)
    {
        using var response = await CreateSeriesAsync(request);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<FahrtSerieDto>())!;
    }

    private async Task<HttpResponseMessage> ChangeSeriesAsync(int rideId, UpdateFahrtSerieRequest request, bool confirm = false)
        => await (await DispatcherAsync()).PutAsJsonAsync($"/api/v1/rides/{rideId}/series{(confirm ? "?confirmOverlaps=true" : "")}", request);

    private async Task<FahrtSerieDto> ChangedSeriesAsync(int rideId, UpdateFahrtSerieRequest request)
    {
        using var response = await ChangeSeriesAsync(rideId, request);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<FahrtSerieDto>())!;
    }

    private static UpdateFahrtSerieRequest SeriesEdit(FahrtenDto ride, bool includeChanged = false)
    {
        var form = Edit(ride);
        return new UpdateFahrtSerieRequest(form.Fahrt, form.Teilnehmer, includeChanged);
    }

    private async Task<List<FahrtenDto>> RidesOfSeriesAsync(int seriesId)
        => [.. (await (await DispatcherAsync()).GetFromJsonAsync<List<FahrtenDto>>("/api/v1/rides"))!
            .Where(ride => ride.SerieId == seriesId).OrderBy(ride => ride.Datum)];

    [MariaDbFact]
    public async Task AWeeklySeriesCreatesTheExpectedRides()
    {
        var vehicle = await AddVehicleAsync(8);
        var monday = NextMonday();
        var departure = monday.AddHours(8);
        var request = new CreateFahrtSerieRequest(Ride(departure, vehicle, DriverA) with { Tour = " Vormittag " },
            [Guest("Ada", departure.AddMinutes(10))],
            new SerienRegelDto(SerienRegel.Woechentlich, Wochentage: [1, 4], Anzahl: 5));

        var series = await SeriesAsync(request);

        // Monday and Thursday, five times.
        DateTime[] dates = [monday, monday.AddDays(3), monday.AddDays(7), monday.AddDays(10), monday.AddDays(14)];
        Assert.Equal((SerienRegel.Woechentlich, 1, (DateTime?)null, (int?)5), (series.Regel.Regel, series.Regel.Intervall, series.Regel.Ende, series.Regel.Anzahl));
        Assert.Equal([1, 4], series.Regel.Wochentage);
        var rides = await RidesOfSeriesAsync(series.Id);
        Assert.Equal(dates, rides.Select(ride => ride.Datum));
        Assert.All(rides, ride =>
        {
            Assert.Equal((ride.Datum.AddHours(8), DriverA, vehicle, "Zugewiesen", "Vormittag", false),
                (ride.Startzeit, ride.FahrerId, ride.FahrzeugId, ride.Status, ride.Tour, ride.SerieEinzelnGeaendert));
            Assert.Equal(series.Regel.Regel, ride.Serie!.Regel);
            var leg = Assert.Single(Assert.Single(ride.Teilnehmer).Teilstrecken);
            Assert.Equal((ride.Datum.AddHours(8).AddMinutes(10), ride.Datum.AddHours(8).AddMinutes(40)), (leg.Startzeit!.Value, leg.Terminzeit!.Value));
        });

        // The driver sees the series and the tour of the own rides too.
        var own = await (await api.ClientAsync(TestAccounts.FahrerA)).GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{rides[2].Id}");
        Assert.Equal((series.Id, "Vormittag"), (own!.SerieId, own.Tour));
    }

    [MariaDbFact]
    public async Task ARegularPassengerIsCreatedOnceForTheWholeSeries()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var name = $"Serie {Guid.NewGuid():N}";
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle),
            [Guest("Ada", departure) with { Nachname = name, AlsStammgastSpeichern = true }],
            new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 3)));

        var regulars = await api.WithDbAsync(db => db.Fahrgaeste.Where(passenger => passenger.Nachname == name).Select(passenger => passenger.Id).ToListAsync());
        var regular = Assert.Single(regulars);
        Assert.All(series.Fahrten, ride => Assert.Equal(regular, Assert.Single(ride.Teilnehmer).FahrgastId));
    }

    [MariaDbFact]
    public async Task ChangingOneDateLeavesTheOthersAsTheyAre()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle), [Guest("Ada", departure)],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 3)));
        var second = series.Fahrten[1];

        // Saving a date unchanged keeps it in line with the series, changing it does not.
        Assert.False((await SaveAsync(Edit(second), second.Id)).SerieEinzelnGeaendert);
        var form = Edit(second);
        var changed = await SaveAsync(form with { Fahrt = form.Fahrt with { Bemerkung = "Nur diesmal" } }, second.Id);

        Assert.True(changed.SerieEinzelnGeaendert);
        Assert.Equal([null, "Nur diesmal", null], (await RidesOfSeriesAsync(series.Id)).Select(ride => ride.Bemerkung));
    }

    [MariaDbFact]
    public async Task ChangingTheSeriesChangesOnlyWhatTheFormChangesFromThatDateOn()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle), [Guest("Ada", departure), Guest("Bert", departure.AddMinutes(5))],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 4)));
        var rides = series.Fahrten;
        // The third date gets its own driver.
        var third = Edit(rides[2]);
        Assert.True((await SaveAsync(third with { Fahrt = third.Fahrt with { FahrerId = DriverB } }, rides[2].Id)).SerieEinzelnGeaendert);

        // From the second date on: half an hour later, Bert stays at home, Cora comes along.
        var form = SeriesEdit(rides[1]);
        var ada = form.Teilnehmer.Single(passenger => passenger.Vorname == "Ada");
        var later = form with
        {
            Fahrt = form.Fahrt with { Startzeit = form.Fahrt.Startzeit.AddMinutes(30), Bemerkung = "Neue Zeit" },
            Teilnehmer = [ada with { Startzeit = ada.Startzeit!.Value.AddMinutes(30), Terminzeit = ada.Terminzeit!.Value.AddMinutes(30) },
                Guest("Cora", form.Fahrt.Startzeit.AddMinutes(40))]
        };
        var changed = await ChangedSeriesAsync(rides[1].Id, later);

        // The date that was changed on its own stays as it is.
        Assert.Equal([rides[1].Id, rides[3].Id], changed.Fahrten.Select(ride => ride.Id));
        Assert.Equal(1, changed.Unveraendert);
        var now = await RidesOfSeriesAsync(series.Id);
        Assert.Equal([departure.TimeOfDay, departure.TimeOfDay.Add(TimeSpan.FromMinutes(30)), departure.TimeOfDay, departure.TimeOfDay.Add(TimeSpan.FromMinutes(30))],
            now.Select(ride => ride.Startzeit.TimeOfDay));
        Assert.Equal(["Ada Bert", "Ada Cora", "Ada Bert", "Ada Cora"],
            now.Select(ride => string.Join(' ', ride.Teilnehmer.Select(passenger => passenger.Vorname).Order())));
        // Ada keeps her place in the ride, so the check mark and the rest of her stay with her.
        Assert.Equal(rides[3].Teilnehmer.Single(passenger => passenger.Vorname == "Ada").Id, now[3].Teilnehmer.Single(passenger => passenger.Vorname == "Ada").Id);
        Assert.Equal(now[3].Datum.AddHours(9).AddMinutes(30), now[3].Teilnehmer.Single(passenger => passenger.Vorname == "Ada").Teilstrecken[0].Startzeit);

        // Asked to, the series includes it, and it keeps its own driver because the form did not change the driver.
        var again = SeriesEdit(now[1], includeChanged: true);
        changed = await ChangedSeriesAsync(now[1].Id, again with { Fahrt = again.Fahrt with { Bemerkung = "Für alle" } });
        Assert.Equal(0, changed.Unveraendert);
        now = await RidesOfSeriesAsync(series.Id);
        Assert.Equal([null, "Für alle", "Für alle", "Für alle"], now.Select(ride => ride.Bemerkung));
        Assert.Equal([null, null, DriverB, null], now.Select(ride => ride.FahrerId));
        Assert.Equal(departure.TimeOfDay, now[2].Startzeit.TimeOfDay);
    }

    [MariaDbFact]
    public async Task TheDateOfASeriesIsChangedOnlyForOneDate()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle), [Guest("Ada", departure)],
            new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 2)));
        var (meta, passengers) = Services.RideSeries.Shift(SeriesEdit(series.Fahrten[0]).Fahrt, SeriesEdit(series.Fahrten[0]).Teilnehmer, 1);

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "nur für einen einzelnen Termin",
            await ChangeSeriesAsync(series.Fahrten[0].Id, new UpdateFahrtSerieRequest(meta, passengers)));
        // A ride that is not part of a series has no series to change.
        var single = await CreateRideAsync(Passenger("Ada"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "nicht gefunden",
            await ChangeSeriesAsync(single.Id, SeriesEdit(single)));
    }

    [MariaDbFact]
    public async Task DeletingASeriesKeepsWhatHasHappened()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle), [Guest("Ada", departure)],
            new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 5)));
        var rides = series.Fahrten;
        await CheckOffAsync(rides[3].Teilnehmer[0].Id);

        using (var fromThird = await (await DispatcherAsync()).DeleteAsync($"/api/v1/rides/{rides[2].Id}/series"))
        {
            await ApiAssert.StatusAsync(HttpStatusCode.OK, fromThird);
            Assert.Equal(new FahrtSerieGeloeschtDto(2, 1), await fromThird.Content.ReadFromJsonAsync<FahrtSerieGeloeschtDto>());
        }
        Assert.Equal([rides[0].Id, rides[1].Id, rides[3].Id], (await RidesOfSeriesAsync(series.Id)).Select(ride => ride.Id));

        // One date alone, then the rest of the series. The ride with the check mark stays and keeps its series.
        using (var one = await DeleteAsync(rides[1].Id))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, one);
        using (var everything = await (await DispatcherAsync()).DeleteAsync($"/api/v1/rides/{rides[3].Id}/series?all=true"))
        {
            await ApiAssert.StatusAsync(HttpStatusCode.OK, everything);
            Assert.Equal(new FahrtSerieGeloeschtDto(1, 1), await everything.Content.ReadFromJsonAsync<FahrtSerieGeloeschtDto>());
        }
        Assert.Equal([rides[3].Id], (await RidesOfSeriesAsync(series.Id)).Select(ride => ride.Id));
        Assert.True(await api.WithDbAsync(db => db.FahrtSerien.AnyAsync(item => item.Id == series.Id)));

        // Without rides the series itself goes as well.
        await api.WithDbAsync(db => db.FahrtTeilnehmer.Where(passenger => passenger.FahrtId == rides[3].Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(passenger => passenger.IstAbgehakt, false)));
        using (var last = await DeleteAsync(rides[3].Id))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, last);
        Assert.False(await api.WithDbAsync(db => db.FahrtSerien.AnyAsync(item => item.Id == series.Id)));
    }

    [MariaDbFact]
    public async Task AnImpossibleDateNamesTheDate()
    {
        var vehicle = await AddVehicleAsync(8);
        // 02:30 does not exist on Sunday 28 March 2027, the second date of this series.
        var departure = new DateTime(2027, 3, 21, 2, 30, 0);
        var request = new CreateFahrtSerieRequest(Ride(departure, vehicle), [Guest("Ada", departure)],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 3));

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Termin am 28.03.2027: Die Uhrzeit 02:30", await CreateSeriesAsync(request));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "mindestens zwei Termine",
            await CreateSeriesAsync(request with { Regel = request.Regel with { Anzahl = 1 } }));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Vermietung",
            await CreateSeriesAsync(request with { Fahrt = request.Fahrt with { Fahrttyp = "rental" }, Teilnehmer = [] }));
        Assert.False(await api.WithDbAsync(db => db.Fahrten.AnyAsync(ride => ride.FahrzeugId == vehicle)));
    }

    [MariaDbFact]
    public async Task OverlapsOfASeriesAreReportedPerDateAndCanBeConfirmed()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var existing = await CreateRideAsync(vehicle, departure.AddDays(7).AddMinutes(30), DriverB);
        var request = new CreateFahrtSerieRequest(Ride(departure, vehicle), [Guest("Ada", departure)],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 3));

        var overlaps = await ReadOverlapsAsync(await CreateSeriesAsync(request));
        var overlap = Assert.Single(overlaps);
        Assert.Equal(("Fahrzeug", existing, departure.Date.AddDays(7)), (overlap.Art, overlap.FahrtId, overlap.Termin));
        Assert.Contains("schon für eine andere Fahrt eingeplant", overlap.Hinweis);
        Assert.False(await api.WithDbAsync(db => db.Fahrten.AnyAsync(ride => ride.FahrzeugId == vehicle && ride.SerieId != null)));

        using var confirmed = await CreateSeriesAsync(request, confirm: true);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, confirmed);
        Assert.Equal(3, (await confirmed.Content.ReadFromJsonAsync<FahrtSerieDto>())!.Fahrten.Count);
    }

    private async Task<int> CreateRideAsync(int vehicleId, DateTime departure, int? driverId = null, string? tour = null, string query = "")
    {
        using var response = await (await DispatcherAsync()).PostAsJsonAsync($"/api/v1/rides{query}",
            new CreateFahrtRequest(Ride(departure, vehicleId, driverId) with { Tour = tour }, [Guest("Emil", departure)]));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<FahrtenDto>())!.Id;
    }
}
