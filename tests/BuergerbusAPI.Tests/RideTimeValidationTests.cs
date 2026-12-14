using System.Globalization;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Fahrten")]
[Trait("Anforderung", "F07")]
public sealed class RideTimeValidationTests
{
    private const string Day = "2027-03-10";

    // Times are written as they are read: the day only where it is not the day of the ride.
    [Theory]
    [InlineData("09:00", "11:00", null)]
    [InlineData("23:00", "2027-03-11T01:00", null)]
    [InlineData("09:00", "2027-03-11T23:59", null)]
    [InlineData("09:00", "2027-03-12T00:00", "Die Endzeit liegt außerhalb des zulässigen Fahrtdatums.")]
    [InlineData("09:00", null, "Endzeit ist erforderlich.")]
    [InlineData("09:00", "09:00", "Die Endzeit muss nach der Startzeit liegen.")]
    [InlineData("09:00", "08:59", "Die Endzeit muss nach der Startzeit liegen.")]
    [InlineData(null, "11:00", "Startzeit ist erforderlich.")]
    [InlineData("2027-03-09T23:00", "11:00", "Die Startzeit muss am Fahrtdatum liegen.")]
    [InlineData("2027-03-11T09:00", "2027-03-11T11:00", "Die Startzeit muss am Fahrtdatum liegen.")]
    public void ARideStartsOnItsDayAndEndsByTheNext(string? start, string? end, string? expected)
        => Assert.Equal(expected, Validate(Ride(start, end)));

    [Fact]
    public void ARideNeedsADate()
        => Assert.Equal("Fahrtdatum ist erforderlich.", Validate(Ride("09:00", "11:00") with { Datum = default }));

    [Theory]
    [InlineData("2027-03-10T00:00", null)]
    [InlineData("2027-03-11T00:00", null)]
    [InlineData("2027-03-09T00:00", "Das Enddatum darf nicht vor dem Fahrtdatum liegen.")]
    public void TheLastDayIsNotBeforeTheFirst(string lastDay, string? expected)
        => Assert.Equal(expected, Validate(Ride("09:00", "11:00") with { DatumBis = Parse(lastDay) }));

    // A draft may be incomplete, but not wrong.
    [Theory]
    [InlineData(null, null, null)]
    [InlineData("09:00", null, null)]
    [InlineData("09:00", "09:00", "Die Endzeit muss nach der Startzeit liegen.")]
    [InlineData("2027-03-11T09:00", null, "Die Startzeit muss am Fahrtdatum liegen.")]
    public void ADraftMayLackTimes(string? start, string? end, string? expected)
        => Assert.Equal(expected, Validate(Ride(start, end), isDraft: true));

    // A rental can take several days.
    [Theory]
    [InlineData("09:00", "2027-03-14T18:00", null)]
    [InlineData("2027-03-11T09:00", "2027-03-14T18:00", null)]
    [InlineData("09:00", null, "Endzeit ist erforderlich.")]
    [InlineData("09:00", "08:00", "Die Endzeit muss nach der Startzeit liegen.")]
    public void ARentalMayTakeSeveralDays(string start, string? end, string? expected)
        => Assert.Equal(expected, Validate(Ride(start, end), isRental: true));

