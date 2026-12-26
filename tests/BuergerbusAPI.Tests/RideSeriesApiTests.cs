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

    // As the calendar shows them. No series here is longer than a year.
    private async Task<List<FahrtenDto>> RidesOfSeriesAsync(int seriesId)
    {
        var first = await api.WithDbAsync(db => db.Fahrten.Where(ride => ride.SerieId == seriesId).MinAsync(ride => (DateTime?)ride.Datum));
        if (first is not { } day)
            return [];

        var rides = await (await DispatcherAsync()).GetFromJsonAsync<List<FahrtenDto>>(CalendarPaths.Rides(day, day.AddDays(365)));
        return [.. rides!.Where(ride => ride.SerieId == seriesId).OrderBy(ride => ride.Datum)];
    }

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
        await AssertAddedInTheLogAsync([regular]);

        // The same with somebody who comes along from the second date on.
        var form = SeriesEdit(series.Fahrten[1]);
        var changed = await ChangedSeriesAsync(series.Fahrten[1].Id, form with { Teilnehmer = [.. form.Teilnehmer, Guest("Bert", departure.AddDays(1).AddMinutes(5)) with { AlsStammgastSpeichern = true }] });
        var added = Assert.Single(changed.Fahrten.Select(ride => ride.Teilnehmer.Single(passenger => passenger.Vorname == "Bert").FahrgastId).Distinct());
        await AssertAddedInTheLogAsync([regular, added]);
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
        // The third date gets its own driver and its own remark. The driver alone would keep it in line with the series.
        var third = Edit(rides[2]);
        Assert.False((await SaveAsync(third with { Fahrt = third.Fahrt with { FahrerId = DriverB } }, rides[2].Id)).SerieEinzelnGeaendert);
        third = Edit(await ReadRideAsync(rides[2].Id));
        Assert.True((await SaveAsync(third with { Fahrt = third.Fahrt with { Bemerkung = "Nur am dritten Termin" } }, rides[2].Id)).SerieEinzelnGeaendert);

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

    [MariaDbFact]
    public async Task AChangeOfTheSeriesKeepsWhatAnEarlierChangeGaveTheLaterDates()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle), [Guest("Ada", departure)],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 4)));
        var rides = series.Fahrten;

        // From the third date on an hour earlier, from another place; from the fourth on an hour later instead.
        var form = SeriesEdit(rides[2]);
        var ada = form.Teilnehmer[0];
        await ChangedSeriesAsync(rides[2].Id, form with
        {
            Fahrt = form.Fahrt with { Startzeit = form.Fahrt.Startzeit.AddHours(-1) },
            Teilnehmer = [ada with { Startzeit = ada.Startzeit!.Value.AddHours(-1), Abholadresse = "Neue Abholstelle" }]
        });
        form = SeriesEdit(await ReadRideAsync(rides[3].Id));
        ada = form.Teilnehmer[0];
        await ChangedSeriesAsync(rides[3].Id, form with
        {
            Fahrt = form.Fahrt with { Startzeit = form.Fahrt.Startzeit.AddHours(2) },
            Teilnehmer = [ada with { Startzeit = ada.Startzeit!.Value.AddHours(2), Terminzeit = ada.Terminzeit!.Value.AddHours(1) }]
        });

        // Then from the first date on only a new phone number.
        form = SeriesEdit(rides[0]);
        await ChangedSeriesAsync(rides[0].Id, form with { Teilnehmer = [form.Teilnehmer[0] with { Telefonnummer = "+49 000 999" }] });

        var now = await RidesOfSeriesAsync(series.Id);
        var legs = now.Select(ride => Assert.Single(ride.Teilnehmer).Teilstrecken[0]).ToList();
        Assert.Equal([9, 9, 8, 10], now.Select(ride => ride.Startzeit.Hour));
        Assert.Equal(["09:00", "09:00", "08:00", "10:00"], legs.Select(leg => $"{leg.Startzeit:HH:mm}"));
        Assert.Equal(["09:30", "09:30", "09:30", "10:30"], legs.Select(leg => $"{leg.Terminzeit:HH:mm}"));
        Assert.Equal(["Abholstelle Ada", "Abholstelle Ada", "Neue Abholstelle", "Neue Abholstelle"], legs.Select(leg => leg.Abholadresse));
        Assert.All(now, ride => Assert.Equal("+49 000 999", ride.Teilnehmer[0].Telefonnummer));
        Assert.All(now, (ride, index) => Assert.Equal(ride.Datum, legs[index].Startzeit!.Value.Date));
    }

    [MariaDbFact]
    public async Task APassengerRemovedFromLaterDatesDoesNotComeBack()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle), [Guest("Ada", departure), Guest("Bert", departure.AddMinutes(5))],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 4)));
        var rides = series.Fahrten;

        var form = SeriesEdit(rides[2]);
        await ChangedSeriesAsync(rides[2].Id, form with { Teilnehmer = [.. form.Teilnehmer.Where(passenger => passenger.Vorname == "Ada")] });
        form = SeriesEdit(rides[0]);
        await ChangedSeriesAsync(rides[0].Id, form with
        {
            Teilnehmer = [.. form.Teilnehmer.Select(passenger => passenger.Vorname == "Bert" ? passenger with { Telefonnummer = "+49 000 999" } : passenger)]
        });

        var now = await RidesOfSeriesAsync(series.Id);
        Assert.Equal(["Ada Bert", "Ada Bert", "Ada", "Ada"], now.Select(Names));
        Assert.All(now.Take(2), ride => Assert.Equal("+49 000 999", ride.Teilnehmer.Single(passenger => passenger.Vorname == "Bert").Telefonnummer));
    }

    [MariaDbFact]
    public async Task ANewDestinationOfAThemeRideReachesEveryPassengerOnce()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        CreateFahrtTeilnehmerDto ToMuseum(string firstName, DateTime pickup) => Guest(firstName, pickup) with { Zieladresse = "Museum", Terminzeit = null };
        var series = await SeriesAsync(new CreateFahrtSerieRequest(
            Ride(departure, vehicle) with { Fahrttyp = "theme", Titel = "Ausflug", Zielort = "Museum" },
            [ToMuseum("Ada", departure), ToMuseum("Bert", departure.AddMinutes(5))],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 4)));
        var rides = series.Fahrten;

        // Cora joins from the third date on.
        var form = SeriesEdit(rides[2]);
        await ChangedSeriesAsync(rides[2].Id, form with { Teilnehmer = [.. form.Teilnehmer, ToMuseum("Cora", rides[2].Startzeit.AddMinutes(10))] });
        // Then the whole series goes to the zoo.
        form = SeriesEdit(rides[0]);
        await ChangedSeriesAsync(rides[0].Id, form with
        {
            Fahrt = form.Fahrt with { Zielort = "Zoo" },
            Teilnehmer = [.. form.Teilnehmer.Select(passenger => passenger with { Zieladresse = "Zoo" })]
        });

        var now = await RidesOfSeriesAsync(series.Id);
        Assert.Equal(["Ada Bert", "Ada Bert", "Ada Bert Cora", "Ada Bert Cora"], now.Select(Names));
        Assert.All(now, ride => Assert.Equal("Zoo", ride.Zielort));
        Assert.All(now.SelectMany(ride => ride.Teilnehmer), passenger => Assert.Equal("Zoo", passenger.Teilstrecken[0].Zieladresse));
    }

    // A date with a destination of its own sends somebody new there too, not where the ride of the form goes.
    [MariaDbFact]
    public async Task ANewPassengerOfAThemeRideGoesWhereTheirDateGoes()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        CreateFahrtTeilnehmerDto ToMuseum(string firstName, DateTime pickup) => Guest(firstName, pickup) with { Zieladresse = "Museum", Terminzeit = null };
        var series = await SeriesAsync(new CreateFahrtSerieRequest(
            Ride(departure, vehicle) with { Fahrttyp = "theme", Titel = "Ausflug", Zielort = "Museum" },
            [ToMuseum("Ada", departure)],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 4)));
        var rides = series.Fahrten;

        // Only the third date goes to the zoo.
        var third = Edit(rides[2]);
        await SaveAsync(third with
        {
            Fahrt = third.Fahrt with { Zielort = "Zoo" },
            Teilnehmer = [.. third.Teilnehmer.Select(passenger => passenger with { Zieladresse = "Zoo" })]
        }, rides[2].Id);

        // Then Cora joins from the first date on, including the date changed on its own.
        var form = SeriesEdit(await ReadRideAsync(rides[0].Id), includeChanged: true);
        await ChangedSeriesAsync(rides[0].Id, form with { Teilnehmer = [.. form.Teilnehmer, ToMuseum("Cora", rides[0].Startzeit.AddMinutes(10))] });

        var now = await RidesOfSeriesAsync(series.Id);
        Assert.Equal(["Museum", "Museum", "Zoo", "Museum"], now.Select(ride => ride.Zielort));
        Assert.Equal(["Museum", "Museum", "Zoo", "Museum"],
            now.Select(ride => ride.Teilnehmer.Single(passenger => passenger.Vorname == "Cora").Teilstrecken[0].Zieladresse));
    }

    // Somebody else in the same row of the form does not take over what the earlier person had of their own in a
    // later date. A corrected name is still the same person and keeps it.
    [MariaDbFact]
    public async Task SomebodyElseInTheSameRowDoesNotTakeOverWhatTheEarlierPersonHad()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle), [Guest("Ada", departure)],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 4)));
        var rides = series.Fahrten;

        // On the third and the fourth date alone Ada has her own phone, a walker and a way back.
        foreach (var ride in rides.Skip(2))
        {
            var single = Edit(ride);
            await SaveAsync(single with
            {
                Teilnehmer = [single.Teilnehmer[0] with
                {
                    Telefonnummer = "+49 000 333", Hilfsmittel = "Rollator",
                    Rueckfahrt = new CreateRueckfahrtDto("Praxis Test", "Abholstelle Ada", ride.Startzeit.AddHours(2), null)
                }]
            }, ride.Id);
        }

        // From the first date on, Bea Beispiel takes the place of Ada.
        var form = SeriesEdit(await ReadRideAsync(rides[0].Id), includeChanged: true);
        await ChangedSeriesAsync(rides[0].Id, form with
        {
            Teilnehmer = [form.Teilnehmer[0] with { Vorname = "Bea", Nachname = "Beispiel", Telefonnummer = "+49 000 444" }]
        });

        var now = await RidesOfSeriesAsync(series.Id);
        var bea = now.Select(ride => Assert.Single(ride.Teilnehmer)).ToList();
        Assert.All(bea, passenger => Assert.Equal("Bea Beispiel", $"{passenger.Vorname} {passenger.Nachname}"));
        Assert.All(bea, passenger => Assert.Equal("+49 000 444", passenger.Telefonnummer));
        Assert.All(bea, passenger => Assert.Null(passenger.Hilfsmittel));
        Assert.All(bea, passenger => Assert.Single(passenger.Teilstrecken));

        // On the fourth date alone Bea has a walker. A correction of her first name keeps it there.
        var fourth = Edit(await ReadRideAsync(rides[3].Id));
        await SaveAsync(fourth with { Teilnehmer = [fourth.Teilnehmer[0] with { Hilfsmittel = "Rollator" }] }, rides[3].Id);
        form = SeriesEdit(await ReadRideAsync(rides[0].Id), includeChanged: true);
        await ChangedSeriesAsync(rides[0].Id, form with { Teilnehmer = [form.Teilnehmer[0] with { Vorname = "Beate" }] });

        now = await RidesOfSeriesAsync(series.Id);
        Assert.All(now, ride => Assert.Equal("Beate", ride.Teilnehmer[0].Vorname));
        Assert.Equal([null, null, null, "Rollator"], now.Select(ride => ride.Teilnehmer[0].Hilfsmittel));
    }

    // The way back of somebody else keeps the times of each date, as the way there does: the form changed none. What
    // the form changes about it reaches every date.
    [MariaDbFact]
    public async Task TheWayBackOfSomebodyElseKeepsTheTimesOfTheDate()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle),
            [Guest("Ada", departure) with { Rueckfahrt = new CreateRueckfahrtDto("Praxis Test", "Abholstelle Ada", departure.AddHours(2), null) }],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 4)));
        var rides = series.Fahrten;

        // From the third date on, everything is four hours later.
        var form = SeriesEdit(await ReadRideAsync(rides[2].Id));
        var ada = form.Teilnehmer[0];
        await ChangedSeriesAsync(rides[2].Id, form with
        {
            Fahrt = form.Fahrt with { Startzeit = form.Fahrt.Startzeit.AddHours(4) },
            Teilnehmer = [ada with
            {
                Startzeit = ada.Startzeit?.AddHours(4), Terminzeit = ada.Terminzeit?.AddHours(4),
                Rueckfahrt = ada.Rueckfahrt! with { Startzeit = ada.Rueckfahrt.Startzeit?.AddHours(4) }
            }]
        });

        // From the first date on, Bea Beispiel takes the place of Ada.
        form = SeriesEdit(await ReadRideAsync(rides[0].Id));
        await ChangedSeriesAsync(rides[0].Id, form with
        {
            Teilnehmer = [form.Teilnehmer[0] with
            {
                Vorname = "Bea", Nachname = "Beispiel", Abholadresse = "Bei Bea",
                Rueckfahrt = form.Teilnehmer[0].Rueckfahrt! with { Abholadresse = "Seiteneingang", Zieladresse = "Bei Bea" }
            }]
        });

        var bea = (await RidesOfSeriesAsync(series.Id)).Select(ride => Assert.Single(ride.Teilnehmer)).ToList();
        Assert.All(bea, passenger => Assert.Equal("Bea", passenger.Vorname));
        Assert.Equal([9, 9, 13, 13], bea.Select(passenger => passenger.Teilstrecken[0].Startzeit!.Value.Hour));
        Assert.Equal([11, 11, 15, 15], bea.Select(passenger => passenger.Teilstrecken[1].Startzeit!.Value.Hour));
        Assert.All(bea, passenger => Assert.Equal("Seiteneingang", passenger.Teilstrecken[1].Abholadresse));
        Assert.All(bea, passenger => Assert.Equal("Bei Bea", passenger.Teilstrecken[1].Zieladresse));
    }

    // Where only the earlier person was picked up for the way back is nothing for somebody else.
    [MariaDbFact]
    public async Task AnOwnStartOfTheWayBackIsNotPassedOnToSomebodyElse()
    {
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, await AddVehicleAsync(8)),
            [Guest("Ada", departure) with { Rueckfahrt = new CreateRueckfahrtDto("Praxis Test", "Abholstelle Ada", departure.AddHours(2), null) }],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 2)));
        var second = Edit(series.Fahrten[1]);
        var ada = second.Teilnehmer[0];
        await SaveAsync(second with { Teilnehmer = [ada with { Rueckfahrt = ada.Rueckfahrt! with { Abholadresse = "Augenarzt" } }] }, series.Fahrten[1].Id);

        var form = SeriesEdit(await ReadRideAsync(series.Fahrten[0].Id), includeChanged: true);
        await ChangedSeriesAsync(series.Fahrten[0].Id, form with
        {
            Teilnehmer = [form.Teilnehmer[0] with { Vorname = "Bea", Nachname = "Beispiel", Abholadresse = "Bei Bea", Rueckfahrt = form.Teilnehmer[0].Rueckfahrt! with { Zieladresse = "Bei Bea" } }]
        });

        Assert.All(await RidesOfSeriesAsync(series.Id), ride => Assert.Equal("Praxis Test", ride.Teilnehmer[0].Teilstrecken[1].Abholadresse));
    }

    // Dates that go elsewhere or have no way back: somebody else goes where the date goes, and home to their own place.
    [MariaDbFact]
    public async Task TheWayBackOfSomebodyElseFitsWhereEachDateGoes()
    {
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, await AddVehicleAsync(8)),
            [Guest("Ada", departure) with { Rueckfahrt = new CreateRueckfahrtDto("Praxis Test", "Abholstelle Ada", departure.AddHours(2), null) }],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 4)));
        var second = Edit(series.Fahrten[1]);
        var ada = second.Teilnehmer[0];
        await SaveAsync(second with
        {
            Teilnehmer = [ada with { Zieladresse = "Augenarzt", Rueckfahrt = ada.Rueckfahrt! with { Abholadresse = "Augenarzt", Zieladresse = "Bei Adas Sohn" } }]
        }, series.Fahrten[1].Id);
        var third = Edit(series.Fahrten[2]);
        await SaveAsync(third with { Teilnehmer = [third.Teilnehmer[0] with { Rueckfahrt = null }] }, series.Fahrten[2].Id);

        var form = SeriesEdit(await ReadRideAsync(series.Fahrten[0].Id), includeChanged: true);
        await ChangedSeriesAsync(series.Fahrten[0].Id, form with
        {
            Teilnehmer = [form.Teilnehmer[0] with { Vorname = "Bea", Nachname = "Beispiel" }]
        });

        Assert.Equal(
            ["Praxis Test > Abholstelle Ada", "Augenarzt > Abholstelle Ada", "Praxis Test > Abholstelle Ada", "Praxis Test > Abholstelle Ada"],
            (await RidesOfSeriesAsync(series.Id)).Select(ride => ride.Teilnehmer[0].Teilstrecken[1]).Select(back => $"{back.Abholadresse} > {back.Zieladresse}"));
    }

    // In a theme ride everybody is picked up for the way back where the date goes: somebody else in the row, somebody
    // new, and somebody who gets a way back now. Only a start of their own stays as it is.
    [MariaDbFact]
    public async Task InAThemeRideTheWayBackStartsWhereTheDateGoes()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        CreateFahrtTeilnehmerDto ToMuseum(string firstName, bool withReturn) => Guest(firstName, departure) with
        {
            Zieladresse = "Museum", Terminzeit = null,
            Rueckfahrt = withReturn ? new CreateRueckfahrtDto("Museum", $"Abholstelle {firstName}", departure.AddHours(2), null) : null
        };
        var series = await SeriesAsync(new CreateFahrtSerieRequest(
            Ride(departure, vehicle) with { Fahrttyp = "theme", Titel = "Ausflug", Zielort = "Museum" },
            [ToMuseum("Ada", true), ToMuseum("Bert", false)],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 4)));
        var rides = series.Fahrten;

        // Only the third date goes to the zoo.
        var third = Edit(rides[2]);
        await SaveAsync(third with
        {
            Fahrt = third.Fahrt with { Zielort = "Zoo" },
            Teilnehmer = [.. third.Teilnehmer.Select(passenger => passenger with
            {
                Zieladresse = "Zoo", Rueckfahrt = passenger.Rueckfahrt is { } back ? back with { Abholadresse = "Zoo" } : null
            })]
        }, rides[2].Id);

        // From the first date on, Bea Beispiel takes the place of Ada, Bert gets a way back and Cora joins.
        var form = SeriesEdit(await ReadRideAsync(rides[0].Id), includeChanged: true);
        var ada = form.Teilnehmer.Single(passenger => passenger.Vorname == "Ada");
        var bert = form.Teilnehmer.Single(passenger => passenger.Vorname == "Bert");
        await ChangedSeriesAsync(rides[0].Id, form with
        {
            Teilnehmer =
            [
                ada with { Vorname = "Bea", Nachname = "Beispiel" },
                bert with { Rueckfahrt = ToMuseum("Bert", true).Rueckfahrt },
                ToMuseum("Cora", true),
                ToMuseum("Dora", true) with { Rueckfahrt = ToMuseum("Dora", true).Rueckfahrt! with { Abholadresse = "Bahnhof" } }
            ]
        });

        var now = await RidesOfSeriesAsync(series.Id);
        Assert.All(now, ride => Assert.Equal("Bea Bert Cora Dora", Names(ride)));
        Assert.Equal(["Museum", "Museum", "Zoo", "Museum"], now.Select(ride => ride.Zielort));
        Assert.All(now, ride => Assert.All(ride.Teilnehmer, passenger =>
        {
            Assert.Equal(ride.Zielort, passenger.Teilstrecken[0].Zieladresse);
            Assert.Equal(passenger.Vorname == "Dora" ? "Bahnhof" : ride.Zielort, passenger.Teilstrecken[1].Abholadresse);
        }));
    }

    // Changing the destination in the form does not move the start of the way back. Correcting that later must not send
    // the dates that go elsewhere back from the destination of the form.
    [MariaDbFact]
    public async Task AStartOfTheWayBackCorrectedToTheDestinationFollowsTheDate()
    {
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(
            Ride(departure, await AddVehicleAsync(8)) with { Fahrttyp = "theme", Titel = "Ausflug", Zielort = "Burg" },
            [Guest("Ada", departure) with { Zieladresse = "Burg", Terminzeit = null, Rueckfahrt = new CreateRueckfahrtDto("Museum", "Abholstelle Ada", departure.AddHours(2), null) }],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 4)));

        // From the third date on, the ride goes to the zoo, way back included.
        var form = SeriesEdit(await ReadRideAsync(series.Fahrten[2].Id));
        await ChangedSeriesAsync(series.Fahrten[2].Id, form with
        {
            Fahrt = form.Fahrt with { Zielort = "Zoo" },
            Teilnehmer = [form.Teilnehmer[0] with { Zieladresse = "Zoo", Rueckfahrt = form.Teilnehmer[0].Rueckfahrt! with { Abholadresse = "Zoo" } }]
        });

        form = SeriesEdit(await ReadRideAsync(series.Fahrten[0].Id));
        await ChangedSeriesAsync(series.Fahrten[0].Id, form with
        {
            Teilnehmer = [form.Teilnehmer[0] with { Rueckfahrt = form.Teilnehmer[0].Rueckfahrt! with { Abholadresse = "Burg" } }]
        });

        Assert.Equal(["Burg", "Burg", "Zoo", "Zoo"], (await RidesOfSeriesAsync(series.Id)).Select(ride => ride.Teilnehmer[0].Teilstrecken[1].Abholadresse));
    }

    // Two seats without a name at the same stop differ only by phone number and aid. When one of them is called off and
    // the other one gets a name, nobody may get the number or the aid of the seat that is gone.
    [MariaDbFact]
    public async Task ASeatWithoutANameKeepsItsOwnPhoneNumberAndAid()
    {
        var departure = NextMonday().AddHours(9);
        var seat = Guest("", departure) with { Nachname = "", Abholadresse = "Marktplatz" };
        var series = await SeriesAsync(new CreateFahrtSerieRequest(
            Ride(departure, await AddVehicleAsync(8)) with { Status = "Gespeichert" },
            [seat with { Telefonnummer = "111", Hilfsmittel = "Rollstuhl" }, seat with { Telefonnummer = "222" }],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 3)));
        // On the last date only the first seat is left, with another number.
        var last = Edit(series.Fahrten[2]);
        await SaveAsync(last with { Teilnehmer = [last.Teilnehmer.Single(passenger => passenger.Telefonnummer == "111") with { Telefonnummer = "112" }] }, series.Fahrten[2].Id);

        var form = SeriesEdit(await ReadRideAsync(series.Fahrten[0].Id), includeChanged: true);
        await ChangedSeriesAsync(series.Fahrten[0].Id, form with
        {
            Teilnehmer = [form.Teilnehmer.Single(passenger => passenger.Telefonnummer == "222") with { Vorname = "Bea", Nachname = "Beispiel" }]
        });

        Assert.All((await RidesOfSeriesAsync(series.Id)).SelectMany(ride => ride.Teilnehmer),
            passenger => Assert.Equal("Bea 222 ", $"{passenger.Vorname} {passenger.Telefonnummer} {passenger.Hilfsmittel}"));
    }

    // Calling off the first of two seats without a name calls off the same one on every date, even without a number.
    [MariaDbFact]
    public async Task ASeatWithoutANameIsCalledOffOnEveryDate()
    {
        var departure = NextMonday().AddHours(9);
        var seat = Guest("", departure) with { Nachname = "", Abholadresse = "Marktplatz", Telefonnummer = null };
        var series = await SeriesAsync(new CreateFahrtSerieRequest(
            Ride(departure, await AddVehicleAsync(8)) with { Status = "Gespeichert" },
            [seat with { Hilfsmittel = "Rollstuhl" }, seat with { Hilfsmittel = "Rollator" }],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 3)));

        var form = SeriesEdit(await ReadRideAsync(series.Fahrten[0].Id));
        await ChangedSeriesAsync(series.Fahrten[0].Id, form with
        {
            Teilnehmer = [form.Teilnehmer.Single(passenger => passenger.Hilfsmittel == "Rollator")]
        });

        Assert.Equal(["Rollator", "Rollator", "Rollator"], (await RidesOfSeriesAsync(series.Id)).Select(ride => Assert.Single(ride.Teilnehmer).Hilfsmittel));
    }

    // A row saved without a name is nobody else once the name is there, typed or chosen from the list.
    [MariaDbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANameEnteredLaterKeepsWhatTheDateHas(bool fromTheList)
    {
        var departure = NextMonday().AddHours(9);
        var regular = await AddRegularPassengerAsync("Ada", "Testgast");
        var series = await SeriesAsync(new CreateFahrtSerieRequest(
            Ride(departure, await AddVehicleAsync(8)) with { Status = "Gespeichert" },
            [Guest("Ada", departure) with { Vorname = "", Nachname = "" }],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 2)));
        var second = Edit(series.Fahrten[1]);
        await SaveAsync(second with { Teilnehmer = [second.Teilnehmer[0] with { Hilfsmittel = "Rollator" }] }, series.Fahrten[1].Id);

        var form = SeriesEdit(await ReadRideAsync(series.Fahrten[0].Id), includeChanged: true);
        await ChangedSeriesAsync(series.Fahrten[0].Id, form with
        {
            Teilnehmer = [form.Teilnehmer[0] with { Vorname = "Ada", Nachname = "Testgast", FahrgastId = fromTheList ? regular : null }]
        });

        var ada = Assert.Single((await RidesOfSeriesAsync(series.Id))[1].Teilnehmer);
        Assert.Equal("Ada", ada.Vorname);
        Assert.Equal("Rollator", ada.Hilfsmittel);
    }

    // The form changes the way back along with the way there (F08). Where a date has another place for it, that one stays.
    [MariaDbFact]
    public async Task APlaceOfTheWayBackThatIsOnlyOnSomeDatesStaysWhenTheWayThereChanges()
    {
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, await AddVehicleAsync(8)),
            [Guest("Ada", departure) with { Abholadresse = "Altweg 1", Zieladresse = "Praxis", Rueckfahrt = new("Praxis", "Altweg 1", departure.AddHours(2), null) }],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 3)));

        async Task ChangeFromAsync(int date, Func<CreateFahrtTeilnehmerDto, CreateFahrtTeilnehmerDto> change)
        {
            var form = SeriesEdit(await ReadRideAsync(series.Fahrten[date].Id));
            await ChangedSeriesAsync(series.Fahrten[date].Id, form with { Teilnehmer = [change(form.Teilnehmer[0])] });
        }

        // From the second date on the way back leads to another place, and from the third on it starts at another one, too.
        await ChangeFromAsync(1, ada => ada with { Rueckfahrt = ada.Rueckfahrt! with { Zieladresse = "Bei der Tochter" } });
        await ChangeFromAsync(2, ada => ada with { Rueckfahrt = ada.Rueckfahrt! with { Abholadresse = "Apotheke" } });
        await ChangeFromAsync(0, ada => ada with { Abholadresse = "Neuweg 1", Zieladresse = "Klinik", Rueckfahrt = ada.Rueckfahrt! with { Abholadresse = "Klinik", Zieladresse = "Neuweg 1" } });

        Assert.Equal(["Neuweg 1, Klinik, Klinik, Neuweg 1", "Neuweg 1, Klinik, Klinik, Bei der Tochter", "Neuweg 1, Klinik, Apotheke, Bei der Tochter"],
            (await RidesOfSeriesAsync(series.Id)).Select(ride => string.Join(", ", ride.Teilnehmer[0].Teilstrecken.SelectMany(way => new[] { way.Abholadresse, way.Zieladresse }))));

        // Chosen here, a place counts for all of them.
        await ChangeFromAsync(0, ada => ada with { Rueckfahrt = ada.Rueckfahrt! with { Zieladresse = "Rathaus" } });
        Assert.Equal(["Rathaus", "Rathaus", "Rathaus"], (await RidesOfSeriesAsync(series.Id)).Select(ride => ride.Teilnehmer[0].Teilstrecken[1].Zieladresse));
    }

    // The other way round: the way back is somewhere else only in the form, or somebody is only on a later date.
    [MariaDbFact]
    public async Task TheWayBackOfADateGoesAlongWithItsOwnWayThere()
    {
        var departure = NextMonday().AddHours(9);
        CreateFahrtTeilnehmerDto Rider(string name, string destination, int week = 0) => Guest(name, departure.AddDays(7 * week)) with
        {
            Abholadresse = $"{name}-Weg", Zieladresse = destination, Terminzeit = null, Rueckfahrt = new(destination, $"{name}-Weg", departure.AddDays(7 * week).AddHours(2), null)
        };

        var toDoctor = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, await AddVehicleAsync(8)), [Rider("Ada", "Praxis")], new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 2)));
        var first = Edit(toDoctor.Fahrten[0]);
        await SaveAsync(first with { Teilnehmer = [first.Teilnehmer[0] with { Rueckfahrt = first.Teilnehmer[0].Rueckfahrt! with { Zieladresse = "Bei der Tochter" } }] }, toDoctor.Fahrten[0].Id);
        await ChangeAllAsync(toDoctor, form => form with { Teilnehmer = [form.Teilnehmer[0] with { Abholadresse = "Neuweg" }] });
        Assert.Equal(["Ada: Neuweg, Praxis, Praxis, Bei der Tochter", "Ada: Neuweg, Praxis, Praxis, Neuweg"], await WaysAsync(toDoctor));

        var trip = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, await AddVehicleAsync(8)) with { Fahrttyp = "theme", Titel = "Ausflug", Zielort = "Museum" },
            [Rider("Ada", "Museum")], new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 2)));
        var second = Edit(trip.Fahrten[1]);
        await SaveAsync(second with { Teilnehmer = [.. second.Teilnehmer, Rider("Emil", "Museum", week: 1)] }, trip.Fahrten[1].Id);
        await ChangeAllAsync(trip, form => form with
        {
            Fahrt = form.Fahrt with { Zielort = "Zoo" },
            Teilnehmer = [form.Teilnehmer[0] with { Zieladresse = "Zoo", Rueckfahrt = form.Teilnehmer[0].Rueckfahrt! with { Abholadresse = "Zoo" } }]
        });
        Assert.Equal(["Ada: Ada-Weg, Zoo, Zoo, Ada-Weg", "Ada: Ada-Weg, Zoo, Zoo, Ada-Weg | Emil: Emil-Weg, Zoo, Zoo, Emil-Weg"], await WaysAsync(trip));
    }

    // A way back added in the form leads back from where the date goes to where it picks the passenger up. If the date
    // has one already, its own places stay.
    [MariaDbFact]
    public async Task AnAddedWayBackFitsTheWayThereOfEveryDate()
    {
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, await AddVehicleAsync(8)),
            [Guest("Ada", departure) with { Abholadresse = "Altweg", Zieladresse = "Praxis" }], new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 4)));
        async Task ChangeDateAsync(int date, Func<CreateFahrtTeilnehmerDto, CreateFahrtTeilnehmerDto> change)
        {
            var form = Edit(series.Fahrten[date]);
            await SaveAsync(form with { Teilnehmer = [change(form.Teilnehmer[0])] }, series.Fahrten[date].Id);
        }

        await ChangeDateAsync(1, ada => ada with { Abholadresse = "Neuweg", Zieladresse = "Klinik" });
        await ChangeDateAsync(2, ada => ada with { Rueckfahrt = new("Praxis", "Bei der Tochter", series.Fahrten[2].Startzeit.AddHours(3), series.Fahrten[2].Startzeit.AddHours(4)) });
        await ChangeAllAsync(series, form => form with { Teilnehmer = [form.Teilnehmer[0] with { Rueckfahrt = new("Praxis", "Altweg", departure.AddHours(2), null) }] });

        Assert.Equal(["Ada: Altweg, Praxis, Praxis, Altweg", "Ada: Neuweg, Klinik, Klinik, Neuweg", "Ada: Altweg, Praxis, Praxis, Bei der Tochter", "Ada: Altweg, Praxis, Praxis, Altweg"],
            await WaysAsync(series));
        // The times are those of the form, also the arrival that is left empty there.
        Assert.All(await RidesOfSeriesAsync(series.Id), ride => Assert.Equal((ride.Datum.AddHours(11), null), (ride.Teilnehmer[0].Teilstrecken[1].Startzeit, ride.Teilnehmer[0].Teilstrecken[1].Endzeit)));

        // Another place counts for all of them.
        await ChangeAllAsync(series, form => form with { Teilnehmer = [form.Teilnehmer[0] with { Rueckfahrt = form.Teilnehmer[0].Rueckfahrt! with { Zieladresse = "Rathaus" } }] });
        Assert.All(await RidesOfSeriesAsync(series.Id), ride => Assert.Equal("Rathaus", ride.Teilnehmer[0].Teilstrecken[1].Zieladresse));
        // So does the one of the way there, wherever that is on the date.
        await ChangeAllAsync(series, form => form with { Teilnehmer = [form.Teilnehmer[0] with { Rueckfahrt = form.Teilnehmer[0].Rueckfahrt! with { Zieladresse = "Altweg" } }] });
        Assert.Equal(["Altweg", "Neuweg", "Altweg", "Altweg"], (await RidesOfSeriesAsync(series.Id)).Select(ride => ride.Teilnehmer[0].Teilstrecken[1].Zieladresse));
    }

    // Bert takes the place of Ada with another destination, but his way back starts at the earlier one. On a date where Ada
    // goes somewhere else, that place has nothing to do with him.
    [MariaDbFact]
    public async Task SomebodyElseDoesNotStartTheWayBackWhereTheEarlierPersonWas()
    {
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, await AddVehicleAsync(8)),
            [Guest("Ada", departure) with { Abholadresse = "Altweg", Zieladresse = "Praxis", Rueckfahrt = new("Praxis", "Altweg", departure.AddHours(2), null) }],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 2)));
        var second = Edit(series.Fahrten[1]);
        await SaveAsync(second with { Teilnehmer = [second.Teilnehmer[0] with { Zieladresse = "Zahnarzt", Rueckfahrt = second.Teilnehmer[0].Rueckfahrt! with { Abholadresse = "Zahnarzt" } }] }, series.Fahrten[1].Id);

        await ChangeAllAsync(series, form => form with { Teilnehmer = [form.Teilnehmer[0] with { Vorname = "Bert", Nachname = "Beispiel", Zieladresse = "Klinik" }] });

        Assert.Equal(["Bert: Altweg, Klinik, Praxis, Altweg", "Bert: Altweg, Klinik, Praxis, Altweg"], await WaysAsync(series));
    }

    private async Task ChangeAllAsync(FahrtSerieDto series, Func<UpdateFahrtSerieRequest, UpdateFahrtSerieRequest> change)
        => await ChangedSeriesAsync(series.Fahrten[0].Id, change(SeriesEdit(await ReadRideAsync(series.Fahrten[0].Id), includeChanged: true)));

    private async Task<IEnumerable<string>> WaysAsync(FahrtSerieDto series)
        => (await RidesOfSeriesAsync(series.Id)).Select(ride => string.Join(" | ", ride.Teilnehmer.OrderBy(passenger => passenger.Vorname)
            .Select(passenger => $"{passenger.Vorname}: {string.Join(", ", passenger.Teilstrecken.SelectMany(way => new[] { way.Abholadresse, way.Zieladresse }))}")));

    // Small letters or first and last name the wrong way round are corrections, too. Another person whose first name
    // is the last name of the earlier one is not. In a draft there can be only one name, the first or the last.
    [MariaDbTheory]
    [InlineData("ada", "testgast", "Ada", "Testgast", true)]
    [InlineData("Testgast", "Ada", "Ada", "Testgast", true)]
    [InlineData("Thomas", "Martin", "Martin", "Schulz", false)]
    [InlineData("Testgast", "", "Ada", "Testgast", true)]
    [InlineData("Ada", "", "Ada", "Testgast", true)]
    [InlineData("Ada", "", "Bert", "", false)]
    public async Task ACorrectedSpellingOfTheNameKeepsWhatTheDateHas(string firstName, string lastName, string newFirstName, string newLastName, bool isSamePerson)
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle) with { Status = "Gespeichert" },
            [Guest("Ada", departure) with { Vorname = firstName, Nachname = lastName }],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 2)));
        var second = Edit(series.Fahrten[1]);
        await SaveAsync(second with { Teilnehmer = [second.Teilnehmer[0] with { Hilfsmittel = "Rollator" }] }, series.Fahrten[1].Id);

        var form = SeriesEdit(await ReadRideAsync(series.Fahrten[0].Id), includeChanged: true);
        await ChangedSeriesAsync(series.Fahrten[0].Id, form with { Teilnehmer = [form.Teilnehmer[0] with { Vorname = newFirstName, Nachname = newLastName }] });

        var now = Assert.Single((await RidesOfSeriesAsync(series.Id))[1].Teilnehmer);
        Assert.Equal($"{newFirstName} {newLastName}", $"{now.Vorname} {now.Nachname}");
        Assert.Equal(isSamePerson ? "Rollator" : null, now.Hilfsmittel);
    }

    [MariaDbFact]
    public async Task APassengerIsFoundInTheOtherDatesAlsoAsRegularPassenger()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle), [Guest("Ada", departure), Guest("Bert", departure.AddMinutes(5))],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 4)));
        var rides = series.Fahrten;

        // On the second date alone Ada becomes a regular passenger.
        var second = Edit(rides[1]);
        var regular = await SaveAsync(second with
        {
            Teilnehmer = [.. second.Teilnehmer.Select(passenger => passenger.Vorname == "Ada" ? passenger with { AlsStammgastSpeichern = true } : passenger)]
        }, rides[1].Id);
        Assert.NotNull(regular.Teilnehmer.Single(passenger => passenger.Vorname == "Ada").FahrgastId);

        // From there on she gets a new phone number. The later dates have her by her name and change her, once.
        var form = SeriesEdit(regular);
        await ChangedSeriesAsync(rides[1].Id, form with
        {
            Teilnehmer = [.. form.Teilnehmer.Select(passenger => passenger.Vorname == "Ada" ? passenger with { Telefonnummer = "+49 000 999" } : passenger)]
        });
        var now = await RidesOfSeriesAsync(series.Id);
        Assert.Equal(["Ada Bert", "Ada Bert", "Ada Bert", "Ada Bert"], now.Select(Names));
        Assert.Equal(["+49 000 100", "+49 000 999", "+49 000 999", "+49 000 999"],
            now.Select(ride => ride.Teilnehmer.Single(passenger => passenger.Vorname == "Ada").Telefonnummer));

        // Removed from there on, she is gone from the later dates too.
        form = SeriesEdit(now[1]);
        await ChangedSeriesAsync(rides[1].Id, form with { Teilnehmer = [.. form.Teilnehmer.Where(passenger => passenger.Vorname != "Ada")] });
        Assert.Equal(["Ada Bert", "Bert", "Bert", "Bert"], (await RidesOfSeriesAsync(series.Id)).Select(Names));
    }

    [MariaDbFact]
    public async Task APassengerTheOtherDatesDoNotKnowIsNotAddedThere()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle), [Guest("Ada", departure), Guest("Bert", departure.AddMinutes(5))],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 3)));
        var rides = series.Fahrten;

        // Renamed on the second date alone, then changed from there on.
        var second = Edit(rides[1]);
        var renamed = await SaveAsync(second with
        {
            Teilnehmer = [.. second.Teilnehmer.Select(passenger => passenger.Vorname == "Ada" ? passenger with { Vorname = "Adele" } : passenger)]
        }, rides[1].Id);
        var form = SeriesEdit(renamed);
        await ChangedSeriesAsync(rides[1].Id, form with
        {
            Teilnehmer = [.. form.Teilnehmer.Select(passenger => passenger.Vorname == "Adele" ? passenger with { Telefonnummer = "+49 000 999" } : passenger)]
        });

        var now = await RidesOfSeriesAsync(series.Id);
        Assert.Equal(["Ada Bert", "Adele Bert", "Ada Bert"], now.Select(Names));
        Assert.Equal("+49 000 100", now[2].Teilnehmer.Single(passenger => passenger.Vorname == "Ada").Telefonnummer);
    }

    [MariaDbFact]
    public async Task TwoPassengersOfTheSameNameAreNotMixedUp()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle),
            [Guest("Ada", departure) with { Abholadresse = "Nord" }, Guest("Ada", departure.AddMinutes(10)) with { Abholadresse = "Süd" }],
            new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 3)));

        // The second one gets a new phone number from the first date on.
        var form = SeriesEdit(series.Fahrten[0]);
        await ChangedSeriesAsync(series.Fahrten[0].Id, form with
        {
            Teilnehmer = [.. form.Teilnehmer.Select(passenger => passenger.Abholadresse == "Süd" ? passenger with { Telefonnummer = "+49 000 999" } : passenger)]
        });

        Assert.All(await RidesOfSeriesAsync(series.Id), ride => Assert.Equal(["Nord +49 000 100", "Süd +49 000 999"],
            ride.Teilnehmer.Select(passenger => $"{passenger.Teilstrecken[0].Abholadresse} {passenger.Telefonnummer}").Order()));

        // Two new regular passengers of the same name are two regular passengers in every date.
        var name = $"Doppelt {Guid.NewGuid():N}";
        var twins = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure.AddDays(1).AddHours(4), vehicle),
            [Guest("Ada", departure.AddDays(1).AddHours(4)) with { Nachname = name, AlsStammgastSpeichern = true, Abholadresse = "Nord" },
             Guest("Ada", departure.AddDays(1).AddHours(4).AddMinutes(10)) with { Nachname = name, AlsStammgastSpeichern = true, Abholadresse = "Süd" }],
            new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 3)));
        var regulars = await api.WithDbAsync(db => db.Fahrgaeste.Where(passenger => passenger.Nachname == name).Select(passenger => passenger.Id).ToListAsync());
        Assert.Equal(2, regulars.Count);
        Assert.All(twins.Fahrten, ride => Assert.Equal(regulars.Order(), ride.Teilnehmer.Select(passenger => passenger.FahrgastId!.Value).Order()));
    }

    [MariaDbFact]
    public async Task ADriverWhoEnteredThemselvesKeepsTheirDate()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle), [Guest("Ada", departure)],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 4)));
        var rides = series.Fahrten;
        using (var registered = await RegisterAsync(rides[2].Id))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, registered);

        // From the first date on another driver, without the dates changed on their own.
        var form = SeriesEdit(rides[0]);
        var changed = await ChangedSeriesAsync(rides[0].Id, form with { Fahrt = form.Fahrt with { FahrerId = DriverB, Status = "Zugewiesen" } });

        Assert.Equal([DriverB, DriverB, DriverA, DriverB], (await RidesOfSeriesAsync(series.Id)).Select(ride => ride.FahrerId));
        Assert.Equal((0, 1), (changed.Unveraendert, changed.FahrerBehalten));

        // Asked to, the series takes the driver everywhere.
        form = SeriesEdit(await ReadRideAsync(rides[0].Id), includeChanged: true);
        changed = await ChangedSeriesAsync(rides[0].Id, form with { Fahrt = form.Fahrt with { FahrerId = DriverA } });
        Assert.Equal([DriverA, DriverA, DriverA, DriverA], (await RidesOfSeriesAsync(series.Id)).Select(ride => ride.FahrerId));
        Assert.Equal((0, 0), (changed.Unveraendert, changed.FahrerBehalten));
    }

    // Only somebody else who drives a date keeps it: the new driver also gets the dates without one, and those who
    // are empty anyway or already have the new driver are not reported.
    [MariaDbFact]
    public async Task ADateWithoutADriverTakesTheNewDriver()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle), [Guest("Ada", departure)],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 4)));
        var rides = series.Fahrten;
        using (var registered = await RegisterAsync(rides[0].Id))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, registered);
        using (var assigned = await AssignAsync(rides[2].Id, $"driver/{DriverB}"))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, assigned);

        // The first date has driver A, the third already driver B, the others nobody.
        var form = SeriesEdit(await ReadRideAsync(rides[0].Id));
        var changed = await ChangedSeriesAsync(rides[0].Id, form with { Fahrt = form.Fahrt with { FahrerId = DriverB } });
        Assert.Equal([DriverB, DriverB, DriverB, DriverB], (await RidesOfSeriesAsync(series.Id)).Select(ride => ride.FahrerId));
        Assert.Equal((0, 0), (changed.Unveraendert, changed.FahrerBehalten));

        // Without a driver from the second date on: only the third has somebody else.
        using (var assigned = await AssignAsync(rides[2].Id, $"driver/{DriverA}"))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, assigned);
        form = SeriesEdit(await ReadRideAsync(rides[1].Id));
        changed = await ChangedSeriesAsync(rides[1].Id, form with { Fahrt = form.Fahrt with { FahrerId = null } });
        Assert.Equal([DriverB, null, DriverA, null], (await RidesOfSeriesAsync(series.Id)).Select(ride => ride.FahrerId));
        Assert.Equal((0, 1), (changed.Unveraendert, changed.FahrerBehalten));

        // The same from the first date on, where the others are empty already.
        form = SeriesEdit(await ReadRideAsync(rides[0].Id));
        changed = await ChangedSeriesAsync(rides[0].Id, form with { Fahrt = form.Fahrt with { FahrerId = null } });
        Assert.Equal([null, null, DriverA, null], (await RidesOfSeriesAsync(series.Id)).Select(ride => ride.FahrerId));
        Assert.Equal((0, 1), (changed.Unveraendert, changed.FahrerBehalten));
    }

    [MariaDbFact]
    public async Task AssigningADriverToOneDateKeepsItInTheSeries()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle), [Guest("Ada", departure)],
            new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 4)));
        var rides = series.Fahrten;
        foreach (var ride in rides.Take(3))
        {
            using var assigned = await AssignAsync(ride.Id, $"driver/{DriverA}");
            await ApiAssert.StatusAsync(HttpStatusCode.OK, assigned);
        }
        var fourth = Edit(rides[3]);
        Assert.False((await SaveAsync(fourth with { Fahrt = fourth.Fahrt with { FahrerId = DriverB } }, rides[3].Id)).SerieEinzelnGeaendert);
        Assert.All(await RidesOfSeriesAsync(series.Id), ride => Assert.False(ride.SerieEinzelnGeaendert));

        // Half an hour later from the first date on: every date moves and keeps its driver.
        var form = SeriesEdit(await ReadRideAsync(rides[0].Id));
        var ada = form.Teilnehmer[0];
        var changed = await ChangedSeriesAsync(rides[0].Id, form with
        {
            Fahrt = form.Fahrt with { Startzeit = form.Fahrt.Startzeit.AddMinutes(30) },
            Teilnehmer = [ada with { Startzeit = ada.Startzeit!.Value.AddMinutes(30), Terminzeit = ada.Terminzeit!.Value.AddMinutes(30) }]
        });

        Assert.Equal((0, 0), (changed.Unveraendert, changed.FahrerBehalten));
        var now = await RidesOfSeriesAsync(series.Id);
        Assert.All(now, ride => Assert.Equal(new TimeSpan(9, 30, 0), ride.Startzeit.TimeOfDay));
        Assert.Equal([DriverA, DriverA, DriverA, DriverB], now.Select(ride => ride.FahrerId));
    }

    [MariaDbFact]
    public async Task TheOverviewOfAnotherDriversRideDoesNotTellItsSeries()
    {
        var vehicle = await AddVehicleAsync(8);
        var departure = NextMonday().AddHours(9);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle, DriverB) with { Tour = "Vormittag" }, [Guest("Ada", departure)],
            new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 2)));
        var ids = series.Fahrten.Select(ride => ride.Id).ToList();

        var seen = (await (await api.ClientAsync(TestAccounts.FahrerA)).GetFromJsonAsync<List<FahrtenDto>>(CalendarPaths.Rides(departure, departure.AddDays(1))))!
            .Where(ride => ids.Contains(ride.Id)).ToList();

        Assert.Equal(2, seen.Count);
        Assert.All(seen, ride => Assert.Equal((true, (int?)null, (SerienRegelDto?)null, false, "Vormittag"),
            (ride.NurUebersicht, ride.SerieId, ride.Serie, ride.SerieEinzelnGeaendert, ride.Tour)));
    }

    [MariaDbFact]
    public async Task DeletingTheWholeSeriesKeepsThePastDates()
    {
        var vehicle = await AddVehicleAsync(8);
        var today = TimeZoneInfo.ConvertTime(DateTime.UtcNow, Services.RideTimes.Berlin).Date;
        // Three and one day ago, in one and in three days.
        var departure = today.AddDays(-3).AddHours(10);
        var series = await SeriesAsync(new CreateFahrtSerieRequest(Ride(departure, vehicle), [Guest("Ada", departure)],
            new SerienRegelDto(SerienRegel.Taeglich, Intervall: 2, Anzahl: 4)));

        using var everything = await (await DispatcherAsync()).DeleteAsync($"/api/v1/rides/{series.Fahrten[3].Id}/series?all=true");

        await ApiAssert.StatusAsync(HttpStatusCode.OK, everything);
        Assert.Equal(new FahrtSerieGeloeschtDto(2, 2), await everything.Content.ReadFromJsonAsync<FahrtSerieGeloeschtDto>());
        Assert.Equal([today.AddDays(-3), today.AddDays(-1)], (await RidesOfSeriesAsync(series.Id)).Select(ride => ride.Datum));
    }

    private static string Names(FahrtenDto ride) => string.Join(' ', ride.Teilnehmer.Select(passenger => passenger.Vorname).Order());

    private async Task<int> CreateRideAsync(int vehicleId, DateTime departure, int? driverId = null, string? tour = null, string query = "")
    {
        using var response = await (await DispatcherAsync()).PostAsJsonAsync($"/api/v1/rides{query}",
            new CreateFahrtRequest(Ride(departure, vehicleId, driverId) with { Tour = tour }, [Guest("Emil", departure)]));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<FahrtenDto>())!.Id;
    }
}
