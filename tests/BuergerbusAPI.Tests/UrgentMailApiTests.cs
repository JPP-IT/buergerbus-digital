using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>An urgent mail leaves before all others (F12.5). Which ones are urgent is in <see cref="MailUrgency"/>.</summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F12")]
public sealed class UrgentMailApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    // Always within the next 48 hours, whatever the time is now.
    private static DateTime Tomorrow() => InDays(1);

    private static DateTime InDays(int days) => RideTimes.LocalNow().Date.AddDays(days).AddHours(9);

    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMailAboutARideIsUrgentWhenItBeginsSoon(bool isSoon)
    {
        var (driver, dispatcher) = (await AddDriverWithMailAsync(), await api.CreateExtraAccountAsync());
        var client = await api.LoginAsync(driver.Email, SeededApiFixture.Password);
        var id = (await PlanAsync(isSoon ? Tomorrow() : NextStart(), null)).Id;

        // Read after each step, because a later urgent mail takes the older ones to the same person along.
        var mails = new List<(string Type, bool IsUrgent)>();
        async Task ReadLatestAsync() => mails.Add((await MailsAsync(driver.Email))[^1]);

        await OkAsync(await client.PostAsync($"/api/v1/rides/{id}/self-registration", null));
        await ReadLatestAsync();
        var ride = await ReadRideAsync(id);
        ride = await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Startzeit = ride.Startzeit.AddMinutes(-30) } }, id);
        await ReadLatestAsync();
        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrerId = null } }, id);
        await ReadLatestAsync();
        await OkAsync(await AssignAsync(id, $"driver/{driver.Id}"));
        await ReadLatestAsync();
        await OkAsync(await DeleteAsync(id));
        await ReadLatestAsync();

        Assert.Equal(
            [("TripSelfRegistered", isSoon), (isSoon ? "TripChangedShortNotice" : "TripUpdated", isSoon), ("TripDriverRemoved", isSoon), ("TripDriverAssigned", isSoon), ("TripCancelled", isSoon)], mails);
        Assert.Equal([("RideTaken", isSoon), ("TripReopened", isSoon)], await MailsAsync(dispatcher.Email));
    }

    // One mail for all dates. The first of them cannot wait, so none of them does.
    [MariaDbTheory]
    [InlineData(1, true)]
    [InlineData(10, false)]
    public async Task OneRideThatBeginsSoonIsEnoughForASeries(int firstDay, bool isUrgent)
    {
        var driver = await AddDriverWithMailAsync();
        var request = Request(InDays(firstDay), Passenger("Anna"));
        request = request with { Fahrt = request.Fahrt with { FahrerId = driver.Id, FahrzeugId = await AddVehicleAsync(8) } };

        await OkAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/ride-series",
            new CreateFahrtSerieRequest(request.Fahrt, request.Teilnehmer, new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 8))));

        Assert.Equal([("TripDriverAssigned", isUrgent)], await MailsAsync(driver.Email));
    }

    // The disposition has time for a request, unless the rental begins soon. The guest waits for every answer.
    [MariaDbTheory]
    [InlineData(1, true)]
    [InlineData(10, false)]
    public async Task ARentalRequestIsUrgentForTheDispositionWhenItBeginsSoon(int day, bool isUrgent)
    {
        var (dispatcher, guest) = (await api.CreateExtraAccountAsync(), await api.CreateExtraAccountAsync(AuthUtils.GastRole));
        var client = await api.LoginAsync(guest.Email, SeededApiFixture.Password);

        var rental = (await DecideAsync(await AskAsync(client, InDays(day)), "accept")).FahrtId!.Value;
        await DecideAsync(await AskAsync(client, InDays(day)), "reject");
        await OkAsync(await DeleteAsync(rental));

        Assert.Equal([("RentalRequestReceived", isUrgent), ("RentalRequestReceived", isUrgent)], await MailsAsync(dispatcher.Email));
        Assert.Equal([("RentalRequestAccepted", true), ("RentalRequestRejected", true), ("RentalRequestCancelled", true)], await MailsAsync(guest.Email));
    }

    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task WhatSomebodyWaitsForIsUrgentAndABroadcastIsNot()
    {
        var (invited, guest, tester) = (await api.InviteAsync(), await api.CreateExtraAccountAsync(AuthUtils.GastRole), $"test-{Guid.NewGuid():N}@example.invalid");
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        await BroadcastAsync("Rundmail");
        using (var client = api.CreateAnonymousClient())
            await OkAsync(await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(guest.Email)));
        await OkAsync(await admin.PostAsJsonAsync("/api/v1/admin/email/templates/TripUpdated/test-send", new TestMailRequest(tester)));

        Assert.Equal(("UserCreated", true), (await MailsAsync(invited.Email))[0]);
        Assert.Equal([("GeneralInfo", false), ("PasswordReset", true)], await MailsAsync(guest.Email));
        Assert.Equal([("Test:TripUpdated", true)], await MailsAsync(tester));
    }

    // Something that happens when the ride is over. The disposition can enter a driver afterwards, and drivers themselves.
    [MariaDbFact]
    public async Task AMailAboutARideThatIsOverIsNotUrgent()
    {
        var driver = await AddDriverWithMailAsync();
        var client = await api.LoginAsync(driver.Email, SeededApiFixture.Password);
        var entered = await PlanAsync(InDays(-3), driver.Id);
        var open = await PlanAsync(InDays(-3), null);

        await OkAsync(await client.PostAsync($"/api/v1/rides/{open.Id}/self-registration?confirmOverlaps=true", null));

        Assert.NotEqual(entered.Id, open.Id);
        Assert.Equal([("TripDriverAssigned", false), ("TripSelfRegistered", false)], await MailsAsync(driver.Email));
    }

    // The broadcast was there first.
    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task AnUrgentMailOvertakesABroadcast()
    {
        var (_, ride) = await OnlyABroadcastWaitsAsync();
        await OkAsync(await DeleteAsync(ride.Id));

        Assert.Equal([$"Fahrt abgesagt: {ride.Datum:dd.MM.yyyy}", "Rundmail"], (await SendAsync(2)).Select(mail => mail.Subject));
    }

    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task AnUrgentMailDoesNotWaitUntilABroadcastIsThrough()
    {
        var (_, ride) = await OnlyABroadcastWaitsAsync();

        var sent = await SendAsync(3, duringTheFirst: async () => await OkAsync(await DeleteAsync(ride.Id)));

        Assert.Equal(["Rundmail", $"Fahrt abgesagt: {ride.Datum:dd.MM.yyyy}", "Rundmail"], sent.Select(mail => mail.Subject));
    }

    // Whoever gets two mails about a ride believes the last one. So the older one is not overtaken.
    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task TheMailsToOnePersonKeepTheirOrder()
    {
        var (driver, _) = await OnlyABroadcastWaitsAsync();
        var (wrongDay, rightDay, other) = (InDays(20), InDays(1).AddHours(5), await AddDriverWithMailAsync());

        var ride = await PlanAsync(wrongDay, driver.Id);
        await PlanAsync(wrongDay, other.Id);
        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Datum = rightDay.Date, Startzeit = rightDay, Endzeit = rightDay.AddHours(2) }, Teilnehmer = [Passenger("Anna") with { Startzeit = rightDay }] }, ride.Id);

        Assert.Equal(
            [(driver.Email, $"Neue Fahrt am {wrongDay:dd.MM.yyyy}"), (driver.Email, $"Kurzfristig geändert: deine Fahrt am {rightDay:dd.MM.yyyy}")],
            await SendAsync(2));
        // Nobody else is preferred, and of the broadcast the driver gets their mail with the others.
        Assert.Equal([("TripDriverAssigned", false)], await MailsAsync(other.Email));
        Assert.Equal([("GeneralInfo", false)], await MailsAsync(driver.Email));
    }

    // With a ride of tomorrow, whose driver knows it already.
    private async Task<((int Id, string Email) Driver, FahrtenDto Ride)> OnlyABroadcastWaitsAsync()
    {
        var driver = await AddDriverWithMailAsync();
        var ride = await PlanAsync(Tomorrow(), driver.Id);
        await api.WithDbAsync(db => db.EmailOutbox.ExecuteDeleteAsync());
        await BroadcastAsync("Rundmail");
        Assert.True(await api.WithDbAsync(db => db.EmailOutbox.CountAsync()) > 3);
        return (driver, ride);
    }

    // The limit of the mail server lets through no more than these.
    private async Task<(string To, string Subject)[]> SendAsync(int count, Func<Task>? duringTheFirst = null)
    {
        await SetMailsPerMinuteAsync(count);
        // As if what has been sent before was longer than a minute ago.
        await api.WithDbAsync(db => db.EmailOutbox.ExecuteUpdateAsync(set => set.SetProperty(mail => mail.ProcessingStartedAtUtc, (DateTime?)null)));
        try
        {
            var server = new RecordingMailServer(duringTheFirst);
            await using var host = api.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<IEmailService>(server)));
            using var worker = new EmailBackgroundWorker(host.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<EmailBackgroundWorker>.Instance) { Interval = TimeSpan.FromMilliseconds(20) };
            await worker.StartAsync(CancellationToken.None);
            for (var watch = Stopwatch.StartNew(); await api.WithDbAsync(db => db.EmailOutbox.CountAsync(mail => mail.Status == "Sent")) < count; await Task.Delay(50))
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), "Der Mailversand hat die Mails nicht verschickt.");
            await worker.StopAsync(CancellationToken.None);
            return [.. server.Sent];
        }
        finally
        {
            await SetMailsPerMinuteAsync(100);
        }
    }

    private async Task<FahrtenDto> PlanAsync(DateTime start, int? driver)
    {
        var request = Request(start, Passenger("Anna"));
        request = request with { Fahrt = request.Fahrt with { FahrerId = driver, FahrzeugId = await AddVehicleAsync(8) } };
        var ride = await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides?confirmOverlaps=true", request));
        return await ReadRideAsync(ride.Id);
    }

    private async Task BroadcastAsync(string subject)
        => await OkAsync(await (await api.ClientAsync(TestAccounts.AdminA)).PostAsJsonAsync("/api/v1/admin/broadcast-emails",
            new { subject, message = "Test", type = "GeneralInfo", everybody = true, initiativeIds = new[] { api.Data.InitiativeA } }));

    private Task<bool> SetMailsPerMinuteAsync(int count) => api.WithScopeAsync(async services =>
    {
        var settings = services.GetRequiredService<SystemSettingsService>();
        await settings.UpdateAsync(SystemSettingsService.ToDto(await settings.ReadAsync()) with { MaxEmailsPerMinute = count }, 0, CancellationToken.None);
        return true;
    });

    private async Task<(int Id, string Email)> AddDriverWithMailAsync()
    {
        var (user, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        return (await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == user).Select(item => item.Id).SingleAsync()), email);
    }

    private async Task<int> AskAsync(HttpClient guest, DateTime start)
    {
        using var response = await guest.PostAsJsonAsync("/api/v1/rental-requests",
            new CreateMietanfrageRequest(await AddVehicleAsync(8), start, start.AddHours(8), "Vereinsausflug", 8, "Testverein", null, "+49 000 100", null));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<MietanfrageDto>())!.Id;
    }

    private async Task<MietanfrageDto> DecideAsync(int request, string decision)
    {
        using var response = await (await DispatcherAsync()).PostAsJsonAsync($"/api/v1/rental-requests/{request}/{decision}", new { });
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<MietanfrageDto>())!;
    }

    private static async Task OkAsync(HttpResponseMessage response)
    {
        using (response)
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
    }

    private async Task<(string Type, bool IsUrgent)[]> MailsAsync(string email)
        => [.. (await api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().Where(mail => mail.Recipient == email).OrderBy(mail => mail.CreatedAtUtc).ToListAsync()))
            .Select(mail => (mail.EmailType, mail.IsUrgent))];

    private sealed class RecordingMailServer(Func<Task>? duringTheFirst) : IEmailService
    {
        public ConcurrentQueue<(string To, string Subject)> Sent { get; } = [];

        public async Task SendEmailAsync(string to, string subject, string htmlBody, CancellationToken ct)
        {
            Sent.Enqueue((to, subject));
            if (Sent.Count == 1 && duringTheFirst is not null)
                await duringTheFirst();
        }
    }
}
