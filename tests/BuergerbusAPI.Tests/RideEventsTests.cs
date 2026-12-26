using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>Which change of a ride is worth a message, and to whom.</summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F12")]
public sealed class RideEventsTests
{
    private const int Driver = 7;
    private const int OtherDriver = 8;
    private const string Reason = "Der bisherige Fahrer hat sich abgemeldet.";
    private static readonly DateTime Now = new(2035, 5, 10, 8, 0, 0);
    private static readonly RideFacts Later = Ride(Now.AddDays(10));
    private static readonly RideFacts Tomorrow = Ride(Now.AddDays(1));

    private static RideFacts Ride(DateTime start, int? driver = Driver, RidePhase phase = RidePhase.Planned) => new(
        1, 1, phase, "Zugewiesen", driver, start.Date, start, start.AddHours(2), start.AddHours(2), "Testziel", "standard", false, 3);

    private static List<RideEvent> Between(RideFacts? before, RideFacts? after, string[]? further = null, int? acting = null)
        => [.. RideEvents.Between(before, after, further ?? [], Now, acting, Reason)];

    private static string[] Types(RideFacts? before, RideFacts? after, string[]? further = null, int? acting = null)
        => [.. Between(before, after, further, acting).Select(item => $"{item.Type} {item.DriverId?.ToString() ?? "Disposition"}")];

    [Fact]
    public void ADriverIsToldAboutANewRide()
    {
        Assert.Equal(["TripDriverAssigned 7"], Types(null, Later));
        Assert.Equal(["TripDriverAssigned 7"], Types(Later with { DriverId = null }, Later));
        // Drivers do not see drafts, and a cancelled ride was not theirs any more.
        Assert.Equal(["TripDriverAssigned 7"], Types(Later with { Phase = RidePhase.Draft }, Later));
        Assert.Equal(["TripDriverAssigned 7"], Types(Later with { Phase = RidePhase.Cancelled }, Later));
    }

    [Fact]
    public void WithoutADriverNobodyIsTold()
    {
        var open = Later with { DriverId = null };
        Assert.Empty(Types(null, open));
        Assert.Empty(Types(open, open with { Start = open.Start.AddHours(1) }));
        Assert.Empty(Types(open, null));
    }

    [Fact]
    public void ACancelledRideIsToldToItsDriver()
    {
        Assert.Equal(["TripCancelled 7"], Types(Later, null));
        Assert.Equal(["TripCancelled 7"], Types(Later, Later with { Phase = RidePhase.Draft }));
        Assert.Equal(["TripCancelled 7"], Types(Later, Later with { Phase = RidePhase.Cancelled }));
        // Whoever is entered in the draft hears of it when it is published.
        Assert.Equal(["TripCancelled 7"], Types(Later, Later with { Phase = RidePhase.Draft, DriverId = OtherDriver }));
        Assert.Equal(["TripCancelled 7"], Types(Later, Later with { Phase = RidePhase.Draft, DriverId = null }));
    }

    [Fact]
    public void ARideWithoutItsDriverIsOpenAgain()
    {
        Assert.Equal(["TripDriverRemoved 7", "TripReopened Disposition"], Types(Later, Later with { DriverId = null }));
        Assert.Equal(Reason, Between(Later, Later with { DriverId = null })[1].Text);
        // With another driver it is not open.
        Assert.Equal(["TripDriverAssigned 8", "TripDriverRemoved 7"], Types(Later, Later with { DriverId = OtherDriver }));
    }

    // The disposition does not need to look for anybody any more (F18). A ride that is over was only entered afterwards.
    [Fact]
    [Trait("Anforderung", "F18")]
    public void ATakenRideIsToldToItsDriverAndTheDisposition()
    {
        var assigned = Assert.Single(Between(Later with { DriverId = null }, Later));
        Assert.Equal([new RideEvent("TripSelfRegistered", Later, Driver), new RideEvent("RideTaken", Later, null, "Hinweis")], RideEvents.BySelfRegistration(assigned, "Hinweis", Now));

        var over = assigned with { Ride = Ride(Now.AddHours(-2)) };
        Assert.Equal(["TripSelfRegistered"], RideEvents.BySelfRegistration(over, "Hinweis", Now).Select(item => item.Type));
    }

    // The guest drives a rental, so nobody looks for a driver there.
    [Fact]
    public void ARentalNeedsNoDriver()
    {
        var rental = Later with { IsRental = true };
        Assert.Equal(["TripDriverRemoved 7"], Types(rental, rental with { DriverId = null }));
        Assert.Equal(["TripDriverRemoved 7"], Types(Later, rental with { DriverId = null }));
        Assert.Equal((true, false), (Later.NeedsADriver(Now), rental.NeedsADriver(Now)));
    }

    [Fact]
    public void NobodyIsToldWhatTheyDidThemselves()
    {
        Assert.Equal(["TripReopened Disposition"], Types(Later, Later with { DriverId = null }, acting: Driver));
        Assert.Empty(Types(Later, null, acting: Driver));
        // As before F12: a change of the own ride is confirmed, but not more than that.
        Assert.Equal(["TripUpdated 7"], Types(Tomorrow, Tomorrow with { VehicleId = 4 }, acting: Driver));
        Assert.Empty(Types(Tomorrow, Tomorrow, ["1 Fahrgast ist dazugekommen"], acting: Driver));
    }

    [Theory]
    [InlineData(RidePhase.Draft)]
    [InlineData(RidePhase.Completed)]
    [InlineData(RidePhase.Cancelled)]
    public void ARideThatDoesNotTakePlaceAnyMoreIsNotCancelled(RidePhase phase)
        => Assert.Empty(Types(Later with { Phase = phase }, null));

