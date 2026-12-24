using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

// Departure, pickup, appointment and drop-off, the planned end without a stated end, and local time in
// Europe/Berlin around midnight and on the days the clocks change.
[Trait("Anforderung", "F08")]
public sealed class RideTimesTests
{
    private const int UsualDuration = 60;
    private static readonly DateTime Departure = new(2030, 7, 17, 9, 0, 0);

    [Fact]
    public void AStatedEndIsThePlannedEnd()
    {
        var end = Departure.AddHours(5);

        Assert.Equal(end, RideTimes.PlannedEnd(Departure, end, [new(Departure.AddHours(6), null, null)], UsualDuration));
    }

    [Fact]
    public void WithoutAnEndTheRideTakesTheUsualDurationFromItsDeparture()
    {
        RideLegTimes[] legs = [new(Departure, null, Departure.AddMinutes(20)), new(Departure.AddMinutes(10), Departure.AddMinutes(40), null)];

        Assert.Equal(Departure.AddMinutes(UsualDuration), RideTimes.PlannedEnd(Departure, null, legs, UsualDuration));
    }

    [Fact]
    public void WithoutAnEndTheRideLastsUntilTheLastDropOffOrAppointment()
    {
        Assert.Equal(Departure.AddMinutes(95), RideTimes.PlannedEnd(Departure, null,
            [new(Departure, null, Departure.AddMinutes(95))], UsualDuration));
        Assert.Equal(Departure.AddMinutes(80), RideTimes.PlannedEnd(Departure, null,
            [new(Departure, Departure.AddMinutes(80), null)], UsualDuration));
    }

    [Fact]
    public void APickupWithoutDropOffIsAssumedToTakeTheUsualDuration()
    {
        var wayBack = new RideLegTimes(Departure.AddHours(4), null, null);

        Assert.Equal(Departure.AddHours(5), RideTimes.PlannedEnd(Departure, null,
            [new(Departure, Departure.AddMinutes(30), null), wayBack], UsualDuration));
    }

    [Fact]
    public void TheWayBackOfAParticipantIsOneOfItsLegs()
    {
        var participant = new CreateFahrtTeilnehmerDto(null, "Ada", "Muster", null, null, false, "Haus", "Praxis",
            Departure, null, null, null, Terminzeit: Departure.AddMinutes(30),
            Rueckfahrt: new CreateRueckfahrtDto("Praxis", "Haus", Departure.AddHours(3), Departure.AddHours(3).AddMinutes(20)));

        Assert.Equal(
            [new RideLegTimes(Departure, Departure.AddMinutes(30), null), new RideLegTimes(Departure.AddHours(3), null, Departure.AddHours(3).AddMinutes(20))],
            RideLegTimes.Of(participant));
    }

    [Theory]
    // An ordinary day and a ride past midnight.
    [InlineData("2030-07-17 09:00", 60, "2030-07-17 10:00")]
    [InlineData("2030-12-31 23:30", 60, "2031-01-01 00:30")]
    // 28 March 2027: the clocks jump from 02:00 to 03:00, the night has an hour less.
    [InlineData("2027-03-28 01:30", 60, "2027-03-28 03:30")]
    [InlineData("2027-03-28 01:00", 120, "2027-03-28 04:00")]
    [InlineData("2027-03-28 03:00", 60, "2027-03-28 04:00")]
    // 31 October 2027: the clocks go back from 03:00 to 02:00, the night has an hour more.
    [InlineData("2027-10-31 01:30", 120, "2027-10-31 02:30")]
    [InlineData("2027-10-31 00:00", 240, "2027-10-31 03:00")]
    public void DurationsAreRealTimeInBerlin(string start, int minutes, string expected)
    {
        Assert.Equal(Parse(expected), RideTimes.AddMinutes(Parse(start), minutes));
    }

    [Fact]
    public void ThePlannedEndOnTheDayOfTheClockChangeIsTheUsualDurationLater()
    {
        var departure = Parse("2027-03-28 01:30");

        Assert.Equal(Parse("2027-03-28 03:30"), RideTimes.PlannedEnd(departure, null, [], UsualDuration));
    }

    [Theory]
    [InlineData("2027-03-28 02:00", true)]
    [InlineData("2027-03-28 02:30", true)]
    [InlineData("2027-03-28 01:59", false)]
    [InlineData("2027-03-28 03:00", false)]
    [InlineData("2027-10-31 02:30", false)]
    [InlineData("2030-07-17 02:30", false)]
    public void OnlyTheHourSkippedInSpringDoesNotExist(string time, bool skipped)
    {
        Assert.Equal(skipped, RideTimes.IsSkippedByClockChange(Parse(time)));
    }

    [Fact]
    public void ASkippedClockTimeFromOlderDataCountsAsTheTimeAfterTheJump()
    {
        Assert.Equal(Parse("2027-03-28 04:30"), RideTimes.AddMinutes(Parse("2027-03-28 02:30"), 60));
    }

    [Fact]
    public void UtcBecomesTheClockTimeInBerlin()
    {
        Assert.Equal(Parse("2030-07-17 11:00"), RideTimes.ToLocal(new DateTime(2030, 7, 17, 9, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(Parse("2030-01-17 10:00"), RideTimes.ToLocal(new DateTime(2030, 1, 17, 9, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void ThePassengersWayThereAndBackTakeTheirOwnSeatTimes()
    {
        var end = Departure.AddHours(5);
        var appointment = Departure.AddMinutes(30);
        var pickupBack = Departure.AddHours(3);
        RideLegTimes[] legs = [new(Departure, appointment, null), new(pickupBack, null, null)];

        var occupancy = RideOccupancyService.Calculate(Departure, end, 1,
            RideOccupancyService.SeatIntervals(legs, false, Departure, end));

        Assert.Equal(1, occupancy.MaximaleBelegung);
        Assert.Equal(
            [(Departure, appointment, 1, 0), (appointment, pickupBack, 0, 1), (pickupBack, end, 1, 0)],
            occupancy.Abschnitte.Select(section => (section.Startzeit, section.Endzeit, section.Belegt, section.Frei)));
    }

    [Fact]
    public void TheDropOffEndsTheSeatBeforeTheAppointment()
    {
        var end = Departure.AddHours(1);
        RideLegTimes[] legs = [new(Departure, Departure.AddMinutes(40), Departure.AddMinutes(25))];

        Assert.Equal([new RideOccupancyInterval(Departure, Departure.AddMinutes(25), true)],
            RideOccupancyService.SeatIntervals(legs, true, Departure, end));
    }

    private static DateTime Parse(string value) => DateTime.ParseExact(value, "yyyy-MM-dd HH:mm", null);

    // Older data can hold a time from the hour that is skipped in spring.
    [Theory]
    [InlineData("2027-01-15 09:00", "2027-01-15 08:00")]
    [InlineData("2027-07-15 09:00", "2027-07-15 07:00")]
    [InlineData("2027-03-28 02:30", "2027-03-28 01:30")]
    public void EveryClockTimeHasAMoment(string local, string moment)
        => Assert.Equal(Parse(moment), RideTimes.MomentOf(Parse(local)));
}
