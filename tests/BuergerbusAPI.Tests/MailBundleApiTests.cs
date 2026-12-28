using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>
/// Messages that are not urgent wait for each other and come as one mail (F12.6). What is left to say about one ride is in
/// <see cref="SettledNewsTests"/>.
/// </summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F12")]
public sealed class MailBundleApiTests : MailApiTests
{
    public MailBundleApiTests(SeededApiFixture fixture) : base(fixture)
    {
        if (TestDatabase.SkipReason is null)
            fixture.Host.SendsNewsAtOnce = false;
    }

    private static readonly TimeSpan AnHour = MailBundleService.Interval;

    [MariaDbFact]
    public async Task SeveralMessagesComeAsOneMail()
    {
        var driver = await AddDriverWithMailAsync();
        var (changed, gone) = (await PlanAsync(NextStart(), driver.Driver), await PlanAsync(NextStart(), driver.Driver));
        await SendAsync(AnHour);
        await ForgetMailsAsync();

        var added = await PlanAsync(NextStart(), driver.Driver);
        await MoveAsync(changed, changed.Startzeit.AddMinutes(-30));
        await OkAsync(await DeleteAsync(gone.Id));

        await SendAsync(AnHour - TimeSpan.FromMinutes(1));
        Assert.Empty(await MailsAsync(driver.Email));

        await SendAsync(AnHour);
        await SendAsync(AnHour);
        var mail = Assert.Single(await MailsAsync(driver.Email));
        Assert.Equal(("NewsBundle", "3 Neuigkeiten vom Bürgerbus", false), (mail.Type, mail.Subject, mail.IsUrgent));
        AssertInOrder(mail.Text,
            "▸ Fahrt abgesagt", $"{gone.Datum:dd.MM.yyyy}, 09:00 Uhr",
            "▸ Fahrt geändert", "Startzeit: 09:00 → 08:30",
            "▸ Neue Fahrt zugewiesen", $"Datum: {added.Datum:dd.MM.yyyy}");
        Assert.Equal(0, await WaitingAsync(driver.User));
        // The administration sees one message as well.
        Assert.Equal(1, await api.WithDbAsync(db => db.NotificationRecipients.CountAsync(item => item.UserId == driver.User)));
        Assert.Equal(api.Data.InitiativeA, await api.WithDbAsync(db => db.EmailOutbox.Where(item => item.Recipient == driver.Email).Select(item => item.InitiativeId).SingleAsync()));
    }

    // The clock runs from the first message, so nobody waits longer because more and more happens.
    [MariaDbFact]
    public async Task TheFirstMessageDecidesWhenTheMailComes()
    {
        var driver = await AddDriverWithMailAsync();
        await PlanAsync(NextStart(), driver.Driver);
        await MakeOlderAsync(driver.User, TimeSpan.FromMinutes(50));
        await PlanAsync(NextStart(), driver.Driver);

        await SendAsync(TimeSpan.FromMinutes(9));
        Assert.Empty(await MailsAsync(driver.Email));
        await SendAsync(TimeSpan.FromMinutes(11));
        Assert.Single(await MailsAsync(driver.Email));
        Assert.Equal(0, await WaitingAsync(driver.User));
    }

    [MariaDbFact]
    public async Task ASingleMessageComesAsUsual()
    {
        var driver = await AddDriverWithMailAsync();
        var ride = await PlanAsync(NextStart(), driver.Driver);
        ride = await MoveAsync(ride, ride.Startzeit.AddMinutes(30));
        ride = await MoveAsync(ride, ride.Startzeit.AddMinutes(30));

        await SendAsync(AnHour);

        // One about the ride as it is now, not three.
        var mail = Assert.Single(await MailsAsync(driver.Email));
        Assert.Equal(("TripDriverAssigned", $"Neue Fahrt am {ride.Datum:dd.MM.yyyy}"), (mail.Type, mail.Subject));
        Assert.Contains("Uhrzeit: 10:00", mail.Text);
    }

    [MariaDbFact]
    public async Task WhatWasTakenBackMeanwhileIsNotSent()
    {
        var driver = await AddDriverWithMailAsync();
        var ride = await PlanAsync(NextStart(), driver.Driver);
        await SendAsync(AnHour);
        await ForgetMailsAsync();

        await MoveAsync(await MoveAsync(ride, ride.Startzeit.AddMinutes(30)), ride.Startzeit);
        await SendAsync(AnHour);

        Assert.Empty(await MailsAsync(driver.Email));
        Assert.Equal(0, await WaitingAsync(driver.User));
    }

    [MariaDbFact]
    public async Task ADeletedRideIsOnlyCancelled()
    {
        var driver = await AddDriverWithMailAsync();
        var ride = await PlanAsync(NextStart(), driver.Driver);
        await MoveAsync(ride, ride.Startzeit.AddMinutes(30));
        await OkAsync(await DeleteAsync(ride.Id));

        await SendAsync(AnHour);

        Assert.Equal(["TripCancelled"], await TypesAsync(driver.Email));
    }

