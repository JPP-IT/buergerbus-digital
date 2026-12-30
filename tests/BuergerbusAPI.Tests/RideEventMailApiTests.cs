using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>Every defined event of a ride sends its mail (F12.2), whichever way it comes about.</summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F12")]
public sealed class RideEventMailApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    private sealed record Mail(string Type, string Subject, string Text);

    [MariaDbFact]
    public async Task ADeletedRideIsToldToItsDriver()
    {
        var driver = await AddDriverWithMailAsync();
        var ride = await PlanAsync(NextStart(), driver.Id);

        await OkAsync(await DeleteAsync(ride.Id));

        var mail = (await MailsAsync(driver.Email))[^1];
        Assert.Equal(("TripCancelled", $"Fahrt abgesagt: {ride.Datum:dd.MM.yyyy}"), (mail.Type, mail.Subject));
        Assert.Contains($"{ride.Datum:dd.MM.yyyy}, 09:00 Uhr", mail.Text);
    }

    [MariaDbFact]
    public async Task ARideThatIsADraftAgainIsCancelledForItsDriver()
    {
        var driver = await AddDriverWithMailAsync();
        var ride = await PlanAsync(NextStart(), driver.Id);

        ride = await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Status = "Gespeichert" } }, ride.Id);
        Assert.Equal(["TripDriverAssigned", "TripCancelled"], await TypesAsync(driver.Email));

        // Nobody knows of the draft, so deleting it is no news. Publishing it is.
        ride = await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Status = "Offen" } }, ride.Id);
        Assert.Equal(["TripDriverAssigned", "TripCancelled", "TripDriverAssigned"], await TypesAsync(driver.Email));
    }

    [MariaDbFact]
    public async Task ADriverWhoIsReplacedOrTakenOutIsTold()
    {
        var (first, second, dispatcher) = (await AddDriverWithMailAsync(), await AddDriverWithMailAsync(), await api.CreateExtraAccountAsync());
        var ride = await PlanAsync(NextStart(), first.Id);

        await OkAsync(await AssignAsync(ride.Id, $"driver/{second.Id}"));
        var removed = (await MailsAsync(first.Email))[^1];
        Assert.Equal(("TripDriverRemoved", $"Nicht mehr deine Fahrt: {ride.Datum:dd.MM.yyyy}"), (removed.Type, removed.Subject));
        Assert.Equal(["TripDriverAssigned"], await TypesAsync(second.Email));
        Assert.Empty(await MailsAsync(dispatcher.Email));

        ride = await ReadRideAsync(ride.Id);
        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrerId = null } }, ride.Id);
        Assert.Equal(["TripDriverAssigned", "TripDriverRemoved"], await TypesAsync(second.Email));
        Assert.Equal(["TripDriverAssigned", "TripDriverRemoved"], await TypesAsync(first.Email));

        var open = Assert.Single(await MailsAsync(dispatcher.Email));
        Assert.Equal(("TripReopened", $"Fahrer gesucht: {ride.Datum:dd.MM.yyyy}"), (open.Type, open.Subject));
        Assert.Contains("Der bisherige Fahrer wurde ausgetragen.", open.Text);
        Assert.Contains("Testinitiative A", open.Text);
    }

    [MariaDbFact]
    [Trait("Anforderung", "F18")]
    public async Task ADriverWhoLeavesIsReportedToTheDisposition()
    {
        var (driver, dispatcher, blocked) = (await AddDriverWithMailAsync(), await api.CreateExtraAccountAsync(), await api.CreateExtraAccountAsync());
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == blocked.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.Aktiv, false)));
        var ride = await PlanAsync(NextStart(), driver.Id);
        var (others, admins) = ((await MailsAsync(TestAccounts.DisponentB.Email)).Length, (await MailsAsync(TestAccounts.AdminA.Email)).Length);

        var client = await api.LoginAsync(driver.Email, SeededApiFixture.Password);
        await OkAsync(await client.DeleteAsync($"/api/v1/rides/{ride.Id}/self-registration"));

        var open = Assert.Single(await MailsAsync(dispatcher.Email));
        Assert.Equal("TripReopened", open.Type);
        Assert.Contains("Der bisherige Fahrer hat sich abgemeldet.", open.Text);
        // Who it was is written in the application, not in the mail.
        Assert.DoesNotContain(NameOf(driver.Email), open.Text);
        Assert.Equal(["TripDriverAssigned"], await TypesAsync(driver.Email));
        Assert.Empty(await MailsAsync(blocked.Email));
        Assert.Equal((others, admins), ((await MailsAsync(TestAccounts.DisponentB.Email)).Length, (await MailsAsync(TestAccounts.AdminA.Email)).Length));
    }

    [MariaDbFact]
    public async Task WhoeverDoesItGetsNoMailAboutIt()
    {
        var account = await api.CreateExtraAccountAsync(AuthUtils.DisponentRole, AuthUtils.FahrerRole);
        var driver = await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == account.Id).Select(item => item.Id).SingleAsync());
        var client = await api.LoginAsync(account.Email, SeededApiFixture.Password);
        var (left, deleted) = (await PlanAsync(NextStart(), driver), await PlanAsync(Tomorrow(), driver, await AddVehicleAsync(8)));

        await OkAsync(await client.DeleteAsync($"/api/v1/rides/{left.Id}/self-registration"));
        await OkAsync(await client.PostAsJsonAsync($"/api/v1/rides/{deleted.Id}/participants", Passenger("Berta")));
        await OkAsync(await client.DeleteAsync($"/api/v1/rides/{deleted.Id}"));

        Assert.Equal(["TripDriverAssigned", "TripDriverAssigned"], await TypesAsync(account.Email));
    }

    [MariaDbFact]
    public async Task ShortlyBeforeTheRideTheDriverIsToldAboutPassengersWithoutTheirData()
    {
        var driver = await AddDriverWithMailAsync();
        var ride = await PlanAsync(Tomorrow(), driver.Id, await AddVehicleAsync(8));
        var secret = Passenger("Geheimname") with { Telefonnummer = "+49 000 777", Abholadresse = "Geheimstraße 5", Zieladresse = "Geheimziel 7", Hinweise = "Geheimhinweis", Hilfsmittel = "Rollator" };

        await OkAsync(await AddAsync(ride.Id, secret));
        var added = (await MailsAsync(driver.Email))[^1];
        Assert.Equal(("TripChangedShortNotice", $"Kurzfristig geändert: deine Fahrt am {ride.Datum:dd.MM.yyyy}"), (added.Type, added.Subject));
        Assert.Contains("1 Fahrgast ist dazugekommen", added.Text);

        var passenger = (await ReadRideAsync(ride.Id)).Teilnehmer.Single(item => item.Vorname == "Geheimname");
        await OkAsync(await ChangeAsync(passenger.Id, Edit(passenger) with { Abholadresse = "Geheimweg 9", Hinweise = "Neuer Geheimhinweis", Startzeit = ride.Startzeit.AddMinutes(20) }));
        Assert.Contains("Angaben zu Fahrgästen wurden geändert: Abholort, Abholung, Hinweise für die Fahrt", (await MailsAsync(driver.Email))[^1].Text);

        await OkAsync(await RemoveAsync(passenger.Id));
        Assert.Contains("1 Fahrgast fährt nicht mehr mit", (await MailsAsync(driver.Email))[^1].Text);

        ride = await ReadRideAsync(ride.Id);
        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Titel = "Geheimtitel", Zielort = "Geheimziel 7", Bemerkung = "Geheimbemerkung", Startzeit = ride.Startzeit.AddMinutes(-30) } }, ride.Id);
        var changed = (await MailsAsync(driver.Email))[^1];
        // Where a standard ride goes can be the home of a passenger.
        Assert.Contains("Ziel wurde geändert", changed.Text);
        Assert.Contains("Titel wurde geändert", changed.Text);
        Assert.Contains("Startzeit: 09:00 → 08:30", changed.Text);
        Assert.Contains("Bemerkungen wurden geändert", changed.Text);

        var mails = await MailsAsync(driver.Email);
        Assert.Equal(["TripDriverAssigned", "TripChangedShortNotice", "TripChangedShortNotice", "TripChangedShortNotice", "TripChangedShortNotice"], mails.Select(mail => mail.Type));
        Assert.All(mails, mail =>
        {
            Assert.DoesNotContain("Geheim", mail.Subject + mail.Text);
            Assert.DoesNotContain("000 777", mail.Text);
        });
    }

    // Without its last open passenger the ride is completed, but its driver may be on the way to them.
    [MariaDbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheDriverIsToldIfTheLastOpenPassengerDropsOut(bool wholeSeries)
    {
        var (driver, start) = (await AddDriverWithMailAsync(), Tomorrow());
        var (client, request) = (await DispatcherAsync(), Request(start, Passenger("Anna"), Passenger("Berta")));
        using var created = await client.PostAsJsonAsync("/api/v1/ride-series?confirmOverlaps=true", new CreateFahrtSerieRequest(
            request.Fahrt with { FahrerId = driver.Id, FahrzeugId = await AddVehicleAsync(8) }, request.Teilnehmer, new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 3)));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, created);
        var id = (await created.Content.ReadFromJsonAsync<FahrtSerieDto>())!.Fahrten.MinBy(ride => ride.Datum)!.Id;
        await CheckOffAsync((await ReadRideAsync(id)).Teilnehmer.Single(item => item.Vorname == "Anna").Id);

        var ride = await ReadRideAsync(id);
        if (wholeSeries)
            await OkAsync(await client.PutAsJsonAsync($"/api/v1/rides/{id}/series?confirmOverlaps=true&version={ride.Version}",
                new UpdateFahrtSerieRequest(Edit(ride).Fahrt, [.. Edit(ride).Teilnehmer.Where(item => item.Vorname == "Anna")])));
        else
            await OkAsync(await RemoveAsync(ride.Teilnehmer.Single(item => item.Vorname == "Berta").Id));

        Assert.Equal("Abgeschlossen", (await ReadRideAsync(id)).Status);
        var told = Assert.Single(await MailsAsync(driver.Email), mail => mail.Text.Contains("→ Abgeschlossen"));
        Assert.Equal(("TripChangedShortNotice", $"Kurzfristig geändert: deine Fahrt am {start:dd.MM.yyyy}"), (told.Type, told.Subject));
        Assert.Contains("1 Fahrgast fährt nicht mehr mit", told.Text);
    }

    [MariaDbFact]
    public async Task LongBeforeTheRidePassengersAreNoNews()
    {
        var driver = await AddDriverWithMailAsync();
        var ride = await PlanAsync(NextStart(), driver.Id);

        await OkAsync(await AddAsync(ride.Id, Passenger("Berta")));
        await OkAsync(await CheckAsync(ride.Teilnehmer[0].Id));

        Assert.Equal(["TripDriverAssigned"], await TypesAsync(driver.Email));
    }

    [MariaDbFact]
    public async Task ARideThatIsOverSendsNoCancellation()
    {
        var (driver, dispatcher) = (await AddDriverWithMailAsync(), await api.CreateExtraAccountAsync());
        var (deleted, left) = (await PlanAsync(Tomorrow().AddDays(-2), driver.Id, await AddVehicleAsync(8)), await PlanAsync(Tomorrow().AddDays(-3), driver.Id, await AddVehicleAsync(8)));

        await OkAsync(await DeleteAsync(deleted.Id));
        await SaveAsync(Edit(left) with { Fahrt = Edit(left).Fahrt with { FahrerId = null } }, left.Id);

        Assert.Equal(["TripDriverAssigned", "TripDriverAssigned"], await TypesAsync(driver.Email));
        Assert.Empty(await MailsAsync(dispatcher.Email));
    }

    [MariaDbFact]
    public async Task ASeriesSendsOneMailForAllItsDates()
    {
        var (first, second, dispatcher) = (await AddDriverWithMailAsync(), await AddDriverWithMailAsync(), await api.CreateExtraAccountAsync());
        var client = await DispatcherAsync();
        var start = NextStart().AddYears(10);
        var request = Request(start, Passenger("Anna"));
        using var created = await client.PostAsJsonAsync("/api/v1/ride-series?confirmOverlaps=true", new CreateFahrtSerieRequest(
            request.Fahrt with { FahrerId = first.Id }, request.Teilnehmer, new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 5)));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, created);
        var rides = (await created.Content.ReadFromJsonAsync<FahrtSerieDto>())!.Fahrten.OrderBy(ride => ride.Datum).ToList();
        var days = $"{start:dd.MM.yyyy} und 4 weitere Termine bis {start.AddDays(4):dd.MM.yyyy}";
        Assert.Equal($"Neue Fahrt am {days}", Assert.Single(await MailsAsync(first.Email)).Subject);

        async Task ChangeSeriesAsync(Func<FahrtMetaDto, FahrtMetaDto> change)
        {
            var anchor = await ReadRideAsync(rides[0].Id);
            await OkAsync(await client.PutAsJsonAsync($"/api/v1/rides/{anchor.Id}/series?confirmOverlaps=true&version={anchor.Version}",
                new UpdateFahrtSerieRequest(change(Edit(anchor).Fahrt), Edit(anchor).Teilnehmer)));
        }

        await ChangeSeriesAsync(ride => ride with { Startzeit = ride.Startzeit.AddMinutes(-60) });
        var changed = (await MailsAsync(first.Email))[^1];
        Assert.Equal(("TripUpdated", $"Geändert: deine Fahrt am {days}"), (changed.Type, changed.Subject));
        Assert.Contains("Startzeit: 09:00 → 08:00", changed.Text);

        await ChangeSeriesAsync(ride => ride with { FahrerId = second.Id });
        Assert.Equal(["TripDriverAssigned", "TripUpdated", "TripDriverRemoved"], await TypesAsync(first.Email));
        Assert.Equal(["TripDriverAssigned"], await TypesAsync(second.Email));

        await ChangeSeriesAsync(ride => ride with { FahrerId = null });
        Assert.Equal(["TripDriverAssigned", "TripDriverRemoved"], await TypesAsync(second.Email));
        Assert.Equal($"Fahrer gesucht: {days}", Assert.Single(await MailsAsync(dispatcher.Email)).Subject);

        await ChangeSeriesAsync(ride => ride with { FahrerId = second.Id });
        var last = await ReadRideAsync(rides[3].Id);
        await OkAsync(await client.DeleteAsync($"/api/v1/rides/{last.Id}/series?version={last.Version}"));
        var cancelled = (await MailsAsync(second.Email))[^1];
        Assert.Equal(("TripCancelled", $"Fahrt abgesagt: {start.AddDays(3):dd.MM.yyyy} und {start.AddDays(4):dd.MM.yyyy}"), (cancelled.Type, cancelled.Subject));
        Assert.DoesNotContain($"{start.AddDays(2):dd.MM.yyyy}", cancelled.Text);
    }

    [MariaDbFact]
    public async Task AnotherVehicleOrNoneIsAChangeForTheDriver()
    {
        var driver = await AddDriverWithMailAsync();
        var (ride, vehicle) = (await PlanAsync(NextStart(), driver.Id), await AddVehicleAsync(8));

        await OkAsync(await AssignAsync(ride.Id, $"vehicle/{vehicle}"));
        Assert.Contains("Fahrzeug wurde geändert", (await MailsAsync(driver.Email))[^1].Text);

        // The vehicle belongs to somebody else by now. The ride and its driver are still those of the first initiative.
        await api.WithDbAsync(db => db.Fahrzeuge.Where(item => item.Id == vehicle).ExecuteUpdateAsync(set => set.SetProperty(item => item.InitiativeId, api.Data.InitiativeB)));
        var other = await api.ClientAsync(TestAccounts.DisponentB);
        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, await other.DeleteAsync($"/api/v1/vehicles/{vehicle}?confirmPlannedRides=true"));

        Assert.Equal(["TripDriverAssigned", "TripUpdated", "TripUpdated"], await TypesAsync(driver.Email));
        Assert.Contains("zurzeit ist keines eingetragen", (await MailsAsync(driver.Email))[^1].Text);
        var initiatives = await api.WithDbAsync(db => db.EmailOutbox.Where(mail => mail.Recipient == driver.Email).Select(mail => mail.InitiativeId).Distinct().ToListAsync());
        Assert.Equal([api.Data.InitiativeA], initiatives);
    }

    // Older data: today the profile is switched off together with the role.
    [MariaDbFact]
    public async Task WhoeverIsNoDriverAnyMoreHearsNothingAboutChanges()
    {
        var driver = await AddDriverWithMailAsync();
        var (ride, vehicle) = (await PlanAsync(NextStart(), driver.Id), await AddVehicleAsync(8));
        await api.WithDbAsync(db => db.BenutzerRollen.Where(role => role.BenutzerId == driver.User).ExecuteDeleteAsync());

        await OkAsync(await AssignAsync(ride.Id, $"vehicle/{vehicle}"));

        Assert.Equal(["TripDriverAssigned"], await TypesAsync(driver.Email));
    }

    // A vehicle can have years of rides. Nobody wants to hear of them when it is sold.
    [MariaDbFact]
    public async Task TheFormerRidesOfADeletedVehicleAreNoNews()
    {
        var (driver, vehicle) = (await AddDriverWithMailAsync(), await AddVehicleAsync(8));
        var (over, completed, planned) = (await PlanAsync(Tomorrow().AddDays(-2), driver.Id, vehicle), await PlanAsync(NextStart(), driver.Id, vehicle), await PlanAsync(NextStart(), driver.Id, vehicle));
        await CheckOffAsync(completed.Teilnehmer[0].Id);
        await OkAsync(await AssignAsync(over.Id, $"vehicle/{await AddVehicleAsync(8)}"));
        await OkAsync(await AssignAsync(over.Id, $"vehicle/{vehicle}"));
        Assert.Equal(3, (await MailsAsync(driver.Email)).Length);

        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, await (await DispatcherAsync()).DeleteAsync($"/api/v1/vehicles/{vehicle}?confirmPlannedRides=true"));

        var news = Assert.Single((await MailsAsync(driver.Email))[3..]);
        Assert.Equal(("TripUpdated", $"Geändert: deine Fahrt am {planned.Datum:dd.MM.yyyy}"), (news.Type, news.Subject));
        await Assert.AllAsync(new[] { over, completed, planned }, async ride => Assert.Null((await ReadRideAsync(ride.Id)).FahrzeugId));
    }

    // Changing a past ride in the form has always sent a mail.
    [MariaDbFact]
    public async Task ACorrectedPastRideIsStillToldToItsDriver()
    {
        var driver = await AddDriverWithMailAsync();
        var ride = await PlanAsync(Tomorrow().AddDays(-3), driver.Id, await AddVehicleAsync(8));

        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Endzeit = ride.Endzeit!.Value.AddMinutes(30) } }, ride.Id);

        Assert.Equal(["TripDriverAssigned", "TripUpdated"], await TypesAsync(driver.Email));
    }

    // An older ride can have an end before its start. It counts as missing, so the ride is not over.
    [MariaDbFact]
    public async Task AnOlderRideThatEndsBeforeItStartsIsCancelledToo()
    {
        var driver = await AddDriverWithMailAsync();
        var ride = await PlanAsync(Tomorrow(), driver.Id, await AddVehicleAsync(8));
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(set => set.SetProperty(item => item.Endzeit, ride.Startzeit.AddDays(-2))));

        await OkAsync(await DeleteAsync(ride.Id));

        Assert.Equal(["TripDriverAssigned", "TripCancelled"], await TypesAsync(driver.Email));
    }

    // The end is optional. A driver who waits for the way back is not through yet.
    [MariaDbFact]
    public async Task ARideLastsUntilItsLastPassengerIsOut()
    {
        var driver = await AddDriverWithMailAsync();
        var (still, over) = (await PlanAsync(Tomorrow(), driver.Id, await AddVehicleAsync(8)), await PlanAsync(Tomorrow(), driver.Id, await AddVehicleAsync(8)));
        await api.WithDbAsync(async db =>
        {
            var start = still.Startzeit.AddDays(-3);
            await db.Teilstrecken.Where(leg => leg.FahrtTeilnehmer!.FahrtId == over.Id).ExecuteUpdateAsync(set => set.SetProperty(leg => leg.Startzeit, start));
            await db.Teilstrecken.Where(leg => leg.FahrtTeilnehmer!.FahrtId == still.Id).ExecuteUpdateAsync(set => set.SetProperty(leg => leg.Endzeit, still.Startzeit));
            return await db.Fahrten.Where(ride => ride.Id == still.Id || ride.Id == over.Id).ExecuteUpdateAsync(set => set
                .SetProperty(ride => ride.Datum, start.Date).SetProperty(ride => ride.Startzeit, start).SetProperty(ride => ride.Endzeit, (DateTime?)null));
        });

        await OkAsync(await DeleteAsync(over.Id));
        Assert.Equal(["TripDriverAssigned", "TripDriverAssigned"], await TypesAsync(driver.Email));
        await OkAsync(await DeleteAsync(still.Id));
        Assert.Equal(["TripDriverAssigned", "TripDriverAssigned", "TripCancelled"], await TypesAsync(driver.Email));
    }

    // The names come from the history of the ride. One that is called differently there would not be told any more.
    [MariaDbFact]
    public async Task ShortlyBeforeTheRideTheDriverIsToldAboutEveryDetail()
    {
        var driver = await AddDriverWithMailAsync();
        var ride = await PlanAsync(Tomorrow(), driver.Id, await AddVehicleAsync(8));
        await OkAsync(await AddAsync(ride.Id, Passenger("Berta") with { Startzeit = ride.Startzeit }));
        var (at, regular) = (ride.Startzeit, await AddRegularPassengerAsync());
        CreateRueckfahrtDto back = new("Geheimziel 1", "Geheimstraße 1", at.AddHours(1), null);
        (Func<CreateFahrtTeilnehmerDto, CreateFahrtTeilnehmerDto> Change, string Name)[] details =
        [
            (anna => anna with { Nachname = "Geheim" }, "Name"),
            (anna => anna with { Telefonnummer = "+49 000 777" }, "Telefon"),
            (anna => anna with { Abholadresse = "Geheimweg 1" }, "Abholort"),
            (anna => anna with { Zieladresse = "Geheimziel 1" }, "Ziel"),
            (anna => anna with { Startzeit = at.AddMinutes(5) }, "Abholung"),
            (anna => anna with { Terminzeit = at.AddMinutes(40) }, "Termin/Ankunft"),
            (anna => anna with { Endzeit = at.AddMinutes(30) }, "Ausstieg"),
            (anna => anna with { HatBegleitperson = true }, "Begleitperson"),
            (anna => anna with { Hinweise = "Geheimhinweis" }, "Hinweise für die Fahrt"),
            (anna => anna with { Rueckfahrt = back }, "Rückfahrt"),
            (anna => anna with { Rueckfahrt = back = back with { Abholadresse = "Geheimziel 2" } }, "Abholort Rückfahrt"),
            (anna => anna with { Rueckfahrt = back = back with { Zieladresse = "Geheimstraße 2" } }, "Ziel Rückfahrt"),
            (anna => anna with { Rueckfahrt = back = back with { Startzeit = at.AddMinutes(70) } }, "Abholung Rückfahrt"),
            (anna => anna with { Rueckfahrt = back = back with { Endzeit = at.AddMinutes(90) } }, "Ankunft Rückfahrt")
        ];

        foreach (var (change, name) in details)
            await AssertToldAsync(request => request with { Teilnehmer = [change(request.Teilnehmer[0]), .. request.Teilnehmer[1..]] }, $"Angaben zu Fahrgästen wurden geändert: {name}");
        await AssertToldAsync(request => request with { Teilnehmer = [request.Teilnehmer[0] with { Reihenfolge = 7 }, .. request.Teilnehmer[1..]] }, "Reihenfolge der Fahrgäste wurde geändert");
        await AssertToldAsync(request => request with { Fahrt = request.Fahrt with { Tour = "2" } }, "Fahrzeugtour wurde geändert");
        await AssertToldAsync(request => request with { Teilnehmer = [.. request.Teilnehmer[..^1], request.Teilnehmer[^1] with { FahrgastId = regular }] }, "1 Fahrgast wurde ersetzt");

        // The master data make no difference on the way.
        var before = (await MailsAsync(driver.Email)).Length;
        var stored = Edit(await ReadRideAsync(ride.Id));
        await SaveAsync(stored with { Teilnehmer = [.. stored.Teilnehmer.Select(item => item.FahrgastId is null ? item with { AlsStammgastSpeichern = true, Adresse = "Geheimweg 3" } : item)] }, ride.Id);
        Assert.Equal(before, (await MailsAsync(driver.Email)).Length);

        async Task AssertToldAsync(Func<UpdateFahrtRequest, UpdateFahrtRequest> change, string line)
        {
            var count = (await MailsAsync(driver.Email)).Length;
            await SaveAsync(change(Edit(await ReadRideAsync(ride.Id))), ride.Id);
            var mails = await MailsAsync(driver.Email);
            Assert.True(mails.Length == count + 1, $"{line}: {mails.Length - count} Mails");
            Assert.Equal("TripChangedShortNotice", mails[^1].Type);
            // Nothing else, between the two empty lines, and not who or what.
            Assert.Contains($"<br /><br />{line}<br /><br />", mails[^1].Text);
            Assert.DoesNotMatch("Geheim|Anna|Berta|000 777", mails[^1].Text);
        }
    }

    // Without a disposition nobody else could know it, and deleting an account does not show its rides.
    [MariaDbFact]
    public async Task WhoeverDeletesTheAccountOfADriverIsToldWhichRidesAreOpen()
    {
        var driver = await AddDriverWithMailAsync();
        var ride = await PlanAsync(NextStart(), driver.Id);
        var admin = await api.CreateExtraAccountAsync(AuthUtils.AdminRole);
        var client = await api.LoginAsync(admin.Email, SeededApiFixture.Password);

        await WithoutOtherDispatchersAsync(null, async () => await ApiAssert.StatusAsync(HttpStatusCode.NoContent, await client.DeleteAsync($"/api/v1/users/{driver.User}")));

        var open = Assert.Single(await MailsAsync(admin.Email));
        Assert.Equal(("TripReopened", $"Fahrer gesucht: {ride.Datum:dd.MM.yyyy}"), (open.Type, open.Subject));
        Assert.Contains("Das Konto des bisherigen Fahrers wurde gelöscht.", open.Text);
    }

    [MariaDbFact]
    public async Task TheRidesOfADeletedAccountAreOpenAgain()
    {
        var (driver, dispatcher) = (await AddDriverWithMailAsync(), await api.CreateExtraAccountAsync());
        var (first, second) = (await PlanAsync(NextStart(), driver.Id), await PlanAsync(NextStart(), driver.Id));
        await PlanAsync(Tomorrow().AddDays(-3), driver.Id, await AddVehicleAsync(8));

        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, await (await api.ClientAsync(TestAccounts.AdminA)).DeleteAsync($"/api/v1/users/{driver.User}"));

        var open = Assert.Single(await MailsAsync(dispatcher.Email));
        Assert.Equal(("TripReopened", $"Fahrer gesucht: {first.Datum:dd.MM.yyyy} und {second.Datum:dd.MM.yyyy}"), (open.Type, open.Subject));
        Assert.Contains("Das Konto des bisherigen Fahrers wurde gelöscht.", open.Text);
        // Those from before no longer have the address.
        Assert.Empty(await MailsAsync(driver.Email));
    }

    [MariaDbTheory]
    [InlineData("account")]
    [InlineData("profile")]
    [InlineData("role")]
    public async Task ADriverWhoIsBlockedIsReportedToTheDisposition(string what)
    {
        var (user, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole, AuthUtils.GastRole);
        var driver = await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == user).Select(item => item.Id).SingleAsync());
        var dispatcher = await api.CreateExtraAccountAsync();
        var ride = await PlanAsync(NextStart(), driver);
        await PlanAsync(Tomorrow().AddDays(-3), driver, await AddVehicleAsync(8));
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        async Task BlockAsync()
        {
            using var response = what == "role"
                ? await admin.PutAsJsonAsync($"/api/v1/users/{user}/roles", new UpdateRolesRequest([AuthUtils.GastRole], null))
                : await admin.PutAsJsonAsync($"/api/v1/users/{user}", new { username = email.Split('@')[0], aktiv = what != "account", fahrer = new { aktiv = what != "profile" } });
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        }

        await BlockAsync();
        var open = Assert.Single(await MailsAsync(dispatcher.Email));
        Assert.Equal(("TripReopened", $"Fahrer gesucht: {ride.Datum:dd.MM.yyyy}"), (open.Type, open.Subject));
        Assert.Contains("steht aber noch in der Planung", open.Text);

        // Saving again changes nothing, and nothing more goes to somebody who is blocked.
        await BlockAsync();
        Assert.Single(await MailsAsync(dispatcher.Email));
        var before = (await MailsAsync(email)).Length;
        await OkAsync(await DeleteAsync(ride.Id));
        Assert.Equal(before, (await MailsAsync(email)).Length);
    }

    [MariaDbFact]
    public async Task WithoutADispositionTheAdministrationIsTold()
    {
        var driver = await AddDriverWithMailAsync();
        var ride = await PlanAsync(NextStart(), driver.Id);
        var client = await api.LoginAsync(driver.Email, SeededApiFixture.Password);
        var before = (await MailsAsync(TestAccounts.AdminA.Email)).Length;

        await WithoutOtherDispatchersAsync(null, async () => await OkAsync(await client.DeleteAsync($"/api/v1/rides/{ride.Id}/self-registration")));

        Assert.Equal("TripReopened", Assert.Single((await MailsAsync(TestAccounts.AdminA.Email))[before..]).Type);
    }

    // They have changed an account and do not see that it is entered in a ride. Nobody else could tell them.
    [MariaDbFact]
    public async Task TheOnlyDispatcherIsToldWhichRidesABlockedDriverLeavesBehind()
    {
        var (driver, dispatcher) = (await AddDriverWithMailAsync(), await api.CreateExtraAccountAsync());
        var ride = await PlanAsync(NextStart(), driver.Id);
        var client = await api.LoginAsync(dispatcher.Email, SeededApiFixture.Password);

        await WithoutOtherDispatchersAsync(dispatcher.Id, async () =>
            await OkAsync(await client.PutAsJsonAsync($"/api/v1/users/{driver.User}/roles", new UpdateRolesRequest([AuthUtils.GastRole], null))));

        var open = Assert.Single(await MailsAsync(dispatcher.Email));
        Assert.Equal(("TripReopened", $"Fahrer gesucht: {ride.Datum:dd.MM.yyyy}"), (open.Type, open.Subject));
    }

    private async Task WithoutOtherDispatchersAsync(int? except, Func<Task> action)
    {
        var others = await api.WithDbAsync(db => db.Benutzer
            .Where(user => user.Id != except && user.InitiativeId == api.Data.InitiativeA && user.Aktiv && user.BenutzerRollen.Any(role => role.Rolle!.Rollenname == AuthUtils.DisponentRole))
            .Select(user => user.Id).ToListAsync());
        await SetActiveAsync(false);
        try
        {
            await action();
        }
        finally
        {
            await SetActiveAsync(true);
        }

        Task<int> SetActiveAsync(bool isActive) => api.WithDbAsync(db => db.Benutzer.Where(user => others.Contains(user.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.Aktiv, isActive)));
    }

    [MariaDbFact]
    public async Task OneMailThatFailsDoesNotStopTheOthers()
    {
        var (driver, first, second) = (await AddDriverWithMailAsync(), await api.CreateExtraAccountAsync(), await api.CreateExtraAccountAsync());
        var ride = await PlanAsync(NextStart(), driver.Id);

        var saved = await api.WithoutMailToAsync(first.Email, () => SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrerId = null } }, ride.Id));

        Assert.Null(saved.FahrerId);
        Assert.Empty(await MailsAsync(first.Email));
        Assert.Equal(["TripReopened"], await TypesAsync(second.Email));
        Assert.Equal(["TripDriverAssigned", "TripDriverRemoved"], await TypesAsync(driver.Email));
    }

    // The part that both the name and the address of an extra account have.
    private static string NameOf(string email) => email.Split('@')[0].Split('-')[^1];

    private static DateTime Tomorrow() => RideTimes.LocalNow().Date.AddDays(1).AddHours(9);

    private async Task<(int User, int Id, string Email)> AddDriverWithMailAsync()
    {
        var (user, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        return (user, await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == user).Select(item => item.Id).SingleAsync()), email);
    }

    private async Task<FahrtenDto> PlanAsync(DateTime start, int driver, int? vehicle = null)
    {
        var request = Request(start, Passenger("Anna"));
        request = request with { Fahrt = request.Fahrt with { FahrerId = driver, FahrzeugId = vehicle ?? api.Data.VehicleA } };
        var ride = await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides?confirmOverlaps=true", request));
        return await ReadRideAsync(ride.Id);
    }

    private static async Task OkAsync(HttpResponseMessage response)
    {
        using (response)
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
    }

    private async Task<string[]> TypesAsync(string email) => [.. (await MailsAsync(email)).Select(mail => mail.Type)];

    private async Task<Mail[]> MailsAsync(string email)
    {
        var mails = await api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().Where(mail => mail.Recipient == email).OrderBy(mail => mail.CreatedAtUtc).ToListAsync());
        return [.. mails.Select(mail => new Mail(mail.EmailType, mail.Subject,
            WebUtility.HtmlDecode(JsonDocument.Parse(mail.TemplateDataJson!).RootElement.GetProperty("htmlBody").GetString())!))];
    }
}
