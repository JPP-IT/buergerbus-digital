using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

// Plausibility of departure, pickup, appointment, drop-off and the way back of every passenger.
[Trait("Anforderung", "F08")]
public sealed class RideTimeValidationTests
{
    private const int UsualDuration = 60;
    private static readonly DateTime Departure = new(2030, 7, 17, 8, 30, 0);
    private readonly RideTimeValidationService validation = new();

    [Fact]
    public void ARideNeedsNoEnd()
    {
        Assert.Null(Validate(Ride(end: null), [Passenger(pickup: Departure.AddMinutes(15), appointment: Departure.AddMinutes(60))]));
    }

    [Fact]
    public void ARideStillNeedsItsDeparture()
    {
        Assert.Equal("Abfahrtszeit ist erforderlich.", Validate(Ride(end: null) with { Startzeit = default }, []));
        Assert.Null(Validate(Ride(end: null) with { Startzeit = default }, [], isDraft: true));
    }

    [Fact]
    public void APickupBeforeTheDepartureIsRejected()
    {
        Assert.Contains("Abholzeit", Validate(Ride(end: null), [Passenger(pickup: Departure.AddMinutes(-5))]));
    }

    [Fact]
    public void TheAppointmentFollowsThePickupAndTheDepartureAndLiesWithinAStatedEnd()
    {
        Assert.Contains("nach der Abholzeit", Validate(Ride(end: null),
            [Passenger(pickup: Departure.AddMinutes(30), appointment: Departure.AddMinutes(30))]));
        Assert.Contains("vor der Abfahrt", Validate(Ride(end: null),
            [Passenger(pickup: null, appointment: Departure.AddMinutes(-10))]));
        Assert.Contains("nach dem Ende der Fahrt", Validate(Ride(end: Departure.AddMinutes(45)),
            [Passenger(pickup: Departure, appointment: Departure.AddMinutes(50))]));
    }

    [Fact]
    public void TheDropOffIsAtTheAppointmentAtTheLatest()
    {
        Assert.Null(Validate(Ride(end: null),
            [Passenger(pickup: Departure, appointment: Departure.AddMinutes(40), dropOff: Departure.AddMinutes(40))]));
        Assert.Contains("nach der Termin- bzw. Ankunftszeit", Validate(Ride(end: null),
            [Passenger(pickup: Departure, appointment: Departure.AddMinutes(40), dropOff: Departure.AddMinutes(45))]));
    }

    [Fact]
    public void WithoutAnEndLaterTimesExtendTheRideInsteadOfBeingRejected()
    {
        Assert.Null(Validate(Ride(end: null), [Passenger(pickup: Departure.AddHours(2), dropOff: Departure.AddHours(3))]));
        Assert.Contains("nach dem Ende der Fahrt", Validate(Ride(end: Departure.AddHours(1)),
            [Passenger(pickup: Departure.AddHours(2))]));
    }

    // Version 1.1.0 saved this: it set the end to one hour after the first pickup.
    [Fact]
    public void APickupAtTheEndOfTheRideNamesTheEndAndNotADropOffNobodyEntered()
    {
        Assert.Equal("Die Abholzeit von Ada Muster ist zugleich das Ende der Fahrt. Bitte die Endzeit anpassen oder leer lassen.",
            Validate(Ride(end: Departure.AddHours(1)), [Passenger(pickup: Departure.AddHours(1))]));
        Assert.Null(Validate(Ride(end: null), [Passenger(pickup: Departure.AddHours(1))]));
        Assert.Contains("nach dem Einstieg", Validate(Ride(end: Departure.AddHours(1)),
            [Passenger(pickup: Departure.AddMinutes(30), dropOff: Departure.AddMinutes(30))]));
    }

    [Fact]
    public void AWayBackHasItsOwnPickupAfterTheArrival()
    {
        var there = Passenger(pickup: Departure.AddMinutes(10), appointment: Departure.AddMinutes(45));

        Assert.Null(Validate(Ride(end: null), [there with { Rueckfahrt = WayBack(Departure.AddHours(3), Departure.AddHours(3).AddMinutes(30)) }]));
        Assert.Null(Validate(Ride(end: null), [there with { Rueckfahrt = WayBack(Departure.AddMinutes(45), null) }]));
        Assert.Contains("nach der Ankunft der Hinfahrt", Validate(Ride(end: null),
            [there with { Rueckfahrt = WayBack(Departure.AddMinutes(40), null) }]));
        Assert.Contains("nach der Ankunft der Hinfahrt", Validate(Ride(end: null),
            [Passenger(pickup: Departure.AddMinutes(10)) with { Rueckfahrt = WayBack(Departure.AddMinutes(10), null) }]));
    }