    [Fact]
    public void ARideThatIsOverIsNotCancelledOrOpen()
    {
        var over = Ride(Now.AddHours(-2));
        Assert.Equal(Now, over.PlannedEnd);
        Assert.Empty(Types(over, null));
        Assert.Empty(Types(over, over with { DriverId = null }));
        // Until then somebody may still be waiting for it.
        var running = Ride(Now.AddHours(-1));
        Assert.Equal(["TripCancelled 7"], Types(running, null));
        Assert.Equal(["TripDriverRemoved 7", "TripReopened Disposition"], Types(running, running with { DriverId = null }));
        // Moved to a day that is over: the former driver had it before them, but nobody has to drive it any more.
        Assert.Equal(["TripDriverRemoved 7"], Types(Later, over with { DriverId = null }));
    }

    [Fact]
    public void AChangeNamesWhatIsDifferent()
    {
        var day = Later.Date.AddDays(2);
        var moved = Later with { Date = day, Start = Later.Start.AddDays(2), End = Later.End!.Value.AddDays(2) };
        Assert.Equal($"Datum: 20.05.2035 → 22.05.2035", Assert.Single(Between(Later, moved)).Text);

        var different = Later with { Start = Later.Start.AddMinutes(-30), End = null, Destination = "Klinik", RideType = "theme", VehicleId = null, Status = "Abgeschlossen" };
        var changed = Assert.Single(Between(Later, different));
        Assert.Equal("TripUpdated", changed.Type);
        Assert.Equal("Startzeit: 08:00 → 07:30\nEndzeit wurde geändert\nZiel wurde geändert\nFahrtart wurde geändert\nFahrzeug wurde entfernt, zurzeit ist keines eingetragen\nStatus: Zugewiesen → Abgeschlossen", changed.Text);

        Assert.Empty(Between(Later, Later));
        // Passengers and remarks can change often while a ride is planned. They only matter shortly before it.
        Assert.Empty(Between(Later, Later, ["1 Fahrgast ist dazugekommen"]));
    }

    [Fact]
    public void ShortlyBeforeTheRideEveryChangeCounts()
    {
        Assert.Equal(["TripChangedShortNotice 7"], Types(Tomorrow, Tomorrow, ["1 Fahrgast ist dazugekommen"]));
        var both = Assert.Single(Between(Tomorrow, Tomorrow with { VehicleId = 99 }, ["Bemerkungen wurden geändert"]));
        Assert.Equal(("TripChangedShortNotice", "Fahrzeug wurde geändert\nBemerkungen wurden geändert"), (both.Type, both.Text));
        Assert.Empty(Types(Tomorrow, Tomorrow));

        // Brought forward to tomorrow or put off from tomorrow.
        Assert.Equal(["TripChangedShortNotice 7"], Types(Later, Tomorrow));
        Assert.Equal(["TripChangedShortNotice 7"], Types(Tomorrow, Later));
        // A new driver gets the whole ride as new.
        Assert.Equal(["TripDriverAssigned 8", "TripDriverRemoved 7"], Types(Tomorrow, Tomorrow with { DriverId = OtherDriver }, ["1 Fahrgast ist dazugekommen"]));
    }

    [Fact]
    public void ShortNoticeEndsWithTheRide()
    {
        Assert.True(RideEvents.IsAtShortNotice(Ride(Now.AddHours(48)), Now));
        Assert.False(RideEvents.IsAtShortNotice(Ride(Now.AddHours(48).AddMinutes(1)), Now));
        Assert.True(RideEvents.IsAtShortNotice(Ride(Now.AddHours(-1)), Now));
        Assert.False(RideEvents.IsAtShortNotice(Ride(Now.AddHours(-2)), Now));
        Assert.False(RideEvents.IsAtShortNotice(Tomorrow with { Phase = RidePhase.Completed }, Now));
        // However early it is, the whole of tomorrow is included.
        var midnight = Now.Date;
        Assert.True(RideEvents.IsAtShortNotice(Ride(midnight.AddDays(2).AddMinutes(-1)), midnight));
    }

    [Fact]
    public void SeveralRidesAreNamedInOneSentence()
    {
        var weekly = Enumerable.Range(0, 35).Select(week => Later with { RideId = week, Date = Later.Date.AddDays(7 * week), Start = Later.Start.AddDays(7 * week) }).ToList();

        Assert.Equal("20.05.2035", RideEvents.DaysOf(weekly.Take(1)));
        Assert.Equal("20.05.2035 und 27.05.2035", RideEvents.DaysOf(weekly.Take(2)));
        Assert.Equal("20.05.2035, 27.05.2035 und 03.06.2035", RideEvents.DaysOf(weekly.Take(3).Reverse()));
        Assert.Equal("20.05.2035 und 3 weitere Termine bis 10.06.2035", RideEvents.DaysOf(weekly.Take(4)));
        Assert.Equal("20.05.2035", RideEvents.DaysOf([Later, Later with { RideId = 2, Start = Later.Start.AddHours(3) }]));

        Assert.Equal("20.05.2035, 08:00 Uhr\n27.05.2035, 08:00 Uhr", RideEvents.ListOf(weekly.Take(2).Reverse()));
        var lines = RideEvents.ListOf(weekly).Split('\n');
        Assert.Equal((31, "… und 5 weitere bis 13.01.2036"), (lines.Length, lines[^1]));

        var rental = Later with { IsRental = true, Start = Later.Date, PlannedEnd = Later.Date.AddDays(2) };
        Assert.Equal("Vermietung vom 20.05.2035 bis 21.05.2035", RideEvents.ListOf([rental]));
    }
}
