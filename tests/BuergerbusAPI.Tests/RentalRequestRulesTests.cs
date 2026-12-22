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
    public void ADayIsTakenAsAWhole()
    {
        // One hour on the 13th, and a night from the 14th to the 15th.
        (DateTime, DateTime)[] occupancy = [(At(13, 8), At(13, 9)), (At(14, 22), At(15, 1))];

        Assert.Equal([At(13)], TakenDays(At(13, 14), At(13, 18)));
        Assert.Equal([At(13), At(14), At(15)], TakenDays(At(12, 9), At(16, 9)));
        Assert.Empty(TakenDays(At(12, 9), At(12, 17)));
        // Until midnight is not yet the next day.
        Assert.Empty(TakenDays(At(12, 9), At(13)));
        Assert.Empty(TakenDays(At(16), At(17)));

        List<DateTime> TakenDays(DateTime from, DateTime to) => RentalRequestRules.TakenDays(from, to, occupancy);
    }

    [Fact]
    public void OccupancyUntilMidnightLeavesTheNextDayFree()
        => Assert.Empty(RentalRequestRules.TakenDays(At(13, 9), At(13, 17), [(At(12), At(13)), (At(14), At(15))]));

    [Theory]
    [InlineData(1, "am 12.01.2027 schon")]
    [InlineData(2, "am 12.01.2027 und am 13.01.2027 schon")]
    [InlineData(3, "am 12.01.2027, 13.01.2027 und am 14.01.2027 schon")]
    [InlineData(5, "am 12.01.2027, 13.01.2027, 14.01.2027 und an weiteren Tagen schon")]
    public void TheTakenDaysAreNamed(int count, string expected)
        => Assert.Contains(expected, RentalRequestRules.TakenDaysError([.. Enumerable.Range(12, count).Select(day => At(day))]));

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