    [Fact]
    public void TheArrivalOfTheWayBackFollowsItsPickup()
    {
        Assert.Contains("Ankunft der Rückfahrt", Validate(Ride(end: null),
            [Passenger(pickup: Departure) with { Rueckfahrt = WayBack(Departure.AddHours(2), Departure.AddHours(2)) }]));
    }

    [Fact]
    public void APublishedWayBackNeedsAPickupTimeADraftDoesNot()
    {
        var passenger = Passenger(pickup: Departure) with { Rueckfahrt = WayBack(null, null) };

        Assert.Contains("fehlt die Abholzeit", Validate(Ride(end: null), [passenger]));
        Assert.Null(Validate(Ride(end: null), [passenger], isDraft: true));
    }

    [Fact]
    public void AWayBackAfterAStatedEndIsRejected()
    {
        var passenger = Passenger(pickup: Departure) with { Rueckfahrt = WayBack(Departure.AddHours(3), null) };

        Assert.Contains("Rückfahrt", Validate(Ride(end: Departure.AddHours(2)), [passenger]));
        Assert.Contains("Rückfahrt", Validate(Ride(end: Departure.AddHours(3)), [passenger]));
        Assert.Null(Validate(Ride(end: Departure.AddHours(4)), [passenger]));
    }

    [Fact]
    public void ARideMayRunPastMidnightButNotIntoTheDayAfterNext()
    {
        var lateDeparture = new DateTime(2030, 12, 31, 23, 30, 0);
        var ride = Ride(end: null) with { Datum = lateDeparture.Date, Startzeit = lateDeparture };

        Assert.Null(Validate(ride, [Passenger(pickup: lateDeparture.AddMinutes(15), appointment: lateDeparture.AddMinutes(50))
            with { Rueckfahrt = WayBack(lateDeparture.AddHours(2), null) }]));
        Assert.Contains("außerhalb des zulässigen Fahrtdatums", Validate(ride,
            [Passenger(pickup: lateDeparture.AddMinutes(15), appointment: lateDeparture.Date.AddDays(2).AddMinutes(10))]));
    }

    [Fact]
    public void AClockTimeSkippedInSpringIsRejected()
    {
        var departure = new DateTime(2027, 3, 28, 1, 30, 0);
        var ride = Ride(end: null) with { Datum = departure.Date, Startzeit = departure };

        Assert.Null(Validate(ride, [Passenger(pickup: departure.AddMinutes(20), dropOff: new DateTime(2027, 3, 28, 3, 10, 0))]));
        Assert.Equal("Die Uhrzeit 02:15 gibt es am 28.03.2027 wegen der Umstellung auf Sommerzeit nicht.",
            Validate(ride, [Passenger(pickup: new DateTime(2027, 3, 28, 2, 15, 0))]));
    }

    [Fact]
    public void ARentalKeepsItsOwnRules()
    {
        var rental = Ride(end: null) with { Fahrttyp = "Vermietung", DatumBis = Departure.Date.AddDays(3) };

        Assert.Null(validation.Validate(rental, [], isDraft: false, isRental: true, UsualDuration));
    }

    private string? Validate(FahrtMetaDto ride, List<CreateFahrtTeilnehmerDto> participants, bool isDraft = false)
        => validation.Validate(ride, participants, isDraft, isRental: false, UsualDuration);

    private static FahrtMetaDto Ride(DateTime? end)
        => new("Fahrt", Departure.Date, null, "Praxis", "standard", Departure, end, null, "Offen", null, null, null);

    private static CreateFahrtTeilnehmerDto Passenger(DateTime? pickup, DateTime? appointment = null, DateTime? dropOff = null)
        => new(null, "Ada", "Muster", null, null, false, "Haus", "Praxis", pickup, dropOff, null, null, Terminzeit: appointment);

    private static CreateRueckfahrtDto WayBack(DateTime? pickup, DateTime? arrival)
        => new("Praxis", "Haus", pickup, arrival);
}
