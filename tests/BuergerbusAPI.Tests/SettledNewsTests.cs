using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>What is left to say after several events about one ride have waited for each other (F12.6), without a database.</summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F12")]
public sealed class SettledNewsTests
{
    private const int Driver = 7;
    private const int OtherDriver = 8;
    private static readonly DateTime Now = new(2035, 5, 10, 8, 0, 0);
    private static readonly RideFacts Ride = At(Now.AddDays(10));
    private static readonly RideFacts Open = Ride with { DriverId = null, Status = "Offen" };
    private static readonly RideFacts Later = At(Now.AddDays(10).AddHours(1));

    private static RideFacts At(DateTime start) => new(
        1, 1, RidePhase.Planned, "Zugewiesen", Driver, start.Date, start, null, start.AddHours(2), "Testziel", "standard", false, 3);

    // How one state became the next one. Without anything else the disposition did it.
    private sealed record Step(RideFacts? After, bool ByTheDriver = false, string[]? Further = null)
    {
        public static implicit operator Step(RideFacts? after) => new(after);
    }

    private static Step ByTheDriver(RideFacts after) => new(after, ByTheDriver: true);

    // Everything that Between tells about these steps, for the driver and for the disposition.
    private static List<RideEvent> Happened(RideFacts? first, params Step[] steps)
    {
        var (events, before) = (new List<RideEvent>(), first);
        foreach (var step in steps)
        {
            events.AddRange(RideEvents.Between(before, step.After, step.Further ?? [], Now, step.ByTheDriver ? Driver : null, RideEvents.DriverTakenOut)
                .Select(item => step.ByTheDriver && item.Type == RideEvents.DriverAssigned ? item with { Type = RideEvents.SelfRegistered } : item));
            before = step.After;
        }

        return events;
    }

    private static List<RideEvent> ToTheDriver(RideFacts? first, params Step[] steps)
        => [.. RideEvents.Settle([.. Happened(first, steps).Where(item => item.DriverId == Driver)], steps[^1].After, hasActiveDriver: true, Now)];

    private static List<RideEvent> ToTheDisposition(RideFacts? current, bool hasActiveDriver, params RideEvent[] waiting)
        => [.. RideEvents.Settle(waiting, current, hasActiveDriver, Now)];

    // As if one kind of message was deselected and had never been stored.
    private static List<RideEvent> ToTheDriverWithout(string type, RideFacts? first, params Step[] steps)
        => [.. RideEvents.Settle([.. Happened(first, steps).Where(item => item.DriverId == Driver && item.Type != type)], steps[^1].After, hasActiveDriver: true, Now)];

    private static void AssertAll((string Type, RideFacts Ride)[] expected, List<RideEvent> left)
        => Assert.Equal(expected, left.Select(item => (item.Type, item.Ride)));

    private static void AssertOnly(string type, RideFacts ride, string text, List<RideEvent> left)
    {
        var item = Assert.Single(left);
        Assert.Equal((type, ride, text), (item.Type, item.Ride, item.Text));
    }

    [Fact]
    public void SeveralChangesBecomeOne()
    {
        var end = Later with { VehicleId = 4 };
        AssertOnly(RideEvents.Updated, end, "Startzeit: 08:00 → 09:00\nFahrzeug wurde geändert",
            ToTheDriver(Ride, At(Ride.Start.AddHours(3)), Later, end));
    }

    [Fact]
    public void WhatWasTakenBackIsNoNews()
    {
        Assert.Empty(ToTheDriver(Ride, Later, Ride));
        AssertOnly(RideEvents.Updated, Ride with { VehicleId = 4 }, "Fahrzeug wurde geändert", ToTheDriver(Ride, Later, Later with { VehicleId = 4 }, Ride with { VehicleId = 4 }));
    }

    [Fact]
    public void ANewRideIsToldAsItIsNow()
    {
        AssertOnly(RideEvents.DriverAssigned, Later, "", ToTheDriver(null, Ride, Later));
        AssertOnly(RideEvents.DriverAssigned, Later, "", ToTheDriver(Open, Ride, Later));
        AssertOnly(RideEvents.DriverAssigned, Later, "", ToTheDriver(Ride with { DriverId = OtherDriver }, Ride, Later));
    }

