using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>When the overview of a day comes and what is in it (F12.7), without a database.</summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F12")]
public sealed class DailyOverviewTests
{
    private static readonly DateTime Day = new(2027, 5, 3);

    [Theory]
    [InlineData("07:00", "03.05. 06:59", false)]
    [InlineData("07:00", "03.05. 07:00", true)]
    // After an outage it still comes, for some hours.
    [InlineData("07:00", "03.05. 11:00", true)]
    [InlineData("07:00", "03.05. 11:01", false)]
    [InlineData("23:30", "03.05. 01:00", true)]
    [InlineData("23:30", "03.05. 04:00", false)]
    [InlineData("00:00", "03.05. 00:00", true)]
    public void ItComesFromItsTimeOn(string time, string now, bool expected)
        => Assert.Equal(expected, DailyOverview.IsDue(TimeOnly.Parse(time), Day.AddDays(-2), Moment(now)));

    [Fact]
    public void WhatIsDoneDoesNotComeAgain()
    {
        var (seven, now) = (new TimeOnly(7, 0), Day.AddHours(8));

        Assert.False(DailyOverview.IsDue(seven, Day.AddHours(7), now));
        // Chosen at half past seven, so it starts tomorrow.
        Assert.False(DailyOverview.IsDue(seven, Day.AddHours(7.5), now));
        Assert.True(DailyOverview.IsDue(seven, Day.AddHours(7.5), now.AddDays(1)));
        Assert.True(DailyOverview.IsDue(seven, null, now));
    }

    [Theory]
    [InlineData("00:00", "Montag, 03.05.2027")]
    [InlineData("11:55", "Montag, 03.05.2027")]
    [InlineData("12:00", "Dienstag, 04.05.2027")]
    [InlineData("23:55", "Dienstag, 04.05.2027")]
    public void FromNoonOnItIsAboutTheNextDay(string time, string expected)
        => Assert.Equal(expected, DailyOverview.NameOf(DailyOverview.DayOf(Day + TimeOnly.Parse(time).ToTimeSpan())));

    // On one of these days an hour is missing, on the other one it comes twice. As the worker, it looks again and again.
    [Theory]
    [InlineData(2027, 3, 27)]
    [InlineData(2027, 10, 30)]
    public void ItComesOnceADayAlsoWhenTheClocksChange(int year, int month, int day)
    {
        var start = TimeZoneInfo.ConvertTimeToUtc(new DateTime(year, month, day), RideTimes.Berlin);
        for (var minutes = 0; minutes < 24 * 60; minutes += 5)
        {
            var time = TimeOnly.MinValue.AddMinutes(minutes);
            DateTime? doneUntil = RideTimes.ToLocal(start.AddSeconds(-1));
            var days = new List<DateTime>();
            for (var now = start; RideTimes.ToLocal(now) < new DateTime(year, month, day).AddDays(3); now = now.AddMinutes(5))
            {
                if (!DailyOverview.IsDue(time, doneUntil, RideTimes.ToLocal(now)))
                    continue;
                doneUntil = DailyOverview.LastMoment(time, RideTimes.ToLocal(now));
                days.Add(doneUntil.Value.Date);
            }

            Assert.Equal([start.AddHours(12).Date, start.AddHours(36).Date, start.AddHours(60).Date], days);
        }
    }

    [Fact]
    public void TheDriverSeesWhenWithWhatAndHowMany()
    {
        Assert.Null(DailyOverview.OwnRides([]));
        Assert.Equal("""
            ▸ Deine Fahrten: 4
            09:00 bis 11:00 Uhr: Testbus (T-1), 3 Fahrgäste
            12:30 Uhr: Testbus (T-1), 1 Fahrgast
            14:00 Uhr: Testbus (T-1)
            Vermietung vom 02.05.2027, 08:00 Uhr, bis 03.05.2027, 18:00 Uhr: Testbus (T-1)
            """.ReplaceLineEndings("\n"), DailyOverview.OwnRides(
            [
                Ride(9, passengers: 3, end: 11), Ride(12.5, passengers: 1),
                // Older rides can have an end before their start.
                Ride(14, end: 13), Ride(-16, end: 18, isRental: true)
            ]));
    }

    [Fact]
    public void TheDispositionSeesWhereADriverIsMissing()
    {
        Assert.Empty(DailyOverview.Initiative([], 0));
        // The guest drives a rental, so nobody is missing there.
        Assert.Equal(
            [
                "▸ Fahrten der Initiative: 3, davon 1 ohne Fahrer\n09:00 Uhr: Testbus (T-1), 2 Fahrgäste\n10:00 Uhr: Testbus (T-1), 2 Fahrgäste, Fahrer fehlt\nVermietung am 03.05.2027 von 12:00 bis 18:00 Uhr: Testbus (T-1)",
                "▸ Mietanfragen\n2 Anfragen warten auf eine Antwort."
            ],
            DailyOverview.Initiative([Ride(9, 2), Ride(10, 2, hasDriver: false), Ride(12, end: 18, isRental: true, hasDriver: false)], 2));
        Assert.Equal(["▸ Fahrten der Initiative: 1\n09:00 Uhr: Testbus (T-1), 2 Fahrgäste"], DailyOverview.Initiative([Ride(9, 2)], 0));
        Assert.Equal(["▸ Mietanfragen\n1 Anfrage wartet auf eine Antwort."], DailyOverview.Initiative([], 1));
    }

    [Fact]
    public void TheAdministrationSeesNumbers()
    {
        Assert.Null(DailyOverview.AllInitiatives([("Leer", [], 0)]));
        Assert.Equal("▸ Alle Initiativen\nNord: 2 Fahrten, davon 1 ohne Fahrer, 1 offene Mietanfrage\nOst: 1 Fahrt\nSüd: 3 offene Mietanfragen",
            DailyOverview.AllInitiatives([("Leer", [], 0), ("Nord", [Ride(9), Ride(10, hasDriver: false)], 1), ("Ost", [Ride(9)], 0), ("Süd", [], 3)]));
    }

    private static DateTime Moment(string text) => DateTime.ParseExact(text, "dd.MM. HH:mm", null).AddYears(Day.Year - DateTime.Today.Year);

    private static OverviewRide Ride(double start, int passengers = 0, double? end = null, bool isRental = false, bool hasDriver = true)
    {
        DateTime? stated = end is { } hours ? Day.AddHours(hours) : null;
        return new OverviewRide(new RideFacts(1, 1, RidePhase.Planned, "Zugewiesen", 7, Day.AddHours(start).Date, Day.AddHours(start), stated, stated ?? Day.AddHours(start + 1),
            "Wohnung von Anna", isRental ? "Vermietung" : "standard", isRental, 1), "Testbus (T-1)", passengers, hasDriver);
    }
}
