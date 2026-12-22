using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Mietanfragen")]
[Trait("Anforderung", "F16")]
public sealed class RentalRequestRulesTests
{
    private static readonly DateTime Now = new(2027, 1, 4, 12, 0, 0);

    private static readonly CreateMietanfrageRequest Valid = new(
        1, At(12, 9), At(12, 17), "Vereinsausflug", 8, "Testverein", "Erika Beispiel", "0170 0000000", "Bitte mit Kindersitz.");

    [Fact]
    public void ACompleteRequestIsAccepted()
    {
        Assert.Null(RentalRequestRules.Validate(Valid, Now));
        Assert.Null(RentalRequestRules.Validate(Valid with { Ansprechperson = null, Bemerkung = " " }, Now));
    }

    public static TheoryData<string, CreateMietanfrageRequest> Refused => new()
    {
        { "von wann bis wann", Valid with { Von = default } },
        { "von wann bis wann", Valid with { Bis = default } },
        { "nach dem Beginn", Valid with { Bis = Valid.Von } },
        { "nach dem Beginn", Valid with { Bis = Valid.Von.AddDays(-1) } },
        { "in der Zukunft", Valid with { Von = Now } },
        { "zwei Jahre", Valid with { Bis = Now.AddYears(2).AddMinutes(1) } },
        { "zwei Jahre", Valid with { Von = new DateTime(9999, 12, 31), Bis = DateTime.MaxValue } },
        // The clocks are put forward on 28 March 2027.
        { "Umstellung auf Sommerzeit", Valid with { Von = new DateTime(2027, 3, 28, 2, 30, 0), Bis = new DateTime(2027, 3, 28, 9, 0, 0) } },
        { "zwischen 1 und 100", Valid with { Personenzahl = 0 } },
        { "zwischen 1 und 100", Valid with { Personenzahl = 101 } },
        { "wofür", Valid with { Zweck = "  " } },
        { "Der Zweck darf höchstens 200", Valid with { Zweck = new string('x', 201) } },
        { "Namen des Vereins", Valid with { Mieter = null } },
        { "Der Name darf höchstens 100", Valid with { Mieter = new string('x', 101) } },
        { "verantwortlichen Person darf höchstens 100", Valid with { Ansprechperson = new string('x', 101) } },
        { "Telefonnummer für Rückfragen", Valid with { Telefon = "" } },
        { "gültige Telefonnummer", Valid with { Telefon = "unbekannt" } },
        { "Die Telefonnummer darf höchstens 50", Valid with { Telefon = new string('1', 51) } },
        { "Die Bemerkung darf höchstens 1000", Valid with { Bemerkung = new string('x', 1001) } }
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void WhatIsMissingOrWrongIsSaid(string expected, CreateMietanfrageRequest request)
        => Assert.Contains(expected, RentalRequestRules.Validate(request, Now));

    [Fact]
    public void TheDispositionMayDecideWhileThePeriodIsRunning()
    {
        // A guest has to ask before it starts.
        Assert.Null(RentalRequestRules.ValidatePeriod(Now.AddHours(-1), Now.AddHours(1), Now));
        Assert.Contains("schon vorbei", RentalRequestRules.ValidatePeriod(Now.AddHours(-2), Now, Now));
    }

    [Fact]
    public void ARentalUntilMidnightDoesNotTouchTheNextDay()
    {
        Assert.Equal(At(12), RentalRequestRules.LastDay(At(12, 17)));
        Assert.Equal(At(12), RentalRequestRules.LastDay(At(13)));
        Assert.Equal(At(13), RentalRequestRules.LastDay(At(13, 1)));
    }

    [Fact]
    public void TheTimesTheVehicleIsTakenAreNamed()
    {
        Assert.Equal("Das Fahrzeug ist in dieser Zeit schon belegt: am 12.01.2027 von 08:00 bis 09:00 Uhr. Bitte wähle eine andere Zeit oder ein anderes Fahrzeug.",
            RentalRequestRules.TakenError([(At(12, 8), At(12, 9))]));
        // The rides of a tour have the same times.
        Assert.Contains("belegt: am 12.01.2027 von 08:00 bis 09:00 Uhr; vom 14.01.2027, 22:00 Uhr, bis 15.01.2027, 01:00 Uhr. Bitte",
            RentalRequestRules.TakenError([(At(12, 8), At(12, 9)), (At(12, 8), At(12, 9)), (At(14, 22), At(15, 1))]));
        Assert.Contains("am 14.01.2027 von 08:00 bis 09:00 Uhr und zu weiteren Zeiten. Bitte",
            RentalRequestRules.TakenError(Enumerable.Range(12, 4).Select(day => (At(day, 8), At(day, 9)))));
    }

    [Fact]
    public void TheRentalKeepsWhatIsNeededForHandingOver()
    {
        var request = new Mietanfrage { Zweck = "Vereinsausflug", Personenzahl = 8, Mieter = "Testverein", Ansprechperson = "Erika Beispiel", Telefon = "0170 0000000", Bemerkung = "Bitte mit Kindersitz." };

        Assert.Equal("Zweck: Vereinsausflug\nPersonen: 8\nVerantwortlich: Erika Beispiel\nTelefon: 0170 0000000\nBitte mit Kindersitz.", RentalRequestRules.RideRemark(request));

        request.Ansprechperson = request.Bemerkung = null;
        Assert.Equal("Zweck: Vereinsausflug\nPersonen: 8\nTelefon: 0170 0000000", RentalRequestRules.RideRemark(request));
    }

    private static DateTime At(int day, int hour = 0) => new(2027, 1, day, hour, 0, 0);
}