    // They can have seen it in the application, so silence would leave them unsure.
    [Fact]
    public void ANewRideThatIsGoneAgainIsStillTold()
    {
        AssertOnly(RideEvents.DriverRemoved, Ride, "", ToTheDriver(null, Ride, Open));
        AssertOnly(RideEvents.Cancelled, Later, "", ToTheDriver(null, Ride, Later, (RideFacts?)null));
    }

    [Fact]
    public void WhoeverLosesARideHearsOfTheOneTheyKnow()
    {
        AssertOnly(RideEvents.Cancelled, Ride, "", ToTheDriver(Ride, Later, (RideFacts?)null));
        AssertOnly(RideEvents.Cancelled, Ride, "", ToTheDriver(Ride, Later, Later with { Phase = RidePhase.Draft }));
        AssertOnly(RideEvents.DriverRemoved, Ride, "", ToTheDriver(Ride, Later, Later with { DriverId = OtherDriver }));
        // Taken out first and deleted afterwards. It would sound as if the ride still took place.
        AssertOnly(RideEvents.Cancelled, Ride, "", ToTheDriver(Ride, Open, (RideFacts?)null));
        AssertOnly(RideEvents.Cancelled, Ride, "", ToTheDriver(Ride, Open, Open with { Phase = RidePhase.Draft }));
    }

    [Fact]
    public void WhoeverIsBackInTheRideGetsItAsANewOne()
    {
        AssertOnly(RideEvents.DriverAssigned, Ride with { VehicleId = 4 }, "", ToTheDriver(Ride, Open, Ride with { VehicleId = 4 }));
        AssertOnly(RideEvents.DriverAssigned, Ride, "", ToTheDriver(Ride, Ride with { Phase = RidePhase.Draft }, Ride));
    }

    // Otherwise they would come twice: on the day they know and on the new one.
    [Fact]
    public void WhoeverIsBackAtAnotherTimeAlsoHearsThatTheOldOneIsOff()
    {
        AssertAll([(RideEvents.DriverRemoved, Ride), (RideEvents.DriverAssigned, Later)], ToTheDriver(Ride, Open, Later));
        AssertAll([(RideEvents.DriverRemoved, Ride), (RideEvents.SelfRegistered, Later)], ToTheDriver(Ride, Open, ByTheDriver(Later)));
        AssertAll([(RideEvents.Cancelled, Ride), (RideEvents.Cancelled, Later)], ToTheDriver(Ride, Open, ByTheDriver(Later), (RideFacts?)null));
        AssertAll([(RideEvents.DriverRemoved, Ride), (RideEvents.DriverRemoved, Later)], ToTheDriver(Ride, Open, Later, Open));
        AssertOnly(RideEvents.DriverRemoved, Ride, "", ToTheDriver(Ride, Open, ByTheDriver(Later), ByTheDriver(Open)));
        // Several times the same one is one.
        AssertOnly(RideEvents.Cancelled, Ride, "", ToTheDriver(Ride, Open, Ride, (RideFacts?)null));
    }

    // Nobody has told them that they are in it again. All the more the rest has to be right.
    [Fact]
    public void AMessageThatIsDeselectedLeavesNoGap()
    {
        foreach (var (type, again) in new[] { (RideEvents.DriverAssigned, new Step(Later)), (RideEvents.SelfRegistered, ByTheDriver(Later)) })
        {
            AssertAll([(RideEvents.Cancelled, Ride), (RideEvents.Cancelled, Later)], ToTheDriverWithout(type, Ride, Open, again, (RideFacts?)null));
            AssertOnly(RideEvents.DriverRemoved, Ride, "", ToTheDriverWithout(type, Ride, Open, again));
            AssertOnly(RideEvents.Updated, Ride with { VehicleId = 4 }, "Fahrzeug wurde geändert", ToTheDriverWithout(type, Ride, Open, again with { After = Ride with { VehicleId = 4 } }));
            AssertAll([(RideEvents.DriverRemoved, Ride), (RideEvents.Updated, Later with { VehicleId = 4 })], ToTheDriverWithout(type, Ride, Open, again, Later with { VehicleId = 4 }));
            Assert.Empty(ToTheDriverWithout(type, Ride, Open, again with { After = Ride }));
        }

        AssertOnly(RideEvents.Updated, Later, "Startzeit: 08:00 → 09:00", ToTheDriverWithout(RideEvents.DriverAssigned, null, Ride, Later));
    }