    [Theory]
    [InlineData(null, null, null)]
    // Exactly at the start and at the end of the ride.
    [InlineData("22:00", "2027-03-11T01:00", null)]
    [InlineData("22:00", "22:00", "Die Ausstiegszeit von Anna Test muss nach dem Einstieg liegen.")]
    [InlineData(null, "22:00", "Die Ausstiegszeit von Anna Test muss nach dem Einstieg liegen.")]
    [InlineData("2027-03-11T01:00", null, "Die Ausstiegszeit von Anna Test muss nach dem Einstieg liegen.")]
    // After midnight, on the next day.
    [InlineData("23:50", "2027-03-11T00:10", null)]
    [InlineData("21:59", null, "Die Abholzeit von Anna Test darf nicht vor Beginn der Fahrt liegen.")]
    // After midnight, but with the day of the ride.
    [InlineData("00:10", null, "Die Abholzeit von Anna Test darf nicht vor Beginn der Fahrt liegen.")]
    [InlineData("2027-03-11T01:01", null, "Die Abholzeit von Anna Test liegt nach dem Ende der Fahrt.")]
    [InlineData("23:00", "22:59", "Die Teilstrecken-Endzeit von Anna Test darf nicht vor der Abholzeit liegen.")]
    [InlineData(null, "21:59", "Die Teilstreckenzeit von Anna Test liegt vor Beginn der Fahrt.")]
    [InlineData(null, "2027-03-11T01:01", "Die Teilstrecken-Endzeit von Anna Test liegt nach dem Ende der Fahrt.")]
    public void PassengersTravelWithinTheRide(string? pickup, string? arrival, string? expected)
        => Assert.Equal(expected, Validate(Ride("22:00", "2027-03-11T01:00"), Passenger("Anna", pickup, arrival)));

    // The usual duration of a ride is one hour here.
    [Fact]
    public void ADraftWithoutAnEndTakesAsLongAsUsual()
    {
        var ride = Ride("09:00", null);

        Assert.Null(Validate(ride, isDraft: true, passengers: [Passenger("Anna", "09:59", null)]));
        Assert.Equal("Die Abholzeit von Anna Test liegt nach dem Ende der Fahrt.", Validate(ride, isDraft: true, passengers: [Passenger("Anna", "10:01", null)]));
        Assert.Equal("Die Abholzeit von Anna Test darf nicht vor Beginn der Fahrt liegen.", Validate(ride, isDraft: true, passengers: [Passenger("Anna", "08:59", null)]));
    }

    // An old ride can be without a usable end. Its passengers can still be changed.
    [Fact]
    public void WithoutAnyEndOnlyTheStartLimitsOnePassenger()
    {
        var start = Parse("09:00")!.Value;

        Assert.Null(new RideTimeValidationService().ValidateParticipant(start, null, Passenger("Anna", "2027-03-12T09:00", null)));
        Assert.NotNull(new RideTimeValidationService().ValidateParticipant(start, null, Passenger("Anna", "08:59", null)));
    }

    [Fact]
    public void TheMessageNamesTheFirstPassengerWithAWrongTime()
    {
        var ride = Ride("09:00", "11:00");

        Assert.Equal("Die Abholzeit von Bert Test liegt nach dem Ende der Fahrt.",
            Validate(ride, Passenger("Anna", "09:00", null), Passenger("Bert", "12:00", null), Passenger("Cora", "08:00", null)));
        Assert.Equal("Die Abholzeit von einem Fahrgast ohne Namen liegt nach dem Ende der Fahrt.", Validate(ride, Passenger(" ", "12:00", null) with { Nachname = "" }));
    }

    private static string? Validate(FahrtMetaDto ride, params CreateFahrtTeilnehmerDto[] passengers)
        => Validate(ride, isDraft: false, isRental: false, passengers);

    private static string? Validate(FahrtMetaDto ride, bool isDraft = false, bool isRental = false, params CreateFahrtTeilnehmerDto[] passengers)
        => new RideTimeValidationService().Validate(ride, passengers, isDraft, isRental, defaultDurationMinutes: 60);

    private static FahrtMetaDto Ride(string? start, string? end)
        => new("Testfahrt", Parse($"{Day}T00:00")!.Value, null, "Testziel", "standard", Parse(start) ?? default, Parse(end), null, "Offen", null, null, null);

    private static CreateFahrtTeilnehmerDto Passenger(string firstName, string? pickup, string? arrival)
        => new(null, firstName, "Test", null, null, false, "Testweg 1", "Testziel", Parse(pickup), Parse(arrival), null, null);

    private static DateTime? Parse(string? time)
        => time is null ? null : DateTime.Parse(time.Contains('T') ? time : $"{Day}T{time}", CultureInfo.InvariantCulture);
}
