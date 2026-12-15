using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

// The dates of a series of recurring rides: daily, weekly on one or more weekdays, monthly, every n days, weeks
// or months, until a day or for a number of rides.
[Trait("Anforderung", "F09")]
public sealed class RideSeriesTests
{
    // A Monday.
    private static readonly DateTime Monday = new(2027, 1, 4);

    [Fact]
    public void AWeeklySeriesRepeatsOnTheWeekdayOfItsFirstDate()
    {
        var rule = new SerienRegelDto(SerienRegel.Woechentlich, Anzahl: 4);

        Assert.Null(RideSeries.Validate(rule, Monday));
        Assert.Equal([Monday, Monday.AddDays(7), Monday.AddDays(14), Monday.AddDays(21)], RideSeries.Dates(rule, Monday));
    }

    [Fact]
    public void AWeeklySeriesCanHaveSeveralWeekdaysAndEndsOnItsLastDay()
    {
        // Monday, Wednesday and Friday, starting on a Wednesday: the Monday before is not part of it.
        var wednesday = Monday.AddDays(2);
        var rule = new SerienRegelDto(SerienRegel.Woechentlich, Wochentage: [5, 1, 3], Ende: Monday.AddDays(11));

        Assert.Equal(
            [wednesday, Monday.AddDays(4), Monday.AddDays(7), Monday.AddDays(9), Monday.AddDays(11)],
            RideSeries.Dates(rule, wednesday));
    }

    [Fact]
    public void EveryOtherWeekSkipsAWeek()
    {
        var rule = new SerienRegelDto(SerienRegel.Woechentlich, Intervall: 2, Wochentage: [2, 4], Anzahl: 4);

        Assert.Equal(
            [Monday.AddDays(1), Monday.AddDays(3), Monday.AddDays(15), Monday.AddDays(17)],
            RideSeries.Dates(rule, Monday));
    }

    [Fact]
    public void ADailySeriesCountsItsDays()
    {
        Assert.Equal([Monday, Monday.AddDays(1), Monday.AddDays(2)],
            RideSeries.Dates(new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 3), Monday));
        Assert.Equal([Monday, Monday.AddDays(3), Monday.AddDays(6)],
            RideSeries.Dates(new SerienRegelDto(SerienRegel.Taeglich, Intervall: 3, Ende: Monday.AddDays(8)), Monday));
    }

    [Fact]
    public void AMonthlySeriesKeepsItsDayAndTakesTheLastDayOfShorterMonths()
    {
        var first = new DateTime(2027, 1, 31);

        Assert.Equal(
            [first, new DateTime(2027, 2, 28), new DateTime(2027, 3, 31), new DateTime(2027, 4, 30)],
            RideSeries.Dates(new SerienRegelDto(SerienRegel.Monatlich, Anzahl: 4), first));
        Assert.Equal(
            [first, new DateTime(2027, 4, 30)],
            RideSeries.Dates(new SerienRegelDto(SerienRegel.Monatlich, Intervall: 3, Ende: new DateTime(2027, 6, 30)), first));
    }

    [Theory]
    [InlineData(0, 5, null, "zwischen 1 und 99")]
    [InlineData(1, null, null, "entweder ein Enddatum oder eine Anzahl")]
    [InlineData(1, 5, -1, "entweder ein Enddatum oder eine Anzahl")]
    [InlineData(1, 1, null, "mindestens zwei Termine")]
    [InlineData(1, 367, null, "höchstens 366 Termine")]
    public void AnImpossibleRuleIsRefused(int interval, int? count, int? endOffset, string reason)
    {
        var rule = new SerienRegelDto(SerienRegel.Taeglich, interval, null, endOffset is int days ? Monday.AddDays(days) : null, count);

        Assert.Contains(reason, RideSeries.Validate(rule, Monday));
    }

    [Fact]
    public void TheRuleIsCheckedAsAWhole()
    {
        Assert.Contains("nicht vor dem ersten Termin", RideSeries.Validate(new SerienRegelDto(SerienRegel.Taeglich, Ende: Monday.AddDays(-1)), Monday));
        // A year of daily rides is possible, more is not, also when the series is given by its last day.
        Assert.Null(RideSeries.Validate(new SerienRegelDto(SerienRegel.Taeglich, Ende: Monday.AddDays(365)), Monday));
        Assert.Contains("höchstens 366 Termine", RideSeries.Validate(new SerienRegelDto(SerienRegel.Taeglich, Ende: Monday.AddDays(366)), Monday));
        Assert.Contains("nur bei einer wöchentlichen Serie", RideSeries.Validate(new SerienRegelDto(SerienRegel.Monatlich, Wochentage: [1], Anzahl: 3), Monday));
        Assert.Contains("1 (Montag) bis 7 (Sonntag)", RideSeries.Validate(new SerienRegelDto(SerienRegel.Woechentlich, Wochentage: [0], Anzahl: 3), Monday));
        Assert.Contains("täglich, wöchentlich oder monatlich", RideSeries.Validate(new SerienRegelDto((SerienRegel)7, Anzahl: 3), Monday));
    }

    [Fact]
    public void WeekdaysAreStoredAsAMaskAndReadBackInOrder()
    {
        Assert.Equal(1 | 4 | 64, RideSeries.ToMask([3, 1, 7, 3]));
        Assert.Equal([1, 3, 7], RideSeries.FromMask(1 | 4 | 64));
        Assert.Equal(7, RideSeries.IsoWeekday(Monday.AddDays(6)));
    }

    [Fact]
    public void AShiftedRideKeepsItsClockTimesAcrossTheChangeToSummerTime()
    {
        // The Monday before and the Monday after 28 March 2027.
        var before = new DateTime(2027, 3, 22);
        var departure = before.AddHours(8).AddMinutes(30);
        var ride = new FahrtMetaDto("Testfahrt", before, null, "Testziel", "standard", departure, departure.AddHours(2), null, "Offen", null, null, null, "Tour 1");
        var passenger = new CreateFahrtTeilnehmerDto(null, "Ada", "Testgast", null, null, false, "Abholort", "Zielort",
            departure, null, null, null, Terminzeit: departure.AddMinutes(40),
            Rueckfahrt: new CreateRueckfahrtDto("Praxis", "Abholort", departure.AddHours(3), null));

        var (meta, passengers) = RideSeries.Shift(ride, [passenger], 7);

        Assert.Equal((before.AddDays(7), new DateTime(2027, 3, 29, 8, 30, 0), new DateTime(2027, 3, 29, 10, 30, 0), "Tour 1"),
            (meta.Datum, meta.Startzeit, meta.Endzeit, meta.Tour));
        var moved = Assert.Single(passengers);
        Assert.Equal((new DateTime(2027, 3, 29, 8, 30, 0), new DateTime(2027, 3, 29, 9, 10, 0), (DateTime?)null),
            (moved.Startzeit, moved.Terminzeit, moved.Endzeit));
        Assert.Equal(new DateTime(2027, 3, 29, 11, 30, 0), moved.Rueckfahrt!.Startzeit);
    }

    [Fact]
    public void ADraftWithoutDepartureStaysWithoutDeparture()
    {
        var ride = new FahrtMetaDto("Testfahrt", Monday, null, "Testziel", "standard", default, null, null, "Gespeichert", null, null, null);

        Assert.Equal(default, RideSeries.Shift(ride, [], 7).Fahrt.Startzeit);
    }
}