    // The last mail about a ride must not name a time that is not true any more.
    [Fact]
    public void ASelfRegistrationIsConfirmedAsTheRideIsNow()
    {
        AssertOnly(RideEvents.SelfRegistered, Ride, "", ToTheDriver(Open, ByTheDriver(Ride)));

        var left = ToTheDriver(Open, ByTheDriver(Ride), Later);
        Assert.Equal([(RideEvents.SelfRegistered, Later, ""), (RideEvents.Updated, Later, "Startzeit: 08:00 → 09:00")], left.Select(item => (item.Type, item.Ride, item.Text)));
        AssertOnly(RideEvents.SelfRegistered, Later, "", ToTheDriverWithout(RideEvents.Updated, Open, ByTheDriver(Ride), Later));
        AssertOnly(RideEvents.SelfRegistered, Ride, "", ToTheDriver(Open, ByTheDriver(Ride), Later, Ride));
        // They have seen the ride as it was when they entered themselves.
        AssertOnly(RideEvents.Cancelled, Ride, "", ToTheDriver(Open, ByTheDriver(Ride), Later, (RideFacts?)null));
    }

    // Nobody is told that a ride is off that is over. But this one is only over because of a wrong date.
    [Fact]
    public void AWrongDateDoesNotSwallowWhatHappensNext()
    {
        var past = At(Now.AddYears(-1));

        AssertOnly(RideEvents.Cancelled, Ride, "", ToTheDriver(Ride, past, (RideFacts?)null));
        AssertOnly(RideEvents.Cancelled, Ride, "", ToTheDriver(null, Ride, past, (RideFacts?)null));
        AssertOnly(RideEvents.Cancelled, Ride, "", ToTheDriver(Ride, past, past with { Phase = RidePhase.Draft }));
        AssertOnly(RideEvents.DriverRemoved, Ride, "", ToTheDriver(Ride, past, Ride with { DriverId = OtherDriver }));
        Assert.Empty(ToTheDriver(Ride, past, Ride));
        Assert.Empty(ToTheDriver(null, past, (RideFacts?)null));
        // Taken out while the date was wrong, and then in it again.
        AssertAll([(RideEvents.DriverRemoved, Ride), (RideEvents.DriverAssigned, Later)], ToTheDriver(Ride, past, past with { DriverId = null }, Later));
        AssertOnly(RideEvents.DriverAssigned, Ride, "", ToTheDriver(Ride, past, past with { DriverId = null }, Ride));
    }

    // They have driven the old one. Only the new date can still be in their calendar.
    [Fact]
    public void ARideThatWasOverBeforeIsNotCancelledAfterwards()
    {
        var past = At(Now.AddDays(-1));

        AssertOnly(RideEvents.Updated, Ride, "Datum: 09.05.2035 → 20.05.2035", ToTheDriver(past, Ride));
        AssertOnly(RideEvents.DriverRemoved, Ride, "", ToTheDriver(past, Ride, Ride with { DriverId = OtherDriver }));
        AssertOnly(RideEvents.Cancelled, Ride, "", ToTheDriver(past, Ride, (RideFacts?)null));
        AssertAll([(RideEvents.DriverRemoved, Ride), (RideEvents.DriverAssigned, Later)], ToTheDriver(past, Ride, Open, Later));
    }

    [Fact]
    public void WhoeverLeavesARideThemselvesHearsNothing()
    {
        Assert.Empty(ToTheDriver(Open, ByTheDriver(Ride), ByTheDriver(Open)));
        Assert.Empty(ToTheDriver(null, Ride, ByTheDriver(Open)));
        Assert.Empty(ToTheDriver(Ride, Later, ByTheDriver(Open)));
        Assert.Empty(ToTheDriver(Ride, Open, ByTheDriver(Ride), ByTheDriver(Open)));
    }

    // Checking off the last passenger completes a ride. That is never told, so it does not get into another change either.
    [Fact]
    public void TheStatusIsOnlyNewsIfSomebodyHasChangedIt()
    {
        var completed = Later with { Phase = RidePhase.Completed, Status = "Abgeschlossen" };
        AssertOnly(RideEvents.Updated, completed, "Startzeit: 08:00 → 09:00", [.. RideEvents.Settle(Happened(Ride, Later), completed, true, Now)]);
        Assert.Contains("Status: Zugewiesen → Offen", Assert.Single(ToTheDriver(Ride, Ride with { Status = "Offen" })).Text);
    }