    [MariaDbFact]
    public async Task ASeriesIsOneMessage()
    {
        var driver = await AddDriverWithMailAsync();
        var request = Request(NextStart().AddYears(10), Passenger("Anna"));
        request = request with { Fahrt = request.Fahrt with { FahrerId = driver.Driver, FahrzeugId = await AddVehicleAsync(8) } };
        await OkAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/ride-series?confirmOverlaps=true",
            new CreateFahrtSerieRequest(request.Fahrt, request.Teilnehmer, new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 40))));
        Assert.Equal(40, await WaitingAsync(driver.User));

        await SendAsync(AnHour);

        var mail = Assert.Single(await MailsAsync(driver.Email));
        Assert.Equal("TripDriverAssigned", mail.Type);
        Assert.Contains("39 weitere Termine", mail.Subject);
    }

    // The mail cannot be stored. The news stay, those of others are not concerned, and after a restart everything goes on.
    [MariaDbFact]
    public async Task AFailureNeitherLosesNorRepeatsAnything()
    {
        var (driver, other) = (await AddDriverWithMailAsync(), await AddDriverWithMailAsync());
        foreach (var item in new[] { driver, other })
            await PlanTwoAsync(item.Driver);
        var log = new ErrorLog<MailBundleService>();

        await api.WithoutMailToAsync(driver.Email, async () =>
        {
            await NewService(log).SendDueAsync(DateTime.UtcNow + AnHour);
            return true;
        });

        Assert.Empty(await MailsAsync(driver.Email));
        Assert.Equal((2, 0), (await WaitingAsync(driver.User), await api.WithDbAsync(db => db.NotificationRecipients.CountAsync(item => item.UserId == driver.User))));
        Assert.Equal(["NewsBundle"], await TypesAsync(other.Email));
        Assert.StartsWith($"Konto {driver.User}: ", Assert.Single(log.Entries));
        Assert.DoesNotContain("example.invalid", log.Entries.Single());

        await NewService().SendDueAsync(DateTime.UtcNow + AnHour);
        await NewService().SendDueAsync(DateTime.UtcNow + AnHour);
        Assert.Equal(["NewsBundle"], await TypesAsync(driver.Email));
        Assert.Equal(["NewsBundle"], await TypesAsync(other.Email));
    }

    // Trying it again with every run of the worker would fill the log.
    [MariaDbFact]
    public async Task AfterAFailureItTakesABreath()
    {
        var driver = await AddDriverWithMailAsync();
        await PlanAsync(NextStart(), driver.Driver);
        var (log, now) = (new ErrorLog<MailBundleService>(), DateTime.UtcNow + AnHour);
        var service = NewService(log);

        await api.WithoutMailToAsync(driver.Email, async () =>
        {
            await service.SendDueAsync(now);
            await service.SendDueAsync(now.AddSeconds(30));
            return true;
        });
        Assert.Single(log.Entries);

        await service.SendDueAsync(now.AddSeconds(30));
        Assert.Empty(await MailsAsync(driver.Email));
        await service.SendDueAsync(now.AddMinutes(1));
        Assert.Single(await MailsAsync(driver.Email));
    }

    [MariaDbFact]
    public async Task TwoServersMakeOneMail()
    {
        var drivers = new List<(int User, int Driver, string Email)>();
        for (var number = 0; number < 5; number++)
        {
            drivers.Add(await AddDriverWithMailAsync());
            await PlanTwoAsync(drivers[^1].Driver);
        }

        for (var attempt = 0; attempt < 3; attempt++)
            await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => NewService().SendDueAsync(DateTime.UtcNow + AnHour)));

        foreach (var driver in drivers)
        {
            Assert.Equal(["NewsBundle"], await TypesAsync(driver.Email));
            Assert.Equal(0, await WaitingAsync(driver.User));
        }
    }

    // Something new comes in while the mail is made. It has not been told and waits for the next one.
    [MariaDbFact]
    public async Task WhatComesInMeanwhileIsKept()
    {
        // Nothing of other tests, so it is this mail that waits.
        await SendAsync(AnHour);
        var driver = await AddDriverWithMailAsync();
        await PlanAsync(NextStart(), driver.Driver);
        var later = MailBundleService.About(new RideEvent(RideEvents.Cancelled, FactsOf(9_000_001, driver.Driver), driver.Driver), driver.User, false);

        // The mail waits for the outbox, so everything has been read before.
        await api.WithDbAsync(async db =>
        {
            await using var blocking = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("SELECT Id FROM EmailOutbox FOR UPDATE");
            var sending = NewService().SendDueAsync(DateTime.UtcNow + AnHour);
            await SeededApiFixture.SomebodyWaitsAsync(db);
            await api.WithDbAsync(other =>
            {
                other.WaitingNews.Add(later);
                return other.SaveChangesAsync();
            });
            await blocking.CommitAsync();
            await sending;
            return true;
        });

        Assert.Equal(["TripDriverAssigned"], await TypesAsync(driver.Email));
        Assert.Equal([later.Id], await api.WithDbAsync(db => db.WaitingNews.Where(item => item.UserId == driver.User).Select(item => item.Id).ToListAsync()));
    }

    // The news of a change are stored a moment after the change. A mail in between would tell it, and then once more.
    [MariaDbFact]
    public async Task ARideThatHasJustBeenChangedWaitsForItsNews()
    {
        var driver = await AddDriverWithMailAsync();
        var ride = await PlanAsync(NextStart(), driver.Driver);
        await MakeOlderAsync(driver.User, AnHour);
        await MoveAsync(ride, ride.Startzeit.AddMinutes(30));

        await SendAsync(TimeSpan.Zero);
        Assert.Empty(await MailsAsync(driver.Email));

        await SendAsync(TimeSpan.FromMinutes(1));
        Assert.Contains("Uhrzeit: 09:30", Assert.Single(await MailsAsync(driver.Email)).Text);
        Assert.Equal(0, await WaitingAsync(driver.User));
    }

    // Everything about the ride that begins soon at once and in one mail. The rest still has time.
    [MariaDbFact]
    public async Task AnUrgentMessageTakesAlongOnlyWhatConcernsTheSameRide()
    {
        var driver = await AddDriverWithMailAsync();
        var (other, ride) = (await PlanAsync(NextStart(), driver.Driver), await PlanAsync(NextStart(), driver.Driver));
        await MoveAsync(ride, RideTimes.LocalNow().Date.AddDays(1).AddHours(9));

        var mail = Assert.Single(await MailsAsync(driver.Email));
        Assert.Equal(("TripDriverAssigned", $"Neue Fahrt am {RideTimes.LocalNow().AddDays(1):dd.MM.yyyy}", true), (mail.Type, mail.Subject, mail.IsUrgent));
        Assert.Equal(1, await WaitingAsync(driver.User));

        await SendAsync(AnHour);
        var second = (await MailsAsync(driver.Email))[1];
        Assert.Equal(($"Neue Fahrt am {other.Datum:dd.MM.yyyy}", false), (second.Subject, second.IsUrgent));
    }

    // Two urgent ones keep a mail of their own each: the subject has to say what is so urgent.
    [MariaDbFact]
    public async Task AnUrgentMessageThatFailsDoesNotWaitAnHour()
    {
        var driver = await AddDriverWithMailAsync();
        var (soon, late) = (RideTimes.LocalNow().Date.AddDays(1).AddHours(9), NextStart());
        await api.WithoutMailToAsync(driver.Email, async () =>
        {
            await PlanAsync(late, driver.Driver);
            var ride = await PlanAsync(soon, driver.Driver);
            await PlanAsync(soon.AddHours(4), driver.Driver);
            await OkAsync(await AddAsync(ride.Id, Passenger("Berta")));
            return true;
        });
        Assert.Empty(await MailsAsync(driver.Email));
        Assert.Equal(4, await WaitingAsync(driver.User));

        await SendAsync(TimeSpan.FromMinutes(2));

        Assert.Equal([("TripDriverAssigned", true), ("TripDriverAssigned", true)], (await MailsAsync(driver.Email)).Select(mail => (mail.Type, mail.IsUrgent)));
        Assert.Equal(1, await WaitingAsync(driver.User));
    }

    [MariaDbFact]
    public async Task WhoIsBlockedOrHasMovedMeanwhileGetsNoDataAnyMore()
    {
        var (blocked, notDriving, moved) = (await AddDriverWithMailAsync(), await AddDriverWithMailAsync(), await AddDriverWithMailAsync());
        foreach (var driver in new[] { blocked, notDriving, moved })
            await PlanAsync(NextStart(), driver.Driver);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == blocked.User).ExecuteUpdateAsync(set => set.SetProperty(user => user.Aktiv, false)));
        await api.WithDbAsync(db => db.Fahrer.Where(item => item.Id == notDriving.Driver).ExecuteUpdateAsync(set => set.SetProperty(item => item.Aktiv, false)));
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == moved.User).ExecuteUpdateAsync(set => set.SetProperty(user => user.InitiativeId, api.Data.InitiativeB)));

        await SendAsync(AnHour);

        foreach (var driver in new[] { blocked, notDriving, moved })
        {
            Assert.Empty(await MailsAsync(driver.Email));
            Assert.Equal(0, await WaitingAsync(driver.User));
        }
    }

    // Before somebody can move or stop driving, they are taken out of their rides. They still have to hear of that.
    [MariaDbFact]
    public async Task WhoHasLeftStillHearsThatARideIsNotTheirsAnyMore()
    {
        var (moved, blocked) = (await AddDriverWithMailAsync(), await AddDriverWithMailAsync());
        foreach (var driver in new[] { moved, blocked })
        {
            var ride = await PlanAsync(NextStart(), driver.Driver);
            await SendAsync(AnHour);
            await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrerId = null, Zielort = "Geheimziel" } }, ride.Id);
        }

        await api.WithDbAsync(db => db.Fahrer.Where(item => item.Id == moved.Driver).ExecuteDeleteAsync());
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == moved.User).ExecuteUpdateAsync(set => set.SetProperty(user => user.InitiativeId, api.Data.InitiativeB)));
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == blocked.User).ExecuteUpdateAsync(set => set.SetProperty(user => user.Aktiv, false)));
        await SendAsync(AnHour);

        var mails = await MailsAsync(moved.Email);
        Assert.Equal(["TripDriverAssigned", "TripDriverRemoved"], mails.Select(mail => mail.Type));
        Assert.DoesNotMatch("Testziel|Geheimziel|Anna|Testgast", mails[1].Text);
        Assert.Equal(["TripDriverAssigned"], await TypesAsync(blocked.Email));
    }

    [MariaDbFact]
    public async Task TheChoiceInTheProfileCountsForTheMailThatComesOut()
    {
        var driver = await AddDriverWithMailAsync();
        var ride = await PlanAsync(NextStart(), driver.Driver);
        await PlanAsync(NextStart(), driver.Driver);
        await SendAsync(AnHour);
        await ForgetMailsAsync();
        await MoveAsync(ride, ride.Startzeit.AddMinutes(30));
        await PlanAsync(NextStart(), driver.Driver);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == driver.User).ExecuteUpdateAsync(set => set.SetProperty(user => user.AbgewaehlteMails, Mailarten.NeueFahrten)));

        await SendAsync(AnHour);

        Assert.Equal(["TripUpdated"], await TypesAsync(driver.Email));
    }

    // The new ride would say all of it, but nobody wants to have it any more. The change is still wanted.
    [MariaDbFact]
    public async Task ADeselectedMessageDoesNotSwallowAnotherOne()
    {
        var driver = await AddDriverWithMailAsync();
        var ride = await PlanAsync(NextStart(), driver.Driver);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == driver.User).ExecuteUpdateAsync(set => set.SetProperty(user => user.AbgewaehlteMails, Mailarten.NeueFahrten)));

        await MoveAsync(ride, RideTimes.LocalNow().Date.AddDays(1).AddHours(9));

        var mail = Assert.Single(await MailsAsync(driver.Email));
        Assert.Equal(("TripChangedShortNotice", true), (mail.Type, mail.IsUrgent));
        Assert.Contains($"Datum: {ride.Datum:dd.MM.yyyy} → ", mail.Text);
    }

    // The confirmation leaves together with the change. Whichever is read last, it names the right day.
    [MariaDbFact]
    public async Task AConfirmationNeverNamesAnOldDate()
    {
        var driver = await AddDriverWithMailAsync();
        var request = Request(NextStart(), Passenger("Anna"));
        var created = await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides?confirmOverlaps=true",
            request with { Fahrt = request.Fahrt with { FahrzeugId = await AddVehicleAsync(8) } }));
        await OkAsync(await (await api.LoginAsync(driver.Email, SeededApiFixture.Password)).PostAsync($"/api/v1/rides/{created.Id}/self-registration", null));
        var ride = await ReadRideAsync(created.Id);
        var tomorrow = RideTimes.LocalNow().Date.AddDays(1);

        await MoveAsync(ride, tomorrow.AddHours(9));

        var mails = await MailsAsync(driver.Email);
        Assert.Equal([("TripChangedShortNotice", true), ("TripSelfRegistered", true)], mails.Select(mail => (mail.Type, mail.IsUrgent)));
        Assert.Contains($"für die Fahrt am {tomorrow:dd.MM.yyyy} um 09:00", mails[1].Text);
        Assert.Equal(0, await WaitingAsync(driver.User));
    }

    [MariaDbFact]
    public async Task WhatTheAdministrationSwitchesOffMeanwhileIsNotSent()
    {
        var driver = await AddDriverWithMailAsync();
        await PlanAsync(NextStart(), driver.Driver);

        await SwitchAssignmentsAsync(false);
        try
        {
            await SendAsync(AnHour);
        }
        finally
        {
            await SwitchAssignmentsAsync(true);
        }

        Assert.Empty(await MailsAsync(driver.Email));
        Assert.Equal(0, await WaitingAsync(driver.User));
    }

    [MariaDbFact]
    public async Task TheDispositionGetsEverythingThatIsStillOpenInOneMail()
    {
        var dispatcher = await api.CreateExtraAccountAsync();
        var driver = await AddDriverWithMailAsync();
        var (open, taken) = (await PlanAsync(NextStart(), driver.Driver), await PlanAsync(NextStart(), driver.Driver));
        foreach (var ride in new[] { open, taken })
            await OkAsync(await (await api.LoginAsync(driver.Email, SeededApiFixture.Password)).DeleteAsync($"/api/v1/rides/{ride.Id}/self-registration"));
        await OkAsync(await AssignAsync(taken.Id, $"driver/{(await AddDriverWithMailAsync()).Driver}"));
        var guest = await api.LoginAsync((await api.CreateExtraAccountAsync(AuthUtils.GastRole)).Email, SeededApiFixture.Password);
        var (waiting, decided) = (await AskAsync(guest, await AddVehicleAsync(8), 21), await AskAsync(guest, await AddVehicleAsync(8), 22));
        await OkAsync(await (await DispatcherAsync()).PostAsJsonAsync($"/api/v1/rental-requests/{decided}/reject", new { }));

        await SendAsync(AnHour);

        var mail = Assert.Single(await MailsAsync(dispatcher.Email));
        Assert.Equal(("NewsBundle", "2 Neuigkeiten vom Bürgerbus"), (mail.Type, mail.Subject));
        AssertInOrder(mail.Text, "▸ Fahrt wieder offen", $"{open.Datum:dd.MM.yyyy}, 09:00 Uhr", "Der bisherige Fahrer hat sich abgemeldet.", "▸ Neue Mietanfrage", "Personen: 21");
        Assert.DoesNotContain($"{taken.Datum:dd.MM.yyyy}", mail.Text);
        Assert.DoesNotMatch("Personen: 22|Vereinsausflug|Testverein|Testgast|Anna", mail.Text);
        Assert.NotEqual(waiting, decided);
    }

    // One message for everything a driver has taken, and none about what they have given back meanwhile (F18).
    [MariaDbFact]
    [Trait("Anforderung", "F18")]
    public async Task TheDispositionReadsWhoHasTakenWhichRides()
    {
        var dispatcher = await api.CreateExtraAccountAsync();
        var (first, second) = (await AddDriverWithMailAsync(), await AddDriverWithMailAsync());
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == first.User).ExecuteUpdateAsync(set => set.SetProperty(user => user.Vorname, "Erika").SetProperty(user => user.Nachname, "Beispiel")));
        var (one, two, other, givenBack) = (await OpenAsync(), await OpenAsync(), await OpenAsync(), await OpenAsync());
        var (firstClient, secondClient) = (await api.LoginAsync(first.Email, SeededApiFixture.Password), await api.LoginAsync(second.Email, SeededApiFixture.Password));
        foreach (var ride in new[] { one, two, givenBack })
            await OkAsync(await firstClient.PostAsync(RouteOf(ride), null));
        await OkAsync(await firstClient.DeleteAsync(RouteOf(givenBack)));
        await OkAsync(await secondClient.PostAsync(RouteOf(other), null));
        // The name is the one at the time of the mail.
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == first.User).ExecuteUpdateAsync(set => set.SetProperty(user => user.Nachname, "Musterfrau")));

        await SendAsync(AnHour);

        var mail = Assert.Single(await MailsAsync(dispatcher.Email));
        Assert.Equal(("NewsBundle", "3 Neuigkeiten vom Bürgerbus"), (mail.Type, mail.Subject));
        AssertInOrder(mail.Text,
            "▸ Fahrt wieder offen", $"{givenBack.Datum:dd.MM.yyyy}, 09:00 Uhr",
            "▸ Fahrt übernommen", "Erika Musterfrau", $"{one.Datum:dd.MM.yyyy}, 09:00 Uhr", $"{two.Datum:dd.MM.yyyy}, 09:00 Uhr",
            "▸ Fahrt übernommen", $"{other.Datum:dd.MM.yyyy}, 09:00 Uhr");
        Assert.DoesNotMatch("Beispiel|Testziel|Testgast|Anna", mail.Text);

        async Task<FahrtenDto> OpenAsync() => await CreateRideAsync(Passenger("Anna"));
        static string RouteOf(FahrtenDto ride) => $"/api/v1/rides/{ride.Id}/self-registration";
    }

    // Nobody else knows that somebody has to decide.
    [MariaDbTheory]
    [InlineData("blocked")]
    [InlineData("deleted")]
    [InlineData("moved")]
    public async Task WhatTheOnlyDispatcherCannotDoAnyMoreGoesToTheNextOne(string what)
    {
        var (initiative, vehicle) = await AddInitiativeAsync();
        var (first, guest) = (await AddMemberAsync(initiative, AuthUtils.DisponentRole), await AddMemberAsync(initiative, AuthUtils.GastRole));
        await AskAsync(await api.LoginAsync(guest.Email, SeededApiFixture.Password), vehicle, 23);
        Assert.Equal(1, await WaitingAsync(first.Id));

        await api.WithDbAsync(db => what switch
        {
            "blocked" => db.Benutzer.Where(user => user.Id == first.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.Aktiv, false)),
            "deleted" => db.Benutzer.Where(user => user.Id == first.Id).ExecuteDeleteAsync(),
            _ => db.Benutzer.Where(user => user.Id == first.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.InitiativeId, api.Data.InitiativeA))
        });
        var next = await AddMemberAsync(initiative, AuthUtils.DisponentRole);
        await SendAsync(AnHour);
        await SendAsync(AnHour);

        Assert.Empty(await MailsAsync(first.Email));
        Assert.Contains("Personen: 23", Assert.Single(await MailsAsync(next.Email)).Text);
        Assert.False(await api.WithDbAsync(db => db.WaitingNews.AnyAsync(item => item.InitiativeId == initiative)));
    }

    // All other tests of this kind are about requests.
    [MariaDbFact]
    public async Task ARideWithoutADriverGoesToTheNextDispatcher()
    {
        var (initiative, vehicle) = await AddInitiativeAsync();
        var (first, driver) = (await AddMemberAsync(initiative, AuthUtils.DisponentRole), await AddMemberAsync(initiative, AuthUtils.FahrerRole));
        var start = NextStart();
        var ride = await AddRideAsync(initiative, vehicle, driver.Id, start);

        await OkAsync(await (await api.LoginAsync(driver.Email, SeededApiFixture.Password)).DeleteAsync($"/api/v1/rides/{ride}/self-registration"));
        Assert.Equal(1, await WaitingAsync(first.Id));
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == first.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.Aktiv, false)));
        var next = await AddMemberAsync(initiative, AuthUtils.DisponentRole);
        await SendAsync(AnHour);
        await SendAsync(AnHour);

        Assert.Empty(await MailsAsync(first.Email));
        var mail = Assert.Single(await MailsAsync(next.Email));
        Assert.Equal(("TripReopened", $"Fahrer gesucht: {start:dd.MM.yyyy}"), (mail.Type, mail.Subject));
        Assert.Contains("Der bisherige Fahrer hat sich abgemeldet.", mail.Text);
        Assert.False(await api.WithDbAsync(db => db.WaitingNews.AnyAsync(item => item.InitiativeId == initiative)));
    }

    // As with every other mail for the disposition: whoever has it now is told instead.
    [MariaDbFact]
    [Trait("Anforderung", "F18")]
    public async Task ATakenRideGoesToTheNextDispatcher()
    {
        var (initiative, vehicle) = await AddInitiativeAsync();
        var (first, driver) = (await AddMemberAsync(initiative, AuthUtils.DisponentRole), await AddMemberAsync(initiative, AuthUtils.FahrerRole));
        var ride = await AddOpenRideAsync(initiative, vehicle);
        await OkAsync(await (await api.LoginAsync(driver.Email, SeededApiFixture.Password)).PostAsync($"/api/v1/rides/{ride.Id}/self-registration", null));
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == first.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.Aktiv, false)));
        var next = await AddMemberAsync(initiative, AuthUtils.DisponentRole);

        await SendAsync(AnHour);
        await SendAsync(AnHour);

        Assert.Empty(await MailsAsync(first.Email));
        Assert.Equal(["RideTaken"], await TypesAsync(next.Email));
    }

    // Whoever plans and drives has their confirmation, also if they are the only one left to tell.
    [MariaDbFact]
    [Trait("Anforderung", "F18")]
    public async Task NobodyIsToldThatTheyHaveTakenARide()
    {
        var (initiative, vehicle) = await AddInitiativeAsync();
        var (planner, both) = (await AddMemberAsync(initiative, AuthUtils.DisponentRole), await AddMemberAsync(initiative, AuthUtils.DisponentRole, AuthUtils.FahrerRole));
        var ride = await AddOpenRideAsync(initiative, vehicle);
        await OkAsync(await (await api.LoginAsync(both.Email, SeededApiFixture.Password)).PostAsync($"/api/v1/rides/{ride.Id}/self-registration", null));
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == planner.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.Aktiv, false)));

        await SendAsync(AnHour);
        await SendAsync(AnHour);

        Assert.Equal(["TripSelfRegistered"], await TypesAsync(both.Email));
        Assert.False(await api.WithDbAsync(db => db.WaitingNews.AnyAsync(item => item.InitiativeId == initiative)));
    }

    // What is handed over is stored last, but it happened first: the second driver is the one who has the ride now.
    [MariaDbFact]
    [Trait("Anforderung", "F18")]
    public async Task ATakenRideIsNotLostWhenOlderNewsIsHandedOver()
    {
        var (initiative, vehicle) = await AddInitiativeAsync();
        var (planner, former, driver) = (await AddMemberAsync(initiative, AuthUtils.DisponentRole), await AddMemberAsync(initiative, AuthUtils.FahrerRole), await AddMemberAsync(initiative, AuthUtils.FahrerRole));
        var ride = await AddOpenRideAsync(initiative, vehicle);
        var url = $"/api/v1/rides/{ride.Id}/self-registration";
        var first = await api.LoginAsync(former.Email, SeededApiFixture.Password);
        await OkAsync(await first.PostAsync(url, null));
        await OkAsync(await first.DeleteAsync(url));
        // Whoever starts here in between has only heard of the second driver.
        var next = await AddMemberAsync(initiative, AuthUtils.DisponentRole);
        await OkAsync(await (await api.LoginAsync(driver.Email, SeededApiFixture.Password)).PostAsync(url, null));
        Assert.Equal((3, 1), (await WaitingAsync(planner.Id), await WaitingAsync(next.Id)));
        await MakeOlderAsync(planner.Id, AnHour);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == planner.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.Aktiv, false)));

        await SendAsync(TimeSpan.FromMinutes(1));
        await SendAsync(TimeSpan.FromMinutes(1));

        Assert.Equal(["RideTaken"], await TypesAsync(next.Email));
    }

    // Who took the ride first and was then entered by the disposition has not taken it. That does not depend on whether
    // somebody wants to hear of open rides, and it was never open if two drivers were exchanged.
    [MariaDbTheory]
    [Trait("Anforderung", "F18")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhoIsEnteredByTheDispositionHasNotTakenTheRide(bool isExchanged)
    {
        var (initiative, vehicle) = await AddInitiativeAsync();
        var (acting, planner, noOpenRides) = (await AddMemberAsync(initiative, AuthUtils.DisponentRole), await AddMemberAsync(initiative, AuthUtils.DisponentRole), await AddMemberAsync(initiative, AuthUtils.DisponentRole));
        using (var chosen = await (await api.LoginAsync(noOpenRides.Email, SeededApiFixture.Password)).PutAsJsonAsync("/api/v1/users/me/mail-settings", new UpdateMailEinstellungenRequest(new() { ["FahrerGesucht"] = false })))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, chosen);
        var (driver, colleague) = (await AddMemberAsync(initiative, AuthUtils.FahrerRole), await AddMemberAsync(initiative, AuthUtils.FahrerRole));
        var ride = await AddOpenRideAsync(initiative, vehicle);
        var (own, disposition) = (await api.LoginAsync(driver.Email, SeededApiFixture.Password), await api.LoginAsync(acting.Email, SeededApiFixture.Password));

        await OkAsync(await own.PostAsync($"/api/v1/rides/{ride.Id}/self-registration", null));
        if (isExchanged)
            await EnterAsync(colleague.Id);
        else
            await OkAsync(await own.DeleteAsync($"/api/v1/rides/{ride.Id}/self-registration"));
        await EnterAsync(driver.Id);
        await SendAsync(AnHour);

        Assert.Empty(await MailsAsync(planner.Email));
        Assert.Empty(await MailsAsync(noOpenRides.Email));

        // Taken once more, it is news again.
        await OkAsync(await own.DeleteAsync($"/api/v1/rides/{ride.Id}/self-registration"));
        await OkAsync(await own.PostAsync($"/api/v1/rides/{ride.Id}/self-registration", null));
        await SendAsync(AnHour);

        Assert.Equal(["RideTaken"], await TypesAsync(planner.Email));
        Assert.Equal(["RideTaken"], await TypesAsync(noOpenRides.Email));

        async Task EnterAsync(int user)
        {
            var id = await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == user).Select(item => item.Id).SingleAsync());
            await OkAsync(await disposition.PatchAsync($"/api/v1/rides/{ride.Id}/driver/{id}", null));
        }
    }

    private async Task<(int Id, DateTime Start)> AddOpenRideAsync(int initiative, int vehicle, int? driverUser = null)
    {
        var start = NextStart();
        return (await api.WithDbAsync(async db =>
        {
            var added = new Fahrten
            {
                Titel = "Testfahrt", InitiativeId = initiative, Datum = start.Date, Startzeit = start, Zielort = "Testziel", Fahrttyp = "standard", Status = driverUser is null ? "Offen" : "Zugewiesen", FahrzeugId = vehicle,
                FahrerId = await db.Fahrer.Where(item => item.BenutzerId == driverUser).Select(item => (int?)item.Id).SingleOrDefaultAsync(), AngelegtAm = DateTime.UtcNow, AngelegtVonUserId = await db.Benutzer.Where(user => user.InitiativeId == initiative).Select(user => user.Id).FirstAsync()
            };
            db.Fahrten.Add(added);
            await db.SaveChangesAsync();
            return added.Id;
        }), start);
    }

    // Somebody else waits for a message as well, but about another request.
    [MariaDbFact]
    public async Task AnotherRequestDoesNotKeepBackWhatIsHandedOver()
    {
        var ((initiative, vehicle), (other, otherVehicle)) = (await AddInitiativeAsync(), await AddInitiativeAsync());
        var (first, elsewhere) = (await AddMemberAsync(initiative, AuthUtils.DisponentRole), await AddMemberAsync(other, AuthUtils.DisponentRole));
        await AskAsync(await api.LoginAsync((await AddMemberAsync(initiative, AuthUtils.GastRole)).Email, SeededApiFixture.Password), vehicle, 31);
        await AskAsync(await api.LoginAsync((await AddMemberAsync(other, AuthUtils.GastRole)).Email, SeededApiFixture.Password), otherVehicle, 32);
        await MakeOlderAsync(first.Id, AnHour);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == first.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.Aktiv, false)));
        var next = await AddMemberAsync(initiative, AuthUtils.DisponentRole);

        await SendAsync(TimeSpan.Zero);
        await SendAsync(TimeSpan.Zero);

        Assert.Contains("Personen: 31", Assert.Single(await MailsAsync(next.Email)).Text);
        Assert.Empty(await MailsAsync(elsewhere.Email));
        Assert.Equal(1, await WaitingAsync(elsewhere.Id));
        await SendAsync(AnHour);
    }

    // They are still responsible, so it does not go to the administration either.
    [MariaDbFact]
    public async Task ARequestThatIsDeselectedMeanwhileIsNotSent()
    {
        var (initiative, vehicle) = await AddInitiativeAsync();
        var (planner, admin) = (await AddMemberAsync(initiative, AuthUtils.DisponentRole), await api.CreateExtraAccountAsync(AuthUtils.AdminRole));
        await AskAsync(await api.LoginAsync((await AddMemberAsync(initiative, AuthUtils.GastRole)).Email, SeededApiFixture.Password), vehicle, 33);
        Assert.Equal(1, await WaitingAsync(planner.Id));
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == planner.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.AbgewaehlteMails, Mailarten.Mietanfragen)));

        await SendAsync(AnHour);

        Assert.Empty(await MailsAsync(planner.Email));
        Assert.Empty(await MailsAsync(admin.Email));
        Assert.False(await api.WithDbAsync(db => db.WaitingNews.AnyAsync(item => item.InitiativeId == initiative)));
    }

    // Nothing is sent here in between, so these mails have left by themselves.
    [MariaDbFact]
    public async Task WhatBeginsSoonDoesNotWait()
    {
        var driver = await AddDriverWithMailAsync();
        var request = Request(RideTimes.LocalNow().Date.AddDays(1).AddHours(9), Passenger("Anna"));
        request = request with { Fahrt = request.Fahrt with { FahrerId = driver.Driver, FahrzeugId = await AddVehicleAsync(8) } };
        using (var series = await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/ride-series?confirmOverlaps=true",
            new CreateFahrtSerieRequest(request.Fahrt, request.Teilnehmer, new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 6))))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, series);

        // One ride of tomorrow is enough for the whole series.
        Assert.Equal([("TripDriverAssigned", true)], (await MailsAsync(driver.Email)).Select(mail => (mail.Type, mail.IsUrgent)));
        Assert.Equal(0, await WaitingAsync(driver.User));

        var (initiative, vehicle) = await AddInitiativeAsync();
        var planner = await AddMemberAsync(initiative, AuthUtils.DisponentRole);
        var guest = await api.LoginAsync((await AddMemberAsync(initiative, AuthUtils.GastRole)).Email, SeededApiFixture.Password);
        await AskAsync(guest, vehicle, 34);
        Assert.Empty(await MailsAsync(planner.Email));
        await AskAsync(guest, vehicle, 35, days: 1);
        var mail = Assert.Single(await MailsAsync(planner.Email));
        Assert.Equal(("RentalRequestReceived", true), (mail.Type, mail.IsUrgent));
        Assert.Contains("Personen: 35", mail.Text);
        Assert.Equal(1, await WaitingAsync(planner.Id));
        await SendAsync(AnHour);
    }

    [MariaDbFact]
    public async Task WhatSomebodyElseKnowsAsWellIsNotHandedOver()
    {
        var (initiative, vehicle) = await AddInitiativeAsync();
        var (first, second, guest) = (await AddMemberAsync(initiative, AuthUtils.DisponentRole), await AddMemberAsync(initiative, AuthUtils.DisponentRole), await AddMemberAsync(initiative, AuthUtils.GastRole));
        await AskAsync(await api.LoginAsync(guest.Email, SeededApiFixture.Password), vehicle, 24);
        // One of them has the mail already, so a second one would be seen here.
        await MakeOlderAsync(first.Id, AnHour);
        await SendAsync(TimeSpan.Zero);
        Assert.Single(await MailsAsync(first.Email));
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == second.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.Aktiv, false)));

        await SendAsync(AnHour);
        await SendAsync(AnHour);

        Assert.Single(await MailsAsync(first.Email));
        Assert.Empty(await MailsAsync(second.Email));
        Assert.False(await api.WithDbAsync(db => db.WaitingNews.AnyAsync(item => item.InitiativeId == initiative)));
    }

    // They got a message that the driver is blocked, and then took them out. The others still have to know.
    [MariaDbFact]
    public async Task WhoeverOpensARideThemselvesHearsNothingOfIt()
    {
        var (colleague, driver) = (await api.CreateExtraAccountAsync(), await AddDriverWithMailAsync());
        var (ride, other) = (await PlanAsync(NextStart(), driver.Driver), await PlanAsync(NextStart(), driver.Driver));
        var self = await api.WithDbAsync(db => db.Benutzer.Where(user => user.Email == TestAccounts.DisponentA.Email).Select(user => user.Id).SingleAsync());
        await api.WithDbAsync(db =>
        {
            db.WaitingNews.AddRange(new[] { ride, other }.SelectMany(item => new[] { self, colleague.Id }.Select(user =>
            {
                var news = MailBundleService.About(new RideEvent(RideEvents.Reopened, FactsOf(item.Id, driver.Driver), null, RideEvents.DriverBlocked), user, false);
                news.ToldTo = $"{self},{colleague.Id}";
                return news;
            })));
            return db.SaveChangesAsync();
        });

        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrerId = null } }, ride.Id);

        Assert.Equal([other.Id], await api.WithDbAsync(db => db.WaitingNews.Where(item => item.UserId == self && new int?[] { ride.Id, other.Id }.Contains(item.RideId)).Select(item => item.RideId!.Value).ToListAsync()));
        await api.WithDbAsync(db => db.Fahrer.Where(item => item.Id == driver.Driver).ExecuteUpdateAsync(set => set.SetProperty(item => item.Aktiv, false)));
        await SendAsync(AnHour);
        var mail = Assert.Single(await MailsAsync(colleague.Email));
        AssertInOrder(mail.Text, $"{ride.Datum:dd.MM.yyyy}, 09:00 Uhr", RideEvents.DriverTakenOut, $"{other.Datum:dd.MM.yyyy}, 09:00 Uhr", RideEvents.DriverBlocked);
    }

    // The other one is blocked before the mail comes. Who has opened the ride knows, so it is not passed on to them. An
    // administrator does not keep it from a new disposition either, which does not know.
    [MariaDbTheory]
    [InlineData(AuthUtils.DisponentRole, false)]
    [InlineData(AuthUtils.DisponentRole, true)]
    [InlineData(AuthUtils.AdminRole, false)]
    [InlineData(AuthUtils.AdminRole, true)]
    public async Task WhoeverOpensARideDoesNotHearOfItInPlaceOfTheOthers(string role, bool isSomebodyNew)
    {
        var (initiative, vehicle) = await AddInitiativeAsync();
        var (self, colleague, driver) = (await AddMemberAsync(initiative, role), await AddMemberAsync(initiative, AuthUtils.DisponentRole), await AddMemberAsync(initiative, AuthUtils.FahrerRole));
        var id = await AddRideAsync(initiative, vehicle, driver.Id, NextStart());
        var client = await api.LoginAsync(self.Email, SeededApiFixture.Password);
        var ride = (await client.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{id}"))!;

        await OkAsync(await client.PutAsJsonAsync($"/api/v1/rides/{id}", Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrerId = null }, Teilnehmer = [Passenger("Anna")] }));
        Assert.Equal((0, 1), (await WaitingAsync(self.Id), await WaitingAsync(colleague.Id)));
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == colleague.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.Aktiv, false)));
        var next = isSomebodyNew ? await AddMemberAsync(initiative, AuthUtils.DisponentRole) : default;
        await SendAsync(AnHour);
        await SendAsync(AnHour);

        Assert.Empty(await MailsAsync(self.Email));
        Assert.Empty(await MailsAsync(colleague.Email));
        if (isSomebodyNew)
            Assert.Equal(role == AuthUtils.AdminRole ? ["TripReopened"] : [], await TypesAsync(next.Email));
        Assert.False(await api.WithDbAsync(db => db.WaitingNews.AnyAsync(item => item.InitiativeId == initiative)));
    }

    // Here the other one still waits for the news about an earlier change, which did not go to them.
    [MariaDbTheory]
    [InlineData(AuthUtils.DisponentRole, false)]
    [InlineData(AuthUtils.DisponentRole, true)]
    [InlineData(AuthUtils.AdminRole, false)]
    [InlineData(AuthUtils.AdminRole, true)]
    public async Task WhoeverOpensARideAgainDoesNotHearOfTheTimeBefore(string role, bool isAloneByThen)
    {
        var (initiative, vehicle) = await AddInitiativeAsync();
        var (colleague, driver) = (await AddMemberAsync(initiative, AuthUtils.DisponentRole), await AddMemberAsync(initiative, AuthUtils.FahrerRole));
        var id = await AddRideAsync(initiative, vehicle, driver.Id, NextStart());
        var (route, driverClient) = ($"/api/v1/rides/{id}/self-registration", await api.LoginAsync(driver.Email, SeededApiFixture.Password));
        await OkAsync(await driverClient.DeleteAsync(route));
        await OkAsync(await driverClient.PostAsync(route, null));
        // Open again and taken again (F18).
        Assert.Equal(2, await WaitingAsync(colleague.Id));
        var self = await AddMemberAsync(initiative, role);
        var client = await api.LoginAsync(self.Email, SeededApiFixture.Password);
        if (isAloneByThen)
            await BlockAsync();

        var ride = (await client.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{id}"))!;
        await OkAsync(await client.PutAsJsonAsync($"/api/v1/rides/{id}", Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrerId = null }, Teilnehmer = [Passenger("Anna")] }));
        Assert.Equal((0, isAloneByThen ? 2 : 3), (await WaitingAsync(self.Id), await WaitingAsync(colleague.Id)));
        if (!isAloneByThen)
            await BlockAsync();
        await SendAsync(AnHour);
        await SendAsync(AnHour);

        Assert.Empty(await MailsAsync(self.Email));
        Assert.Empty(await MailsAsync(colleague.Email));
        Assert.False(await api.WithDbAsync(db => db.WaitingNews.AnyAsync(item => item.InitiativeId == initiative)));

        Task<int> BlockAsync() => api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == colleague.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.Aktiv, false)));
    }

    // Both were told, and then the whole team changes. Whoever is next gets it, and only once.
    [MariaDbTheory]
    [InlineData("together")]
    [InlineData("one after the other")]
    [InlineData("one has the mail")]
    public async Task WhatNobodyOfThemCanDoAnyMoreGoesToTheNextOne(string how)
    {
        var oneHasTheMail = how == "one has the mail";
        var (initiative, vehicle) = await AddInitiativeAsync();
        var (first, second, guest) = (await AddMemberAsync(initiative, AuthUtils.DisponentRole), await AddMemberAsync(initiative, AuthUtils.DisponentRole), await AddMemberAsync(initiative, AuthUtils.GastRole));
        await AskAsync(await api.LoginAsync(guest.Email, SeededApiFixture.Password), vehicle, 27);
        if (oneHasTheMail)
        {
            await MakeOlderAsync(second.Id, AnHour);
            await SendAsync(TimeSpan.Zero);
        }

        Assert.Equal(oneHasTheMail ? 1 : 0, (await MailsAsync(second.Email)).Length);
        if (how == "one after the other")
            await MakeOlderAsync(first.Id, AnHour);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == first.Id).ExecuteDeleteAsync());
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == second.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.Aktiv, false)));
        var next = await AddMemberAsync(initiative, AuthUtils.DisponentRole);
        // The first one is due earlier. If they already passed it on, the second one would do it again.
        await SendAsync(TimeSpan.Zero);
        await SendAsync(TimeSpan.Zero);
        // Several servers at once, and then a last run for what one of them has left to the other.
        for (var attempt = 0; attempt < 3; attempt++)
            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => NewService().SendDueAsync(DateTime.UtcNow + AnHour)));
        await SendAsync(AnHour);

        Assert.Contains("Personen: 27", Assert.Single(await MailsAsync(next.Email)).Text);
        Assert.Empty(await MailsAsync(first.Email));
        Assert.Equal(oneHasTheMail ? 1 : 0, (await MailsAsync(second.Email)).Length);
        Assert.False(await api.WithDbAsync(db => db.WaitingNews.AnyAsync(item => item.InitiativeId == initiative)));
    }

    // Somebody is found, and the account is gone before the message is stored. Nobody else may miss it for that.
    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAccountThatIsBeingDeletedDoesNotStopTheOthers(bool hasColleague)
    {
        var (initiative, vehicle) = await AddInitiativeAsync();
        var (gone, guest) = (await AddMemberAsync(initiative, AuthUtils.DisponentRole), await AddMemberAsync(initiative, AuthUtils.GastRole));
        var other = hasColleague ? await AddMemberAsync(initiative, AuthUtils.DisponentRole) : default;
        var client = await api.LoginAsync(guest.Email, SeededApiFixture.Password);

        await api.WithDbAsync(async db =>
        {
            await using var deleting = await db.Database.BeginTransactionAsync();
            // The same order as in the application: the account is locked for as long as its rides are changed.
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {gone.Id} FOR UPDATE");
            var asking = AskAsync(client, vehicle, 28);
            await SeededApiFixture.SomebodyWaitsAsync(db);
            await db.Benutzer.Where(user => user.Id == gone.Id).ExecuteDeleteAsync();
            await deleting.CommitAsync();
            await asking;
            return true;
        });
        if (!hasColleague)
            other = await AddMemberAsync(initiative, AuthUtils.DisponentRole);
        await SendAsync(AnHour);
        await SendAsync(AnHour);

        Assert.Contains("Personen: 28", Assert.Single(await MailsAsync(other.Email)).Text);
        Assert.False(await api.WithDbAsync(db => db.WaitingNews.AnyAsync(item => item.InitiativeId == initiative)));
    }

    // Without a disposition the administration is told, for all initiatives in one mail.
    [MariaDbFact]
    public async Task ABundleAboutSeveralInitiativesNamesThem()
    {
        var admin = await api.CreateExtraAccountAsync(AuthUtils.AdminRole);
        var names = new List<string>();
        foreach (var people in new[] { 25, 26 })
        {
            var (initiative, vehicle) = await AddInitiativeAsync();
            await AskAsync(await api.LoginAsync((await AddMemberAsync(initiative, AuthUtils.GastRole)).Email, SeededApiFixture.Password), vehicle, people);
            names.Add(await api.WithDbAsync(db => db.Initiativen.Where(item => item.Id == initiative).Select(item => item.Name).SingleAsync()));
        }

        await SendAsync(AnHour);

        var mail = Assert.Single(await MailsAsync(admin.Email));
        Assert.Equal("NewsBundle", mail.Type);
        AssertInOrder(mail.Text, $"▸ Neue Mietanfrage ({names[0]})", "Personen: 25", $"▸ Neue Mietanfrage ({names[1]})", "Personen: 26");
        Assert.Null(await api.WithDbAsync(db => db.EmailOutbox.Where(item => item.Recipient == admin.Email).Select(item => item.InitiativeId).SingleAsync()));
    }

    // The rides and the initiative are gone, the entry in the log refers to it. Something nobody can read is in the way as well.
    [MariaDbFact]
    public async Task NothingKeepsBackTheRest()
    {
        var driver = await AddDriverWithMailAsync();
        var log = new ErrorLog<MailBundleService>();
        await api.WithDbAsync(db =>
        {
            var gone = MailBundleService.About(new RideEvent(RideEvents.Cancelled, FactsOf(9_000_002, driver.Driver) with { InitiativeId = 9_000_000 }, driver.Driver), driver.User, false);
            var unreadable = MailBundleService.About(new RideEvent(RideEvents.Cancelled, FactsOf(9_000_003, driver.Driver), driver.Driver), driver.User, false);
            unreadable.EventJson = """{"Type": 5""";
            db.WaitingNews.AddRange(gone, unreadable);
            return db.SaveChangesAsync();
        });

        await NewService(log).SendDueAsync(DateTime.UtcNow + AnHour);

        Assert.Equal(["TripCancelled"], await TypesAsync(driver.Email));
        Assert.StartsWith("Fahrt 9000003: ", Assert.Single(log.Entries));
        Assert.Equal(0, await WaitingAsync(driver.User));
    }

    [MariaDbFact]
    public async Task TheWorkerSendsWhatHasWaitedLongEnough()
    {
        var driver = await AddDriverWithMailAsync();
        await PlanTwoAsync(driver.Driver);
        await MakeOlderAsync(driver.User, AnHour);

        using var worker = new EmailBackgroundWorker(api.Host.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<EmailBackgroundWorker>.Instance) { Interval = TimeSpan.FromMilliseconds(50) };
        await worker.StartAsync(CancellationToken.None);
        for (var watch = Stopwatch.StartNew(); await WaitingAsync(driver.User) > 0; await Task.Delay(50))
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), "Der Worker hat die Sammelmail nicht vorbereitet.");
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal(["NewsBundle"], await TypesAsync(driver.Email));
    }

    private Task SendAsync(TimeSpan later) => NewService().SendDueAsync(DateTime.UtcNow + later);

    // As after a restart: it knows only what is in the database.
    private MailBundleService NewService(ILogger<MailBundleService>? log = null)
        => new(api.Host.Services.GetRequiredService<IServiceScopeFactory>(), log ?? NullLogger<MailBundleService>.Instance);

    private RideFacts FactsOf(int ride, int driver)
    {
        var start = NextStart();
        return new RideFacts(ride, api.Data.InitiativeA, RidePhase.Planned, "Zugewiesen", driver, start.Date, start, null, start.AddHours(1), "Testziel", "standard", false, null);
    }

    private Task<int> AddRideAsync(int initiative, int vehicle, int driverUserId, DateTime start) => api.WithDbAsync(async db =>
    {
        var added = new Fahrten
        {
            Titel = "Testfahrt", InitiativeId = initiative, Datum = start.Date, Startzeit = start, Zielort = "Testziel", Fahrttyp = "standard", Status = "Zugewiesen", FahrzeugId = vehicle,
            FahrerId = await db.Fahrer.Where(item => item.BenutzerId == driverUserId).Select(item => item.Id).SingleAsync(), AngelegtAm = DateTime.UtcNow, AngelegtVonUserId = driverUserId
        };
        db.Fahrten.Add(added);
        await db.SaveChangesAsync();
        return added.Id;
    });

    private Task<int> WaitingAsync(int userId) => api.WithDbAsync(db => db.WaitingNews.CountAsync(item => item.UserId == userId));

    private Task<int> MakeOlderAsync(int userId, TimeSpan age) => api.WithDbAsync(db => db.WaitingNews.Where(item => item.UserId == userId)
        .ExecuteUpdateAsync(set => set.SetProperty(item => item.CreatedAtUtc, DateTime.UtcNow - age)));

    private Task<int> ForgetMailsAsync() => api.WithDbAsync(async db =>
    {
        await db.EmailOutbox.ExecuteDeleteAsync();
        return await db.Notifications.ExecuteDeleteAsync();
    });

    // At different times. Otherwise they would share a mail like the rides of a series.
    private async Task PlanTwoAsync(int driver)
    {
        await PlanAsync(NextStart(), driver);
        await PlanAsync(NextStart().AddHours(1), driver);
    }

    private Task<FahrtenDto> MoveAsync(FahrtenDto ride, DateTime start)
        => SaveAsync(Edit(ride) with
        {
            Fahrt = Edit(ride).Fahrt with { Datum = start.Date, Startzeit = start, Endzeit = start.AddHours(2) },
            Teilnehmer = [.. Edit(ride).Teilnehmer.Select(passenger => passenger with { Startzeit = start })]
        }, ride.Id);

    private Task<bool> SwitchAssignmentsAsync(bool isOn) => api.WithScopeAsync(async services =>
    {
        var settings = services.GetRequiredService<SystemSettingsService>();
        await settings.UpdateAsync(SystemSettingsService.ToDto(await settings.ReadAsync()) with { EnableDriverAssignmentEmails = isOn }, 0, CancellationToken.None);
        return true;
    });

    private static async Task OkAsync(HttpResponseMessage response)
    {
        using (response)
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
    }

    private async Task<string[]> TypesAsync(string email) => [.. (await MailsAsync(email)).Select(mail => mail.Type)];
}
