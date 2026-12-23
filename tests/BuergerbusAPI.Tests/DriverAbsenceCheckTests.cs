using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuergerbusAPI.Tests;

// The check itself, straight at the service. What a planner gets to see of it is covered by RideDriverAbsenceApiTests.
[Trait("Bereich", "Fahrerverwaltung")]
[Trait("Anforderung", "F04")]
public sealed class DriverAbsenceCheckTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private static readonly DateTime Day = new(2031, 5, 14);

    [Theory]
    // Whole days are named without times, and the last one is the day before the end.
    [InlineData("2031-05-14 00:00", "2031-05-15 00:00", "am 14.05.2031")]
    [InlineData("2031-05-14 00:00", "2031-05-17 00:00", "vom 14.05.2031 bis 16.05.2031")]
    [InlineData("2031-12-31 00:00", "2032-01-02 00:00", "vom 31.12.2031 bis 01.01.2032")]
    [InlineData("2031-05-14 09:00", "2031-05-14 10:30", "am 14.05.2031 von 09:00 bis 10:30 Uhr")]
    [InlineData("2031-05-14 14:00", "2031-05-15 00:00", "am 14.05.2031 von 14:00 bis 00:00 Uhr")]
    [InlineData("2031-05-14 00:00", "2031-05-14 12:00", "am 14.05.2031 von 00:00 bis 12:00 Uhr")]
    [InlineData("2031-05-14 14:00", "2031-05-16 08:00", "vom 14.05.2031, 14:00 Uhr, bis 16.05.2031, 08:00 Uhr")]
    public void PeriodIsNamedAsEntered(string from, string to, string expected)
        => Assert.Equal(expected, RideConflictService.Period(Parse(from), Parse(to)));

    [Theory]
    [InlineData("Der ausgewählte Fahrer ist in diesem Zeitraum abwesend.", RideConflictService.Absence)]
    [InlineData("Der ausgewählte Fahrer ist in diesem Zeitraum abwesend.", RideConflictService.Seats, RideConflictService.Absence)]
    [InlineData("Der ausgewählte Fahrer ist in diesem Zeitraum bereits eingeplant.", RideConflictService.Absence, RideConflictService.Driver)]
    [InlineData("Das ausgewählte Fahrzeug ist in diesem Zeitraum bereits belegt.", RideConflictService.Absence, RideConflictService.Vehicle)]
    [InlineData("Das ausgewählte Fahrzeug ist in diesem Zeitraum gesperrt.", RideConflictService.Absence, RideConflictService.Blocked)]
    public void SummaryNamesTheAbsenceOnlyWithoutAnythingElse(string expected, params string[] kinds)
        => Assert.Equal(expected, RideConflictService.Summary(kinds.Select(kind => new RideOverlapDto(kind, "", null, Day, Day.AddHours(1)))));

    // The driver is absent from 10:00 to 14:00.
    [MariaDbTheory]
    [InlineData("08:00", "09:00", false)]
    [InlineData("09:00", "10:00", false)]
    [InlineData("09:00", "10:01", true)]
    [InlineData("10:00", "14:00", true)]
    [InlineData("11:00", "12:00", true)]
    [InlineData("08:00", "16:00", true)]
    [InlineData("13:59", "15:00", true)]
    [InlineData("14:00", "15:00", false)]
    public async Task AbsenceCountsOnlyDuringTheRide(string start, string end, bool isAbsent)
    {
        var driverId = await CreateDriverAsync();
        await AddAbsenceAsync(driverId, At("10:00"), At("14:00"));

        var found = await CheckAsync(service => service.FindAbsencesAsync(driverId, At(start), At(end)));

        Assert.Equal(isAbsent ? [Absent(At("10:00"), At("14:00"), "am 14.05.2031 von 10:00 bis 14:00 Uhr")] : [], found);
    }

    [MariaDbFact]
    public async Task AWholeDayEndsAtMidnight()
    {
        var driverId = await CreateDriverAsync();
        await AddAbsenceAsync(driverId, Day, Day.AddDays(1));

        Assert.Empty(await CheckAsync(service => service.FindAbsencesAsync(driverId, Day.AddHours(-1), Day)));
        Assert.Single(await CheckAsync(service => service.FindAbsencesAsync(driverId, Day.AddHours(-1), Day.AddMinutes(1))));
        Assert.Single(await CheckAsync(service => service.FindAbsencesAsync(driverId, Day.AddHours(23), Day.AddHours(25))));
        Assert.Empty(await CheckAsync(service => service.FindAbsencesAsync(driverId, Day.AddDays(1), Day.AddDays(1).AddHours(1))));
    }

    [MariaDbFact]
    public async Task EveryAbsenceOfThisDriverIsNamedInOrder()
    {
        var (driverId, colleagueId) = (await CreateDriverAsync(), await CreateDriverAsync());
        await AddAbsenceAsync(driverId, At("12:00"), At("13:00"), AbwesenheitsArt.Fortbildung);
        await AddAbsenceAsync(driverId, At("09:00"), At("10:00"), AbwesenheitsArt.Krank);
        await AddAbsenceAsync(colleagueId, Day, Day.AddDays(1));

        var found = await CheckAsync(service => service.FindAbsencesAsync(driverId, At("08:00"), At("16:00")));

        Assert.Equal(
            [
                Absent(At("09:00"), At("10:00"), "am 14.05.2031 von 09:00 bis 10:00 Uhr", "Krank"),
                Absent(At("12:00"), At("13:00"), "am 14.05.2031 von 12:00 bis 13:00 Uhr", "Fortbildung")
            ], found);
    }

    [MariaDbFact]
    public async Task ThePlannedEndOfTheRideCounts()
    {
        var driverId = await CreateDriverAsync();
        await AddAbsenceAsync(driverId, At("10:00"), At("14:00"));
        var ride = Ride(driverId, At("08:30"));

        // Without an end the ride takes the usual hour, with the way back of a passenger it takes longer.
        Assert.Empty(await FindAsync(ride));
        Assert.Single(await FindAsync(ride, legs: new RideLegTimes(At("09:15"), null, null)));
        // An end of its own comes first.
        Assert.Empty(await FindAsync(ride with { Endzeit = At("10:00") }));
        Assert.Single(await FindAsync(ride with { Endzeit = At("10:30") }));
        // Until after midnight, into an absence of the next day.
        await AddAbsenceAsync(driverId, Day.AddDays(1), Day.AddDays(2));
        Assert.Equal([Day.AddDays(1)], (await FindAsync(Ride(driverId, At("23:30")))).Select(item => item.Startzeit));
    }

    [MariaDbFact]
    public async Task WithoutDriverVehicleOrDepartureNothingIsChecked()
    {
        var driverId = await CreateDriverAsync();
        await AddAbsenceAsync(driverId, Day, Day.AddDays(1));
        var ride = Ride(driverId, At("09:00"));

        Assert.Equal([RideConflictService.Absence], (await FindAsync(ride)).Select(item => item.Art));
        Assert.Empty(await FindAsync(ride with { FahrerId = null }));
        Assert.Empty(await FindAsync(ride with { FahrzeugId = null }));
        Assert.Empty(await FindAsync(ride with { Startzeit = default }));
        // The validation of the times names an end before the departure.
        Assert.Empty(await FindAsync(ride with { Endzeit = At("08:00") }));
        // The vehicle is driven by whoever rents it.
        Assert.Empty(await FindAsync(ride with { Fahrttyp = "Vermietung" }, isRental: true));
    }

    [MariaDbFact]
    public async Task ABlockedVehicleAndTheAbsenceAreBothNamed()
    {
        var driverId = await CreateDriverAsync();
        await AddAbsenceAsync(driverId, At("10:00"), At("14:00"));
        await api.WithDbAsync(db =>
        {
            db.Sperrzeiten.Add(new Sperrzeit { FahrzeugId = api.Data.VehicleA, InitiativeId = api.Data.InitiativeA, Von = At("09:00"), Bis = At("12:00"), Grund = "Werkstatt" });
            return db.SaveChangesAsync();
        });
        var ride = Ride(driverId, At("11:00")) with { FahrzeugId = api.Data.VehicleA };

        Assert.Equal([RideConflictService.Blocked, RideConflictService.Absence], (await FindAsync(ride)).Select(item => item.Art));
        Assert.Equal([RideConflictService.Blocked], (await FindAsync(ride with { FahrerId = null })).Select(item => item.Art));
        Assert.Equal([RideConflictService.Absence], (await FindAsync(ride with { Startzeit = At("12:00") })).Select(item => item.Art));
    }

    private static DateTime Parse(string time) => DateTime.ParseExact(time, "yyyy-MM-dd HH:mm", null);

    private static DateTime At(string time) => Day + TimeSpan.Parse(time);

    private static RideOverlapDto Absent(DateTime from, DateTime to, string period, string kind = "Urlaub")
        => new("Abwesenheit", $"Der Fahrer ist {period} abwesend ({kind}).", null, from, to);

    // No vehicle has this number, so the ride meets no other one.
    private static FahrtMetaDto Ride(int driverId, DateTime departure)
        => new("Testfahrt", departure.Date, null, "Testziel", "standard", departure, null, null, "Offen", driverId, int.MaxValue, null);

    private Task<List<RideOverlapDto>> FindAsync(FahrtMetaDto ride, bool isRental = false, params RideLegTimes[] legs)
        => CheckAsync(service => service.FindAsync(ride, api.Data.InitiativeA, null, isRental, legs));

    private Task<List<RideOverlapDto>> CheckAsync(Func<RideConflictService, Task<List<RideOverlapDto>>> check)
        => api.WithScopeAsync(services => check(services.GetRequiredService<RideConflictService>()));

    private async Task<int> CreateDriverAsync()
    {
        var (userId, _) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        return await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == userId).Select(item => item.Id).SingleAsync());
    }

    private Task<int> AddAbsenceAsync(int driverId, DateTime from, DateTime to, AbwesenheitsArt kind = AbwesenheitsArt.Urlaub)
        => api.WithDbAsync(db =>
        {
            db.Abwesenheiten.Add(new Abwesenheit { FahrerId = driverId, InitiativeId = api.Data.InitiativeA, Von = from, Bis = to, Art = kind });
            return db.SaveChangesAsync();
        });
}