    // They only wait if the mail could not be prepared at once. Nothing of them is lost then.
    [Fact]
    public void ChangesAtShortNoticeKeepWhatConcernsThePassengers()
    {
        var (soon, later) = (At(Now.AddDays(1)), At(Now.AddDays(1).AddHours(1)));
        var left = Assert.Single(ToTheDriver(soon, new Step(later, Further: ["1 Fahrgast ist dazugekommen"]), new Step(later, Further: ["Titel wurde geändert"])));
        Assert.Equal((RideEvents.ChangedAtShortNotice, "Startzeit: 08:00 → 09:00\n1 Fahrgast ist dazugekommen\nTitel wurde geändert"), (left.Type, left.Text));
        Assert.Single(ToTheDriver(soon, new Step(later, Further: ["1 Fahrgast ist dazugekommen"]), new Step(soon)));
    }

    // Every way through up to five states, not only those somebody has thought of.
    [Fact]
    public void WhateverHappensTheDriverKnowsAfterwardsWhenToDrive()
    {
        var past = At(Now.AddYears(-1));
        RideFacts?[] states =
        [
            null, Ride, Later, past, Open, Later with { DriverId = null }, past with { DriverId = null }, Ride with { DriverId = OtherDriver },
            Later with { DriverId = OtherDriver }, Ride with { Phase = RidePhase.Draft }, Later with { DriverId = null, Phase = RidePhase.Draft }
        ];
        var checkedWays = 0;
        var wrong = new List<string>();

        void Follow(RideFacts? first, List<Step> steps)
        {
            if (steps.Count > 0)
            {
                checkedWays++;
                var expected = steps[^1].After is { } now && now.DriverWhoKnows == Driver && now.IsAhead(Now) ? new[] { now.Start } : [];
                var left = ToTheDriver(first, [.. steps]);
                var way = string.Join(" → ", steps.Prepend(first).Select(step => step!.After is { } ride ? $"{ride.Phase} {ride.Start:dd.MM. HH:mm} {ride.DriverId}{(step.ByTheDriver ? " selbst" : "")}" : "-"));
                if (!expected.SequenceEqual(Calendar(first, steps, left)))
                    wrong.Add($"{way}: {string.Join(", ", left.Select(item => $"{item.Type} {item.Ride.Start:dd.MM. HH:mm}"))}");
            }

            if (steps.Count == 4 || steps.Count > 0 && steps[^1].After is null)
                return;

            var before = steps.Count == 0 ? first : steps[^1].After;
            foreach (var next in states.Where(state => state != before))
            {
                Follow(first, [.. steps, next]);
                // Entering themselves or signing off changes nothing but the driver.
                if (before is not null && next is not null && before with { DriverId = next.DriverId } == next && next.IsAhead(Now) && (before.DriverId ?? next.DriverId) == Driver && (before.DriverId is null || next.DriverId is null))
                    Follow(first, [.. steps, ByTheDriver(next)]);
            }
        }

        foreach (var first in states)
            Follow(first, []);
        Assert.True(wrong.Count == 0, $"{wrong.Count} von {checkedWays}, zum Beispiel:\n{string.Join("\n", wrong.OrderBy(way => way.Length).Take(15))}");
        Assert.True(checkedWays > 50_000, $"{checkedWays}");
    }

    // What stands in the calendar of the driver: what they knew at first, what they did themselves and what the messages say.
    private static IEnumerable<DateTime> Calendar(RideFacts? first, List<Step> steps, List<RideEvent> messages)
    {
        var days = new HashSet<DateTime>();
        // Of the ride as they see it now.
        var current = new HashSet<DateTime>();
        if (first?.DriverWhoKnows == Driver)
            days.Add(first.Start);
        current.UnionWith(days);
        var before = first;
        foreach (var step in steps)
        {
            if (step.ByTheDriver && step.After!.DriverId == Driver)
                (_, current) = (days.Add(step.After.Start), [step.After.Start]);
            else if (step.ByTheDriver)
                days.ExceptWith(current.Append(before!.Start));
            else if (step.After?.DriverWhoKnows == Driver && before?.DriverWhoKnows != Driver)
                current = [step.After.Start];
            before = step.After;
        }

        foreach (var message in messages)
        {
            if (message.Before is not null)
                days.Remove(message.Before.Start);
            if (message.Type is RideEvents.Cancelled or RideEvents.DriverRemoved)
                days.Remove(message.Ride.Start);
            else
                days.Add(message.Ride.Start);
        }

        return days.Where(day => day > Now);
    }

