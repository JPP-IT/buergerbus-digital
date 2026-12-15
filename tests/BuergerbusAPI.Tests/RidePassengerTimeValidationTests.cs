using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

// A passenger who is added or changed without the rest of the ride is checked with the rules of the whole ride.
[Trait("Bereich", "Fahrten")]
[Trait("Anforderung", "F07")]
public sealed class RidePassengerTimeValidationTests
{
    private const int UsualDuration = 60;
    private static readonly DateTime Departure = new(2030, 7, 17, 8, 30, 0);
    private readonly RideTimeValidationService validation = new();

    [Fact]
    public void APassengerStaysWithinAStatedEnd()
    {
        var ride = Ride(end: Departure.AddHours(2));

        Assert.Null(Validate(ride, Passenger(pickup: Departure.AddMinutes(15), dropOff: Departure.AddHours(2))));
        Assert.Equal("Die Abholzeit von Ada Muster darf nicht vor der Abfahrt liegen.", Validate(ride, Passenger(pickup: Departure.AddMinutes(-1))));
        Assert.Equal("Die Abholzeit von Ada Muster liegt nach dem Ende der Fahrt.", Validate(ride, Passenger(pickup: Departure.AddHours(3))));
        Assert.Equal("Die Termin- bzw. Ankunftszeit von Ada Muster liegt nach dem Ende der Fahrt.",
            Validate(ride, Passenger(pickup: Departure.AddMinutes(15), appointment: Departure.AddHours(3))));
    }

    // Without a stated end the ride lasts as long as its passengers need, but not into the day after next.
    [Fact]
    public void WithoutAnEndTheOthersDoNotLimitTheChangedPassenger()
    {
        var ride = Ride(end: null);
        var others = new[] { new RideLegTimes(Departure, null, Departure.AddMinutes(30)) };

        Assert.Null(validation.ValidatePassenger(ride, Passenger(pickup: Departure.AddHours(5)), others, isDraft: false, UsualDuration));
        Assert.Equal("Die Zeiten von Ada Muster liegen außerhalb des zulässigen Fahrtdatums.",
            validation.ValidatePassenger(ride, Passenger(pickup: Departure.Date.AddDays(2)), others, isDraft: false, UsualDuration));
    }

    [Fact]
    public void TheWayBackIsCheckedToo()
    {
        var ride = Ride(end: null);
        var passenger = Passenger(pickup: Departure.AddMinutes(15), appointment: Departure.AddHours(1));

        Assert.Null(Validate(ride, passenger with { Rueckfahrt = WayBack(Departure.AddHours(3), Departure.AddHours(4)) }));
        Assert.Equal("Die Rückfahrt von Ada Muster muss nach der Ankunft der Hinfahrt beginnen.",
            Validate(ride, passenger with { Rueckfahrt = WayBack(Departure.AddMinutes(30), null) }));
        Assert.Equal("Für die Rückfahrt von Ada Muster fehlt die Abholzeit.", Validate(ride, passenger with { Rueckfahrt = WayBack(null, null) }));
        Assert.Null(validation.ValidatePassenger(ride, passenger with { Rueckfahrt = WayBack(null, null) }, [], isDraft: true, UsualDuration));
    }

    [Fact]
    public void AClockTimeSkippedInSpringIsRejected()
    {
        var departure = new DateTime(2027, 3, 28, 1, 30, 0);
        var ride = Ride(end: null) with { Datum = departure.Date, Startzeit = departure };

        Assert.Equal("Die Uhrzeit 02:15 gibt es am 28.03.2027 wegen der Umstellung auf Sommerzeit nicht.",
            Validate(ride, Passenger(pickup: new DateTime(2027, 3, 28, 2, 15, 0))));
    }

    [Fact]
    public void APassengerWithoutANameIsNamedInTheMessage()
        => Assert.Equal("Die Abholzeit von einem Fahrgast ohne Namen liegt nach dem Ende der Fahrt.",
            Validate(Ride(end: Departure.AddHours(1)), Passenger(pickup: Departure.AddHours(2)) with { Vorname = " ", Nachname = "" }));

    private string? Validate(FahrtMetaDto ride, CreateFahrtTeilnehmerDto passenger)
        => validation.ValidatePassenger(ride, passenger, [], isDraft: false, UsualDuration);

    private static FahrtMetaDto Ride(DateTime? end)
        => new("Fahrt", Departure.Date, null, "Praxis", "standard", Departure, end, null, "Offen", null, null, null);

    private static CreateFahrtTeilnehmerDto Passenger(DateTime? pickup, DateTime? appointment = null, DateTime? dropOff = null)
        => new(null, "Ada", "Muster", null, null, false, "Haus", "Praxis", pickup, dropOff, null, null, Terminzeit: appointment);

    private static CreateRueckfahrtDto WayBack(DateTime? pickup, DateTime? arrival)
        => new("Praxis", "Haus", pickup, arrival);
}
