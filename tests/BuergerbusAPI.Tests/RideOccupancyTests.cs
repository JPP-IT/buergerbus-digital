using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Fahrten")]
[Trait("Anforderung", "F05")]
public sealed class RideOccupancyTests
{
    private static readonly DateTime Start = new(2030, 7, 17, 9, 0, 0);
    private static readonly DateTime End = Start.AddHours(1);

    [Fact]
    public void SeatsCanBeReusedAtTheExactTimeOfAlighting()
    {
        var switchTime = Start.AddMinutes(20);
        var lastBoarding = Start.AddMinutes(30);
        var secondAlighting = Start.AddMinutes(40);

        var occupancy = RideOccupancyService.Calculate(Start, End, 2,
        [
            new(Start, switchTime, true),
            new(switchTime, secondAlighting, false),
            new(lastBoarding, End, false)
        ]);

        Assert.Equal(2, occupancy.Kapazitaet);
        Assert.Equal(2, occupancy.MaximaleBelegung);
        Assert.Equal(
            [(Start, switchTime, 2, 0), (switchTime, lastBoarding, 1, 1),
                (lastBoarding, secondAlighting, 2, 0), (secondAlighting, End, 1, 1)],
            occupancy.Abschnitte.Select(section => (section.Startzeit, section.Endzeit, section.Belegt, section.Frei)));
    }

    [Fact]
    public void MissingTimesDefaultToRideBoundariesAndCompanionUsesOneSeat()
    {
        var switchTime = Start.AddMinutes(30);

        var occupancy = RideOccupancyService.Calculate(Start, End, 3,
        [
            new(null, switchTime, true),
            new(switchTime, null, false),
            new(null, null, false)
        ]);

        Assert.Equal(3, occupancy.MaximaleBelegung);
        Assert.Equal(
            [(Start, switchTime, 3, 0), (switchTime, End, 2, 1)],
            occupancy.Abschnitte.Select(section => (section.Startzeit, section.Endzeit, section.Belegt, section.Frei)));
    }

    [Fact]
    public void EmptyIntervalsRetainAllFreeSeats()
    {
        var boarding = Start.AddMinutes(15);
        var alighting = Start.AddMinutes(30);

        var occupancy = RideOccupancyService.Calculate(Start, End, 3,
            [new(boarding, alighting, false)]);

        Assert.Equal(
            [(Start, boarding, 0, 3), (boarding, alighting, 1, 2), (alighting, End, 0, 3)],
            occupancy.Abschnitte.Select(section => (section.Startzeit, section.Endzeit, section.Belegt, section.Frei)));
    }

    [Fact]
    public void MobilityAidIsNotAnAdditionalSeat()
    {
        var ride = new Fahrten
        {
            Datum = Start.Date,
            Startzeit = Start,
            Endzeit = End,
            Fahrttyp = "standard",
            Status = "Offen",
            Teilnehmer =
            [
                new FahrtTeilnehmer
                {
                    Hilfsmittel = "Rollstuhl",
                    Teilstrecken = [new Teilstrecke { Abholadresse = "Abholort", Zieladresse = "Zielort" }]
                }
            ]
        };

        var occupancy = RideOccupancyService.ForRide(ride, 2, 60);

        Assert.NotNull(occupancy);
        Assert.Equal(1, occupancy.MaximaleBelegung);
        var section = Assert.Single(occupancy.Abschnitte);
        Assert.Equal(1, section.Belegt);
        Assert.Equal(1, section.Frei);
    }

    // A draft can have a way back without any time yet. It takes a seat once it has one.
    [Theory]
    [InlineData(null, null, 1)]
    [InlineData(45, null, 2)]
    [InlineData(null, 50, 2)]
    public void AWayBackWithoutAnyTimeTakesNoSeatYet(int? pickupMinutes, int? arrivalMinutes, int expected)
    {
        var change = Start.AddMinutes(30);
        Teilstrecke Leg(DateTime? pickup, DateTime? dropOff, TeilstreckenArt art = TeilstreckenArt.Hinfahrt)
            => new() { Abholadresse = "Abholort", Zieladresse = "Zielort", Startzeit = pickup, Endzeit = dropOff, Art = art };
        DateTime? At(int? minutes) => minutes.HasValue ? Start.AddMinutes(minutes.Value) : null;
        var ride = new Fahrten
        {
            Datum = Start.Date, Startzeit = Start, Endzeit = End, Fahrttyp = "standard", Status = "Gespeichert",
            Teilnehmer =
            [
                new() { Teilstrecken = [Leg(Start, change), Leg(At(pickupMinutes), At(arrivalMinutes), TeilstreckenArt.Rueckfahrt)] },
                new() { Teilstrecken = [Leg(change, null)] }
            ]
        };

        Assert.Equal(expected, RideOccupancyService.ForRide(ride, 1, 60)!.MaximaleBelegung);
    }

    [Fact]
    public void PeakCanExceedCapacityWhenIntervalsOverlap()
    {
        var occupancy = RideOccupancyService.Calculate(Start, End, 2,
        [
            new(Start, Start.AddMinutes(40), true),
            new(Start.AddMinutes(20), End, false)
        ]);

        Assert.Equal(3, occupancy.MaximaleBelegung);
    }

    [Theory]
    [InlineData(-1, 15)]
    [InlineData(15, 61)]
    [InlineData(15, 14)]
    [InlineData(15, 15)]
    [InlineData(60, null)]
    [InlineData(null, 0)]
    public void ContradictoryOrOutOfRangeTimesAreRejected(int? boardingMinutes, int? alightingMinutes)
    {
        DateTime? boarding = boardingMinutes.HasValue ? Start.AddMinutes(boardingMinutes.Value) : null;
        DateTime? alighting = alightingMinutes.HasValue ? Start.AddMinutes(alightingMinutes.Value) : null;

        Assert.Throws<ArgumentException>(() =>
            RideOccupancyService.Calculate(Start, End, 4, [new(boarding, alighting, false)]));
    }
}