    [Fact]
    public void TheDispositionIsOnlyAskedWhileADriverIsMissing()
    {
        var open = new RideEvent(RideEvents.Reopened, Open, null, "Der bisherige Fahrer hat sich abgemeldet.");
        var moved = Open with { Start = Open.Start.AddHours(1) };

        AssertOnly(RideEvents.Reopened, moved, open.Text, ToTheDisposition(moved, false, open));
        AssertOnly(RideEvents.Reopened, moved, open.Text, ToTheDisposition(moved, false, open with { Text = RideEvents.DriverTakenOut }, open));
        Assert.Empty(ToTheDisposition(Ride, true, open));
        Assert.Empty(ToTheDisposition(null, false, open));
        Assert.Empty(ToTheDisposition(Open with { Phase = RidePhase.Draft }, false, open));
        Assert.Empty(ToTheDisposition(Open with { PlannedEnd = Now }, false, open));
    }

    [Fact]
    public void ABlockedDriverIsNotADriver()
    {
        var blocked = new RideEvent(RideEvents.Reopened, Ride, null, RideEvents.DriverBlocked);

        AssertOnly(RideEvents.Reopened, Ride, RideEvents.DriverBlocked, ToTheDisposition(Ride, false, blocked));
        // The reason is the one that is true now, whichever message was the last.
        AssertOnly(RideEvents.Reopened, Open, RideEvents.DriverTakenOut, ToTheDisposition(Open, false, blocked));
        AssertOnly(RideEvents.Reopened, Open, RideEvents.DriverTakenOut, ToTheDisposition(Open, false, new RideEvent(RideEvents.Reopened, Open, null, RideEvents.DriverTakenOut), blocked));
        AssertOnly(RideEvents.Reopened, Ride, RideEvents.DriverBlocked, ToTheDisposition(Ride, false, new RideEvent(RideEvents.Reopened, Open, null, RideEvents.DriverTakenOut)));
        Assert.Empty(ToTheDisposition(Ride, true, blocked));
    }

    // F18: whoever took the ride can have given it back or been replaced before the mail is made.
    [Fact]
    [Trait("Anforderung", "F18")]
    public void ATakenRideIsOnlyNewsWhileItsDriverIsInIt()
    {
        var (taken, open) = (new RideEvent(RideEvents.Taken, Ride, null, "Hinweis"), new RideEvent(RideEvents.Reopened, Open, null, "Der bisherige Fahrer hat sich abgemeldet."));
        var byAnother = taken with { Ride = Ride with { DriverId = OtherDriver }, Text = "Anderer Hinweis" };

        // The ride as it is now.
        AssertOnly(RideEvents.Taken, Later, "Hinweis", ToTheDisposition(Later, true, taken));
        // Also if it is completed or over by now: somebody has entered themselves in it.
        AssertOnly(RideEvents.Taken, Ride with { Phase = RidePhase.Completed }, "Hinweis", ToTheDisposition(Ride with { Phase = RidePhase.Completed }, true, taken));
        Assert.Empty(ToTheDisposition(null, false, taken));
        Assert.Empty(ToTheDisposition(Ride with { Phase = RidePhase.Draft }, true, taken));
        Assert.Empty(ToTheDisposition(Ride with { DriverId = OtherDriver }, true, taken));

        // Given back: one message, not two. Taken by somebody else after that, or by the same driver again: only the last one.
        AssertOnly(RideEvents.Reopened, Open, open.Text, ToTheDisposition(Open, false, taken, open));
        AssertOnly(RideEvents.Taken, byAnother.Ride, byAnother.Text, ToTheDisposition(byAnother.Ride, true, taken, open, byAnother));
        AssertOnly(RideEvents.Taken, Ride, "Neuer Hinweis", ToTheDisposition(Ride, true, taken, open, taken with { Text = "Neuer Hinweis" }));
        // Then the disposition has entered them, who took it before.
        Assert.Empty(ToTheDisposition(Ride, true, taken, open));
    }

