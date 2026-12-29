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

// F18: each initiative decides whether its drivers take open rides themselves and give them back, and its disposition
// hears about both. What is asked first when the driver is planned elsewhere is in RideDriverOverlapApiTests.
[Trait("Anforderung", "F18")]
public sealed class RideSelfRegistrationApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    private sealed record Account(int UserId, int DriverId, string Email, HttpClient Client);
    private sealed record Mail(string Recipient, string Type, string Text);

    // An account of its own for each test, so that the rides of the others do not count.
    private async Task<Account> CreateDriverAsync(params string[] furtherRoles)
    {
        var (userId, email) = await api.CreateExtraAccountAsync([AuthUtils.FahrerRole, .. furtherRoles]);
        var driverId = await api.WithDbAsync(db => db.Fahrer.Where(driver => driver.BenutzerId == userId).Select(driver => driver.Id).SingleAsync());
        return new Account(userId, driverId, email, await api.LoginAsync(email, SeededApiFixture.Password));
    }

    private static string SettingsOf(int initiativeId) => $"/api/v1/initiatives/{initiativeId}/settings";

    private async Task SwitchAsync(bool isAllowed)
    {
        using var response = await (await DispatcherAsync()).PutAsJsonAsync(SettingsOf(api.Data.InitiativeA), new InitiativeEinstellungenDto(isAllowed));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.Equal(isAllowed, (await response.Content.ReadFromJsonAsync<InitiativeEinstellungenDto>())!.FahrerDuerfenUebernehmen);
    }

    private static Task<HttpResponseMessage> TakeAsync(Account driver, int rideId, bool confirm = false)
        => driver.Client.PostAsync($"/api/v1/rides/{rideId}/self-registration{(confirm ? "?confirmOverlaps=true" : "")}", null);

    private static Task<HttpResponseMessage> GiveBackAsync(Account driver, int rideId)
        => driver.Client.DeleteAsync($"/api/v1/rides/{rideId}/self-registration");

    private static async Task AssertDoneAsync(HttpResponseMessage response)
    {
        using (response)
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
    }

    // Each ride has a day of its own, so its date finds the mails about it.
    private async Task<List<Mail>> MailsToDispositionAsync(FahrtenDto ride)
    {
        var mails = await api.WithDbAsync(db => db.EmailOutbox.AsNoTracking()
            .Where(mail => mail.EmailType == "RideTaken" || mail.EmailType == "TripReopened")
            .OrderBy(mail => mail.CreatedAtUtc).ThenBy(mail => mail.Recipient)
            .Select(mail => new { mail.Recipient, mail.EmailType, mail.TemplateDataJson }).ToListAsync());
        return [.. mails
            .Select(mail => new Mail(mail.Recipient, mail.EmailType, WebUtility.HtmlDecode(JsonDocument.Parse(mail.TemplateDataJson!).RootElement.GetProperty("htmlBody").GetString()!)))
            .Where(mail => mail.Text.Contains($"{ride.Datum:dd.MM.yyyy}"))];
    }

    [MariaDbFact]
    public async Task WhereTheDispositionAssignsNoDriverTakesARideOrGivesOneBack()
    {
        var driver = await CreateDriverAsync();
        var (open, own) = (await CreateRideAsync(Passenger("Anna")), await CreateRideAsync(Passenger("Berta")));
        await AssertDoneAsync(await TakeAsync(driver, own.Id));
        await SwitchAsync(false);

        try
        {
            Assert.False((await driver.Client.GetFromJsonAsync<InitiativeEinstellungenDto>(SettingsOf(api.Data.InitiativeA)))!.FahrerDuerfenUebernehmen);
            using (var taken = await TakeAsync(driver, open.Id))
            {
                await ApiAssert.StatusAsync(HttpStatusCode.Forbidden, taken);
                Assert.Equal("In deiner Initiative teilt die Disposition die Fahrten ein. Bitte wende dich an sie, wenn du diese Fahrt übernehmen möchtest.",
                    await taken.Content.ReadFromJsonAsync<string>());
            }
            using (var givenBack = await GiveBackAsync(driver, own.Id))
            {
                await ApiAssert.StatusAsync(HttpStatusCode.Forbidden, givenBack);
                Assert.Equal("In deiner Initiative teilt die Disposition die Fahrten ein. Bitte wende dich an sie, wenn du diese Fahrt nicht fahren kannst.",
                    await givenBack.Content.ReadFromJsonAsync<string>());
            }
            Assert.Equal((null, driver.DriverId), ((await ReadRideAsync(open.Id)).FahrerId, (await ReadRideAsync(own.Id)).FahrerId));

            // What they have taken before is still their ride, with everything a driver does in it.
            foreach (var isChecked in new[] { true, false })
                await AssertDoneAsync(await driver.Client.PatchAsJsonAsync($"/api/v1/participants/{own.Teilnehmer[0].Id}/completion", new FahrtTeilnehmerCheckDto(isChecked)));

            // The disposition still assigns the same driver.
            await AssertDoneAsync(await AssignAsync(open.Id, $"driver/{driver.DriverId}"));
        }
        finally
        {
            await SwitchAsync(true);
        }

        await AssertDoneAsync(await GiveBackAsync(driver, own.Id));
        Assert.Null((await ReadRideAsync(own.Id)).FahrerId);
    }

    // Neither a kind of ride nor another request lets a driver in.
    [MariaDbFact]
    public async Task SwitchedOffThereIsNoOtherWayIntoARide()
    {
        var driver = await CreateDriverAsync();
        var (single, theme, tour, series) = (await CreateRideAsync(Passenger("Anna")), await CreateRideAsync(Passenger("Berta")), await CreateRideAsync(Passenger("Carla")), await CreateSeriesAsync(2));
        await SaveAsync(Edit(theme) with { Fahrt = Edit(theme).Fahrt with { Fahrttyp = "theme" } }, theme.Id);
        await SaveAsync(Edit(tour) with { Fahrt = Edit(tour).Fahrt with { Tour = "Vormittag" } }, tour.Id);
        await SwitchAsync(false);

        try
        {
            foreach (var ride in new[] { single, theme, tour, series[0], series[1] })
                await AssertRefusedAsync(HttpStatusCode.Forbidden, "teilt die Disposition die Fahrten ein", await TakeAsync(driver, ride.Id, confirm: true));

            var withDriver = Edit(single) with { Fahrt = Edit(single).Fahrt with { FahrerId = driver.DriverId } };
            var created = Request(NextStart(), Passenger("Dora"));
            created = created with { Fahrt = created.Fahrt with { FahrerId = driver.DriverId } };
            HttpResponseMessage[] answers =
            [
                await driver.Client.PatchAsync($"/api/v1/rides/{single.Id}/driver/{driver.DriverId}", null),
                await driver.Client.PutAsJsonAsync($"/api/v1/rides/{single.Id}", withDriver),
                await driver.Client.PutAsJsonAsync($"/api/v1/rides/{series[0].Id}/series", Edit(series[0]) with { Fahrt = Edit(series[0]).Fahrt with { FahrerId = driver.DriverId } }),
                await driver.Client.PostAsJsonAsync("/api/v1/rides", created),
                await driver.Client.PostAsJsonAsync("/api/v1/ride-series", new CreateFahrtSerieRequest(created.Fahrt, created.Teilnehmer, new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 2))),
                await driver.Client.PutAsJsonAsync(SettingsOf(api.Data.InitiativeA), new InitiativeEinstellungenDto(true))
            ];
            foreach (var answer in answers)
            {
                using (answer)
                    await ApiAssert.StatusAsync(HttpStatusCode.Forbidden, answer);
            }

            Assert.False(await api.WithDbAsync(db => db.Fahrten.AnyAsync(ride => ride.FahrerId == driver.DriverId)));
        }
        finally
        {
            await SwitchAsync(true);
        }

        await AssertDoneAsync(await TakeAsync(driver, theme.Id));
        await AssertDoneAsync(await TakeAsync(driver, tour.Id));
        await AssertDoneAsync(await TakeAsync(driver, series[1].Id));
    }

    // Whoever comes later waits for the disposition to finish and then sees what it has decided.
    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ItAlreadyCountsWhenItIsSwitchedOffAtTheSameMoment(bool isTaking)
    {
        var driver = await CreateDriverAsync();
        var ride = await CreateRideAsync(Passenger("Anna"));
        if (!isTaking)
            await AssertDoneAsync(await TakeAsync(driver, ride.Id));

        try
        {
            var codes = await DuringAsync(
                db => db.Initiativen.Where(initiative => initiative.Id == api.Data.InitiativeA).ExecuteUpdateAsync(set => set.SetProperty(initiative => initiative.FahrerDuerfenUebernehmen, false)),
                _ => [isTaking ? TakeAsync(driver, ride.Id) : GiveBackAsync(driver, ride.Id)],
                SeededApiFixture.SomebodyWaitsAsync);

            Assert.Equal([HttpStatusCode.Forbidden], codes);
            Assert.Equal(isTaking ? null : driver.DriverId, (await ReadRideAsync(ride.Id)).FahrerId);
        }
        finally
        {
            await SwitchAsync(true);
        }
    }

    // Somebody assigns another date of the series, a driver takes this one, and the disposition saves the setting. A driver
    // who already held the initiative while waiting for the series would let all three wait for each other.
    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADateOfASeriesAndTheSettingDoNotBlockEachOther(bool isTaking)
    {
        var driver = await CreateDriverAsync();
        var disposition = await DispatcherAsync();
        var ride = (await CreateSeriesAsync(2))[0];
        if (!isTaking)
            await AssertDoneAsync(await TakeAsync(driver, ride.Id));

        await AssertDoneAsync(await api.WithDbAsync(async db =>
        {
            await using var other = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM FahrtSerien WHERE Id = {ride.SerieId} FOR UPDATE");
            var change = isTaking ? TakeAsync(driver, ride.Id) : GiveBackAsync(driver, ride.Id);
            await SeededApiFixture.SomebodyWaitsAsync(db);

            // It does not have to wait for the driver, and neither does the entry in the log.
            await AssertDoneAsync(await disposition.PutAsJsonAsync(SettingsOf(api.Data.InitiativeA), new InitiativeEinstellungenDto(true)).WaitAsync(TimeSpan.FromSeconds(30)));
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM Initiativen WHERE Id = {api.Data.InitiativeA} LOCK IN SHARE MODE");
            await other.CommitAsync();
            return await change;
        }));

        Assert.Equal(isTaking ? driver.DriverId : null, (await ReadRideAsync(ride.Id)).FahrerId);
    }

    // The same when a date of the series is saved with a new regular passenger, who belongs to the initiative as well.
    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Anforderung", "F02")]
    public async Task ANewRegularPassengerInASeriesAndTheSettingDoNotBlockEachOther(bool isWholeSeries)
    {
        var disposition = await DispatcherAsync();
        var ride = (await CreateSeriesAsync(2))[0];
        var edit = Edit(ride);
        edit = edit with { Teilnehmer = [edit.Teilnehmer[0] with { AlsStammgastSpeichern = true, Adresse = "Testweg 1, 00000 Testort" }] };

        await api.WithDbAsync(async db =>
        {
            await using var other = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM FahrtSerien WHERE Id = {ride.SerieId} FOR UPDATE");
            var change = isWholeSeries
                ? disposition.PutAsJsonAsync($"/api/v1/rides/{ride.Id}/series", new UpdateFahrtSerieRequest(edit.Fahrt, edit.Teilnehmer, false))
                : PutAsync(edit, ride.Id);
            await SeededApiFixture.SomebodyWaitsAsync(db);

            await AssertDoneAsync(await disposition.PutAsJsonAsync(SettingsOf(api.Data.InitiativeA), new InitiativeEinstellungenDto(true)).WaitAsync(TimeSpan.FromSeconds(30)));
            await other.CommitAsync();
            await AssertDoneAsync(await change);
            return true;
        });

        Assert.NotNull((await ReadRideAsync(ride.Id)).Teilnehmer[0].FahrgastId);
    }

    [MariaDbFact]
    public async Task OfTwoDriversAtTheSameMomentOnlyOneTakesTheRide()
    {
        var (first, second) = (await CreateDriverAsync(), await CreateDriverAsync());
        for (var round = 0; round < 5; round++)
        {
            var ride = await CreateRideAsync(Passenger("Anna"));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], await TogetherAsync(TakeAsync(first, ride.Id), TakeAsync(second, ride.Id)));

            Assert.Contains((await ReadRideAsync(ride.Id)).FahrerId, new int?[] { first.DriverId, second.DriverId });
            Assert.Single(await MailsToDispositionAsync(ride), mail => mail.Recipient == TestAccounts.DisponentA.Email);
        }
    }

    // A ride that was given back is open like any other: it stands against nobody, and whoever is first takes it.
    [MariaDbTheory]
    [InlineData("standard", "Offen")]
    [InlineData("theme", "Themenfahrt")]
    public async Task ARideThatIsGivenBackIsOpenAgain(string type, string status)
    {
        var (driver, colleague) = (await CreateDriverAsync(), await CreateDriverAsync());
        var request = Request(NextStart(), Passenger("Anna"));
        async Task<FahrtenDto> PlanAsync(string rideType) => await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides",
            request with { Fahrt = request.Fahrt with { Fahrttyp = rideType, FahrzeugId = await AddVehicleAsync(8) } }));
        var (ride, atTheSameTime) = (await PlanAsync(type), await PlanAsync("standard"));
        await AssertDoneAsync(await TakeAsync(driver, ride.Id));
        await ReadOverlapsAsync(await TakeAsync(driver, atTheSameTime.Id), "Du bist in diesem Zeitraum bereits eingeplant.");

        await AssertDoneAsync(await GiveBackAsync(driver, ride.Id));

        var open = await ReadRideAsync(ride.Id);
        Assert.Equal((null, status), (open.FahrerId, open.Status));
        await AssertDoneAsync(await TakeAsync(driver, atTheSameTime.Id));
        await AssertDoneAsync(await TakeAsync(colleague, ride.Id));
        Assert.Equal((colleague.DriverId, driver.DriverId), ((await ReadRideAsync(ride.Id)).FahrerId, (await ReadRideAsync(atTheSameTime.Id)).FahrerId));
    }

    // On two devices. The second request finds the ride given back already.
    [MariaDbFact]
    public async Task ARideThatIsGivenBackTwiceIsReportedOnce()
    {
        var driver = await CreateDriverAsync();
        for (var round = 0; round < 5; round++)
        {
            var ride = await CreateRideAsync(Passenger("Anna"));
            await AssertDoneAsync(await TakeAsync(driver, ride.Id));

            var codes = await TogetherAsync(GiveBackAsync(driver, ride.Id), GiveBackAsync(driver, ride.Id));

            Assert.Equal(HttpStatusCode.OK, codes[0]);
            Assert.Contains(codes[1], new[] { HttpStatusCode.Forbidden, HttpStatusCode.Conflict });
            Assert.Null((await ReadRideAsync(ride.Id)).FahrerId);
            Assert.Single(await MailsToDispositionAsync(ride), mail => mail.Type == RideEvents.Reopened && mail.Recipient == TestAccounts.DisponentA.Email);
        }
    }

    [MariaDbFact]
    public async Task ANewInitiativeStartsWithItAndKeepsItsChoiceWhenItIsRenamed()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var name = $"Testinitiative {Guid.NewGuid():N}";
        using var created = await admin.PostAsJsonAsync("/api/v1/admin/initiatives", new { name });
        await ApiAssert.StatusAsync(HttpStatusCode.Created, created);
        var id = (await created.Content.ReadFromJsonAsync<InitiativeDetailsDto>())!.Id;
        Assert.True((await admin.GetFromJsonAsync<InitiativeEinstellungenDto>(SettingsOf(id)))!.FahrerDuerfenUebernehmen);

        await AssertDoneAsync(await admin.PutAsJsonAsync(SettingsOf(id), new InitiativeEinstellungenDto(false)));
        await AssertDoneAsync(await admin.PutAsJsonAsync($"/api/v1/admin/initiatives/{id}", new { name = $"{name} neu" }));

        Assert.False((await admin.GetFromJsonAsync<InitiativeEinstellungenDto>(SettingsOf(id)))!.FahrerDuerfenUebernehmen);
    }

    [MariaDbFact]
    public async Task TheDispositionDecidesOnlyForItsOwnInitiative()
    {
        var dispatcher = await DispatcherAsync();
        var other = SettingsOf(api.Data.InitiativeB);

        using var read = await dispatcher.GetAsync(other);
        using var saved = await dispatcher.PutAsJsonAsync(other, new InitiativeEinstellungenDto(false));
        using var nothing = await dispatcher.PutAsJsonAsync(SettingsOf(api.Data.InitiativeA), new { });

        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, read);
        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, saved);
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, nothing);
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        Assert.True((await admin.GetFromJsonAsync<InitiativeEinstellungenDto>(other))!.FahrerDuerfenUebernehmen);

        // The switch of one initiative does not change the other. Its drivers still take rides and give them back.
        var request = Request(NextStart(), Passenger("Anna"));
        var ride = await ReadAnswerAsync(await (await api.ClientAsync(TestAccounts.DisponentB)).PostAsJsonAsync("/api/v1/rides",
            request with { Fahrt = request.Fahrt with { FahrzeugId = api.Data.VehicleB } }));
        await SwitchAsync(false);
        try
        {
            Assert.True((await admin.GetFromJsonAsync<InitiativeEinstellungenDto>(other))!.FahrerDuerfenUebernehmen);
            var driver = await api.ClientAsync(TestAccounts.FahrerB);
            await AssertDoneAsync(await driver.PostAsync($"/api/v1/rides/{ride.Id}/self-registration", null));
            await AssertDoneAsync(await driver.DeleteAsync($"/api/v1/rides/{ride.Id}/self-registration"));
        }
        finally
        {
            await SwitchAsync(true);
        }
    }

    [MariaDbFact]
    [Trait("Anforderung", "F14")]
    public async Task OnlyAChangeOfTheSettingIsInTheLog()
    {
        Task<List<string?>> EntriesAsync() => api.WithDbAsync(db => db.AuditLogs
            .Where(entry => entry.EntityType == "Initiative" && entry.InitiativeId == api.Data.InitiativeA && entry.Action == "Updated")
            .OrderBy(entry => entry.Id).Select(entry => entry.MetadataJson).ToListAsync());
        var before = (await EntriesAsync()).Count;

        await SwitchAsync(true);
        Assert.Equal(before, (await EntriesAsync()).Count);

        await SwitchAsync(false);
        await SwitchAsync(true);
        var entries = (await EntriesAsync())[before..];
        Assert.Equal([false, true], entries.Select(entry => JsonDocument.Parse(entry!).RootElement.GetProperty("driversMayTakeRides").GetBoolean()));
        Assert.All(entries, entry => Assert.Equal("Fahrer übernehmen offene Fahrten", JsonDocument.Parse(entry!).RootElement.GetProperty("changes")[0].GetString()));
    }

    [MariaDbFact]
    public async Task TheDispositionHearsThatARideIsTakenAndGivenBack()
    {
        var driver = await CreateDriverAsync();
        var name = await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == driver.UserId).Select(user => user.Nutzername).SingleAsync());
        var ride = await CreateRideAsync(Passenger("Anna"));

        await AssertDoneAsync(await TakeAsync(driver, ride.Id));
        // Tapped twice.
        await AssertDoneAsync(await TakeAsync(driver, ride.Id));

        var taken = await MailsToDispositionAsync(ride);
        Assert.All(taken, mail => Assert.Equal("RideTaken", mail.Type));
        Assert.Equal(taken.Count, taken.Select(mail => mail.Recipient).Distinct().Count());
        Assert.Contains(TestAccounts.DisponentA.Email, taken.Select(mail => mail.Recipient));
        Assert.DoesNotContain(taken, mail => new[] { driver.Email, TestAccounts.DisponentB.Email, TestAccounts.AdminA.Email, TestAccounts.InaktivA.Email }.Contains(mail.Recipient));
        var text = taken.Single(mail => mail.Recipient == TestAccounts.DisponentA.Email).Text;
        Assert.Contains($"hat {name} selbst übernommen:", text);
        Assert.Contains($"{ride.Datum:dd.MM.yyyy}, 09:00 Uhr", text);
        Assert.Contains("Dabei wurde keine Überschneidung gefunden.", text);
        // The destination can be the address of a passenger.
        Assert.DoesNotMatch("Testziel|Anna|Testgast|Testbemerkung", text);

        await AssertDoneAsync(await GiveBackAsync(driver, ride.Id));

        // One mail each, not one for F12 and another one for F18.
        var givenBack = (await MailsToDispositionAsync(ride))[taken.Count..];
        Assert.Equal(taken.Select(mail => mail.Recipient).Order(), givenBack.Select(mail => mail.Recipient).Order());
        Assert.All(givenBack, mail => Assert.Equal("TripReopened", mail.Type));
        Assert.All(givenBack, mail => Assert.Contains("Der bisherige Fahrer hat sich abgemeldet.", mail.Text));
    }

    // An absence can tell about the health of the driver, so the mail does not name its kind.
    [MariaDbFact]
    public async Task TheMailNamesWhatTheDriverHasConfirmed()
    {
        var driver = await CreateDriverAsync();
        var ride = await CreateRideAsync(Passenger("Anna"));
        await api.WithDbAsync(db =>
        {
            db.Abwesenheiten.Add(new Abwesenheit { FahrerId = driver.DriverId, InitiativeId = api.Data.InitiativeA, Von = ride.Datum, Bis = ride.Datum.AddDays(1), Art = AbwesenheitsArt.Krank });
            return db.SaveChangesAsync();
        });

        await ReadOverlapsAsync(await TakeAsync(driver, ride.Id), "Du bist in diesem Zeitraum abwesend.");
        Assert.Empty(await MailsToDispositionAsync(ride));

        await AssertDoneAsync(await TakeAsync(driver, ride.Id, confirm: true));
        Assert.All(await MailsToDispositionAsync(ride), mail =>
        {
            Assert.Contains("Achtung, in dieser Zeit war schon eingetragen: eine Abwesenheit dieses Fahrers.", mail.Text);
            Assert.DoesNotContain("Krank", mail.Text);
        });
        Assert.NotEmpty(await MailsToDispositionAsync(ride));
    }

    [MariaDbFact]
    public async Task WhoPlansAndDrivesGetsNoMailAboutTheOwnRide()
    {
        var planner = await CreateDriverAsync(AuthUtils.DisponentRole);
        var ride = await CreateRideAsync(Passenger("Anna"));

        await AssertDoneAsync(await TakeAsync(planner, ride.Id));
        await AssertDoneAsync(await GiveBackAsync(planner, ride.Id));

        var recipients = (await MailsToDispositionAsync(ride)).Select(mail => mail.Recipient).ToList();
        Assert.Contains(TestAccounts.DisponentA.Email, recipients);
        Assert.DoesNotContain(planner.Email, recipients);
    }

    // The disposition knows what it has done itself.
    [MariaDbFact]
    public async Task AnAssignmentByTheDispositionIsNoNewsForIt()
    {
        var driver = await CreateDriverAsync();
        var ride = await CreateRideAsync(Passenger("Anna"));

        await AssertDoneAsync(await AssignAsync(ride.Id, $"driver/{driver.DriverId}"));

        Assert.Empty(await MailsToDispositionAsync(ride));
    }

    // Whoever drives and plans saves the setting while somebody else corrects their phone number. The one has the account
    // and needs the initiative, the other needs both as well, for the entry in the log.
    [MariaDbFact]
    [Trait("Anforderung", "P6")]
    public async Task ContactDataAndTheSettingAreSavedAtTheSameTime()
    {
        var (user, driver) = await AddDriverAsync();

        Assert.Equal([HttpStatusCode.OK], await DuringAsync(
            db => db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {user} LOCK IN SHARE MODE"),
            admin => [admin.PutAsJsonAsync($"/api/v1/drivers/{driver}", new UpdateFahrerRequest("+49 000 222", null, null, null, null))],
            db => db.Database.ExecuteSqlAsync($"SELECT Id FROM Initiativen WHERE Id = {api.Data.InitiativeA} FOR UPDATE")));

        Assert.Equal("+49 000 222", await api.WithDbAsync(db => db.Benutzer.Where(item => item.Id == user).Select(item => item.Telefonnummer).SingleAsync()));
    }

    [MariaDbFact]
    public async Task ARideIsTakenEvenIfTheDispositionCannotBeTold()
    {
        var driver = await CreateDriverAsync();
        // Not the dispatcher of the other tests: after a failure the server waits a minute before it writes to them again.
        var dispatcher = await api.CreateExtraAccountAsync();
        var ride = await CreateRideAsync(Passenger("Anna"));

        await AssertDoneAsync(await api.WithoutMailToAsync(dispatcher.Email, () => TakeAsync(driver, ride.Id)));

        Assert.Equal(driver.DriverId, (await ReadRideAsync(ride.Id)).FahrerId);
        Assert.DoesNotContain(dispatcher.Email, (await MailsToDispositionAsync(ride)).Select(mail => mail.Recipient));
        Assert.Equal(1, await api.WithDbAsync(db => db.EmailOutbox.CountAsync(mail => mail.Recipient == driver.Email && mail.EmailType == "TripSelfRegistered")));
    }
}
