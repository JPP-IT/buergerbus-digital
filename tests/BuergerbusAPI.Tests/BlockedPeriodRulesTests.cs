using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Anforderung", "F19")]
public sealed class BlockedPeriodRulesTests
{
    private static readonly DateTime Day = new(2027, 3, 1);

    private static string? Validate(DateTime from, DateTime to, string? reason = "Testwerkstatt")
        => BlockedPeriodRules.Validate(new SperrzeitRequest(from, to, reason));

    [Fact]
    public void WholeDaysHoursAndThePastAreFine()
    {
        Assert.Null(Validate(Day, Day.AddDays(1)));
        Assert.Null(Validate(Day.AddHours(8), Day.AddHours(8.5)));
        // A repair may be entered afterwards.
        Assert.Null(Validate(new DateTime(2026, 1, 5), new DateTime(2026, 1, 9)));
        Assert.Null(Validate(Day, Day.AddDays(1), $"  {new string('G', Sperrzeit.MaxGrundLength)}  "));
    }

    [Fact]
    public void ThePeriodHasToBeComplete()
    {
        Assert.Equal("Bitte gib an, von wann bis wann das Fahrzeug gesperrt ist.", Validate(default, Day));
        Assert.Equal("Bitte gib an, von wann bis wann das Fahrzeug gesperrt ist.", Validate(Day, default));
        Assert.Equal("Das Ende muss nach dem Beginn liegen.", Validate(Day, Day));
        Assert.Equal("Das Ende muss nach dem Beginn liegen.", Validate(Day.AddHours(9), Day.AddHours(8)));
    }

    [Fact]
    public void MistypedYearsAndTimesThatDoNotExistAreRefused()
    {
        Assert.Equal("Das Datum im Feld „Beginn“ muss zwischen 2020 und 2100 liegen.", Validate(new DateTime(202, 3, 1), Day));
        Assert.Equal("Das Datum im Feld „Ende“ muss zwischen 2020 und 2100 liegen.", Validate(Day, new DateTime(2207, 3, 1)));
        // The clocks are put forward on 28 March 2027.
        Assert.Equal("Die Uhrzeit 02:30 gibt es am 28.03.2027 wegen der Umstellung auf Sommerzeit nicht.",
            Validate(new DateTime(2027, 3, 28, 2, 30, 0), new DateTime(2027, 3, 29)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AReasonIsRequired(string? reason)
        => Assert.Equal("Bitte gib an, warum das Fahrzeug gesperrt ist.", Validate(Day, Day.AddDays(1), reason));

    [Fact]
    public void TheReasonIsShort()
        => Assert.Equal("Das Feld „Grund“ darf höchstens 200 Zeichen lang sein.", Validate(Day, Day.AddDays(1), new string('G', Sperrzeit.MaxGrundLength + 1)));
}