    [Fact]
    [Trait("Anforderung", "F18")]
    public void WhoeverTookTheRideAndIsBlockedIsMissing()
    {
        var (taken, blocked) = (new RideEvent(RideEvents.Taken, Ride, null, "Hinweis"), new RideEvent(RideEvents.Reopened, Ride, null, RideEvents.DriverBlocked));

        AssertOnly(RideEvents.Reopened, Ride, RideEvents.DriverBlocked, ToTheDisposition(Ride, false, taken, blocked));
        // Not blocked any more. That they are in the ride has still not been told.
        AssertOnly(RideEvents.Taken, Ride, "Hinweis", ToTheDisposition(Ride, true, taken, blocked));
    }

    // Somebody can plan and drive. Then both concerns them.
    [Fact]
    public void BothRolesOfOnePersonAreTold()
        => Assert.Equal([RideEvents.Reopened, RideEvents.DriverRemoved], RideEvents.Settle(Happened(Ride, Open), Open, false, Now).Select(item => item.Type));

    [Fact]
    public void OnlyRidesThatAgreeInWhatAMailSaysShareIt()
    {
        RideEvent New(string type, DateTime start, string destination = "Testziel") => new(type, At(start) with { Destination = destination }, Driver);
        int Groups(params RideEvent[] events) => RideEvents.GroupsOf(events).Count();
        var (day, next) = (Now.AddDays(10), Now.AddDays(11));

        foreach (var type in new[] { RideEvents.DriverAssigned, RideEvents.SelfRegistered, RideEvents.Updated })
        {
            Assert.Equal(1, Groups(New(type, day), New(type, next)));
            Assert.Equal(2, Groups(New(type, day), New(type, next.AddHours(1))));
            Assert.Equal(2, Groups(New(type, day), New(type, next, "Klinik")));
        }

        // These list every ride with its time and never name the destination.
        Assert.Equal(1, Groups(New(RideEvents.Cancelled, day), New(RideEvents.Cancelled, next.AddHours(1), "Klinik")));
        Assert.Equal(2, Groups(New(RideEvents.Cancelled, day), New(RideEvents.DriverRemoved, next)));
        // This one names the time of the departure, but not the destination either.
        Assert.Equal(1, Groups(New(RideEvents.ChangedAtShortNotice, day), New(RideEvents.ChangedAtShortNotice, next, "Klinik")));
        Assert.Equal(2, Groups(New(RideEvents.ChangedAtShortNotice, day), New(RideEvents.ChangedAtShortNotice, next.AddHours(1))));
    }

    // A vehicle or a series that is deleted, or a driver who is blocked, can concern all of them at once.
    [Fact]
    public void RidesOfDifferentPeopleNeverShareAMail()
    {
        var (first, second) = (new RideEvent(RideEvents.Cancelled, Ride, Driver), new RideEvent(RideEvents.Cancelled, Later with { RideId = 2 }, OtherDriver));
        Assert.Equal([[first], [second]], RideEvents.GroupsOf([first, second]));

        // For the disposition there is no driver, but each initiative has its own.
        var (open, elsewhere) = (new RideEvent(RideEvents.Reopened, Open, null, RideEvents.DriverBlocked), new RideEvent(RideEvents.Reopened, Open with { RideId = 2, InitiativeId = 2 }, null, RideEvents.DriverBlocked));
        Assert.Equal([[open], [elsewhere]], RideEvents.GroupsOf([open, elsewhere]));
        Assert.Single(RideEvents.GroupsOf([open, open with { Ride = Open with { RideId = 3 } }]));

        // The mail names who has taken the rides (F18), whatever their times and destinations are.
        var (taken, byAnother) = (new RideEvent(RideEvents.Taken, Ride, null, "Hinweis"), new RideEvent(RideEvents.Taken, Ride with { RideId = 2, DriverId = OtherDriver }, null, "Hinweis"));
        Assert.Equal([[taken], [byAnother]], RideEvents.GroupsOf([taken, byAnother]));
        Assert.Single(RideEvents.GroupsOf([taken, taken with { Ride = Later with { RideId = 3, Destination = "Klinik" } }]));
        Assert.Equal(2, RideEvents.GroupsOf([taken, taken with { Ride = Later with { RideId = 3 }, Text = "Anderer Hinweis" }]).Count());
    }

    [Fact]
    public void OneChangeAtShortNoticeIsEnough()
    {
        var soon = At(Now.AddDays(1)) with { VehicleId = 4 };
        AssertOnly(RideEvents.ChangedAtShortNotice, soon, "Datum: 20.05.2035 → 11.05.2035\nFahrzeug wurde geändert", ToTheDriver(Ride, Ride with { VehicleId = 4 }, soon));
    }
}
