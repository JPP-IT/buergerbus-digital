using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>Mails somebody has deselected in the profile are not sent to them (F12.4), and nothing else is missing.</summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F12")]
public sealed class MailSelectionDeliveryApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    private const Mailarten Everything = (Mailarten)255;

    // Every mail a driver can get, in the order in which it comes about below.
    private static readonly string[] DriverMails =
        ["TripDriverAssigned", "TripUpdated", "TripDriverRemoved", "TripSelfRegistered", "TripDriverAssigned", "TripChangedShortNotice", "TripCancelled"];

    [MariaDbTheory]
    [InlineData(null)]
    [InlineData("NeueFahrten", "TripDriverAssigned")]
    [InlineData("EigeneAnmeldungen", "TripSelfRegistered")]
    [InlineData("Aenderungen", "TripUpdated")]
    [InlineData("KurzfristigeAenderungen", "TripChangedShortNotice")]
    [InlineData("Absagen", "TripCancelled", "TripDriverRemoved")]
    public async Task ADriverGetsEverythingButWhatTheyHaveDeselected(string? kind, params string[] missing)
    {
        var (user, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var driver = await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == user).Select(item => item.Id).SingleAsync());
        var client = await api.LoginAsync(email, SeededApiFixture.Password);
        if (kind is not null)
            await ChooseAsync(client, kind, false);

        await LetEverythingHappenAsync(client, driver);

        string[] expected = [.. DriverMails.Where(type => !missing.Contains(type))];
        Assert.Equal(expected, await TypesAsync(email));
        // Not even as prepared: the administration would see a message that nobody gets.
        Assert.Equal(expected.Length, await api.WithDbAsync(db => db.NotificationRecipients.CountAsync(recipient => recipient.UserId == user)));

        if (kind is null)
            return;
        await ChooseAsync(client, kind, true);
        await LetEverythingHappenAsync(client, driver);
        expected = [.. expected, .. DriverMails];
        Assert.Equal(expected, await TypesAsync(email));
    }

    [MariaDbFact]
    public async Task TheDispositionGetsOnlyWhatEachOfThemHasChosen()
    {
        var (all, noDriver, noRental, notTaken) = (await api.CreateExtraAccountAsync(), await api.CreateExtraAccountAsync(), await api.CreateExtraAccountAsync(), await api.CreateExtraAccountAsync());
        await ChooseAsync(await api.LoginAsync(noDriver.Email, SeededApiFixture.Password), "FahrerGesucht", false);
        await ChooseAsync(await api.LoginAsync(noRental.Email, SeededApiFixture.Password), "Mietanfragen", false);
        await ChooseAsync(await api.LoginAsync(notTaken.Email, SeededApiFixture.Password), "Uebernahmen", false);

        await LoseADriverAsync();
        await AskForAVehicleAsync();
        await OkAsync(await RegisterAsync((await CreateRideAsync(Passenger("Anna"))).Id));

        Assert.Equal(["TripReopened", "RentalRequestReceived", "RideTaken"], await TypesAsync(all.Email));
        Assert.Equal(["RentalRequestReceived", "RideTaken"], await TypesAsync(noDriver.Email));
        Assert.Equal(["TripReopened", "RideTaken"], await TypesAsync(noRental.Email));
        Assert.Equal(["TripReopened", "RentalRequestReceived"], await TypesAsync(notTaken.Email));
    }

    // They are still responsible and see it in the application. The administration is there for initiatives without anybody.
    [MariaDbFact]
    public async Task TheAdministrationIsNotToldInstead()
    {
        var before = await TypesAsync(TestAccounts.AdminA.Email);
        await WithSelectionAsync(user => user.InitiativeId == api.Data.InitiativeA && user.BenutzerRollen.Any(role => role.Rolle!.Rollenname == AuthUtils.DisponentRole), async () =>
        {
            var mails = await api.WithDbAsync(db => db.EmailOutbox.CountAsync(mail => mail.EmailType == "TripReopened"));
            await LoseADriverAsync();
            Assert.Equal(mails, await api.WithDbAsync(db => db.EmailOutbox.CountAsync(mail => mail.EmailType == "TripReopened")));
        });

        Assert.Equal(before, await TypesAsync(TestAccounts.AdminA.Email));
    }

    // Whatever is stored for the account, also by mistake.
    [MariaDbFact]
    public async Task WhatNobodyCanDoWithoutAlwaysComes()
    {
        var (guest, invited) = (await api.CreateExtraAccountAsync(AuthUtils.GastRole), await api.InviteAsync());
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == guest.Id || user.Id == invited.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.AbgewaehlteMails, Everything)));
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        using (var again = await admin.PostAsync($"/api/v1/users/{invited.Id}/invitation", null))
            await ApiAssert.StatusAsync(HttpStatusCode.NoContent, again);
        Assert.Equal(["UserCreated", "UserCreated"], await TypesAsync(invited.Email));

        var client = await api.LoginAsync(guest.Email, SeededApiFixture.Password);
        foreach (var decision in new[] { "accept", "reject" })
            await DecideAsync(await AskForAVehicleAsync(client), decision);
        var rental = await api.WithDbAsync(db => db.Mietanfragen.Where(request => request.GastId == guest.Id && request.FahrtId != null).Select(request => request.FahrtId).SingleAsync());
        await OkAsync(await (await DispatcherAsync()).DeleteAsync($"/api/v1/rides/{rental}"));
        using (var broadcast = await admin.PostAsJsonAsync("/api/v1/admin/broadcast-emails", new { subject = "Test", message = "Test", type = "GeneralInfo", initiativeIds = new[] { api.Data.InitiativeA } }))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, broadcast);
        using (var forgotten = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(guest.Email)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, forgotten);

        Assert.Equal(["RentalRequestAccepted", "RentalRequestRejected", "RentalRequestCancelled", "GeneralInfo", "PasswordReset"], await TypesAsync(guest.Email));
    }

    // Nobody gets a mail that is switched off for everybody, although they have not deselected it.
    [MariaDbFact]
    [Trait("Anforderung", "F18")]
    public async Task TheSettingsOfTheAdministrationComeFirst()
    {
        var (user, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var driver = await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == user).Select(item => item.Id).SingleAsync());
        var client = await api.LoginAsync(email, SeededApiFixture.Password);
        await ChooseAsync(client, "Absagen", false);
        var dispatcher = await api.CreateExtraAccountAsync();

        await SwitchAsync(false);
        try
        {
            await LetEverythingHappenAsync(client, driver);
        }
        finally
        {
            await SwitchAsync(true);
        }

        Assert.Equal(["TripUpdated", "TripChangedShortNotice"], await TypesAsync(email));
        // Both switches are about mails to the driver. The disposition still hears who takes a ride (F18).
        Assert.Equal(["TripReopened", "RideTaken"], await TypesAsync(dispatcher.Email));

        Task<bool> SwitchAsync(bool isOn) => api.WithScopeAsync(async services =>
        {
            var settings = services.GetRequiredService<SystemSettingsService>();
            await settings.UpdateAsync(SystemSettingsService.ToDto(await settings.ReadAsync()) with { EnableDriverAssignmentEmails = isOn, EnableSelfRegistrationEmails = isOn }, 0, CancellationToken.None);
            return true;
        });
    }

    // Entered, changed, taken out, entered by themselves and, for a ride of tomorrow, changed at short notice and cancelled.
    private async Task LetEverythingHappenAsync(HttpClient client, int driver)
    {
        var ride = await PlanAsync(NextStart(), driver);
        ride = await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Startzeit = ride.Startzeit.AddMinutes(-30) } }, ride.Id);
        ride = await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrerId = null } }, ride.Id);
        await OkAsync(await client.PostAsync($"/api/v1/rides/{ride.Id}/self-registration", null));

        var soon = await PlanAsync(RideTimes.LocalNow().Date.AddDays(1).AddHours(9), driver, await AddVehicleAsync(8));
        await OkAsync(await AddAsync(soon.Id, Passenger("Berta")));
        await OkAsync(await DeleteAsync(soon.Id));
    }

    private async Task LoseADriverAsync()
    {
        var ride = await PlanAsync(NextStart(), (await AddDriverAsync()).Driver);
        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrerId = null } }, ride.Id, TestAccounts.DisponentA);
    }

    private async Task<FahrtenDto> PlanAsync(DateTime start, int driver, int? vehicle = null)
    {
        var request = Request(start, Passenger("Anna"));
        request = request with { Fahrt = request.Fahrt with { FahrerId = driver, FahrzeugId = vehicle ?? api.Data.VehicleA } };
        var ride = await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides?confirmOverlaps=true", request));
        return await ReadRideAsync(ride.Id);
    }

    private async Task<int> AskForAVehicleAsync(HttpClient? guest = null)
    {
        guest ??= await api.LoginAsync((await api.CreateExtraAccountAsync(AuthUtils.GastRole)).Email, SeededApiFixture.Password);
        // A vehicle of its own each time, so all of them can be on the same day.
        var start = RideTimes.LocalNow().Date.AddDays(10).AddHours(9);
        using var response = await guest.PostAsJsonAsync("/api/v1/rental-requests",
            new CreateMietanfrageRequest(await AddVehicleAsync(8), start, start.AddHours(8), "Vereinsausflug", 8, "Testverein", null, "+49 000 100", null));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<MietanfrageDto>())!.Id;
    }

    private async Task DecideAsync(int request, string decision)
        => await OkAsync(await (await DispatcherAsync()).PostAsJsonAsync($"/api/v1/rental-requests/{request}/{decision}", new { }));

    private static async Task ChooseAsync(HttpClient client, string kind, bool isWanted)
        => await OkAsync(await client.PutAsJsonAsync("/api/v1/users/me/mail-settings", new UpdateMailEinstellungenRequest(new() { [kind] = isWanted })));

    // For the time of the action nobody of them wants any mail.
    private async Task WithSelectionAsync(System.Linq.Expressions.Expression<Func<Benutzer, bool>> who, Func<Task> action)
    {
        var ids = await api.WithDbAsync(db => db.Benutzer.Where(who).Select(user => user.Id).ToListAsync());
        await SetAsync(Everything);
        try
        {
            await action();
        }
        finally
        {
            await SetAsync(Mailarten.Keine);
        }

        Task<int> SetAsync(Mailarten deselected) => api.WithDbAsync(db => db.Benutzer.Where(user => ids.Contains(user.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.AbgewaehlteMails, deselected)));
    }

    private static async Task OkAsync(HttpResponseMessage response)
    {
        using (response)
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
    }

    private async Task<string[]> TypesAsync(string email)
        => [.. await api.WithDbAsync(db => db.EmailOutbox.Where(mail => mail.Recipient == email).OrderBy(mail => mail.CreatedAtUtc).Select(mail => mail.EmailType).ToListAsync())];
}
