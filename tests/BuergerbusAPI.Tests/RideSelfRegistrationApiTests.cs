using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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
            .Where(mail => mail.EmailType == RideEvents.Taken || mail.EmailType == RideEvents.Reopened)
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

        // The switch of one initiative does not change the other.
        await SwitchAsync(false);
        try
        {
            Assert.True((await admin.GetFromJsonAsync<InitiativeEinstellungenDto>(other))!.FahrerDuerfenUebernehmen);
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
        Assert.Contains($"in der Initiative Testinitiative A hat sich {name} selbst eingetragen für:", text);
        Assert.Contains($"{ride.Datum:dd.MM.yyyy}, 09:00 Uhr", text);
        Assert.Contains("Beim Übernehmen wurde keine Überschneidung gefunden.", text);
        // Where the ride goes can be the home of a passenger.
        Assert.DoesNotMatch("Anna|Testgast|Testbemerkung|Testziel", text);

        await AssertDoneAsync(await GiveBackAsync(driver, ride.Id));

        // The message of F12 that the ride needs a driver again, and no second one about the same.
        var givenBack = (await MailsToDispositionAsync(ride)).Skip(taken.Count).ToList();
        Assert.Equal(taken.Select(mail => mail.Recipient).Order(), givenBack.Select(mail => mail.Recipient).Order());
        Assert.All(givenBack, mail => Assert.Equal(RideEvents.Reopened, mail.Type));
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
            Assert.Contains("Achtung, in dieser Zeit ist schon eingetragen: eine Abwesenheit dieses Fahrers.", mail.Text);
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

    [MariaDbFact]
    public async Task ARideIsTakenEvenIfTheDispositionCannotBeTold()
    {
        var (driver, (_, dispatcher)) = (await CreateDriverAsync(), await api.CreateExtraAccountAsync());
        // Tomorrow is urgent, so the mail is made at once and fails while the ride is being taken.
        var ride = await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides?confirmOverlaps=true", Request(RideTimes.LocalNow().Date.AddDays(1).AddHours(9), Passenger("Anna"))));

        await AssertDoneAsync(await api.WithoutMailToAsync(dispatcher, () => TakeAsync(driver, ride.Id)));

        Assert.Equal(driver.DriverId, (await ReadRideAsync(ride.Id)).FahrerId);
        Assert.Equal(1, await api.WithDbAsync(db => db.EmailOutbox.CountAsync(mail => mail.Recipient == driver.Email && mail.EmailType == "TripSelfRegistered")));
        Assert.DoesNotContain(await MailsToDispositionAsync(ride), mail => mail.Recipient == dispatcher);

        // It is not lost. After a failure the next attempt waits a minute.
        await api.Host.Services.GetRequiredService<MailBundleService>().SendDueAsync(DateTime.UtcNow + MailBundleService.Interval + TimeSpan.FromMinutes(2));
        Assert.Single(await MailsToDispositionAsync(ride), mail => mail.Recipient == dispatcher);
    }
}
