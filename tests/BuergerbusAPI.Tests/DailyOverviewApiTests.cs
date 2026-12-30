using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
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

/// <summary>The overview of a day comes at the time somebody has chosen in the profile (F12.7).</summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F12")]
public sealed class DailyOverviewApiTests(SeededApiFixture fixture) : MailApiTests(fixture)
{
    private const string Url = "/api/v1/users/me/mail-settings";

    [MariaDbFact]
    public async Task ItComesAtTheChosenTimeAndOnlyOnce()
    {
        var driver = await AddDriverWithMailAsync();
        await ChooseAsync(driver.Email, "07:30");
        var ride = await PlanAsync(NextStart(), driver.Driver);
        await ForgetMailsAsync();

        await SendAsync(ride.Datum.AddHours(7).AddMinutes(29));
        Assert.Empty(await MailsAsync(driver.Email));

        await SendAsync(ride.Datum.AddHours(7).AddMinutes(30));
        await SendAsync(ride.Datum.AddHours(7).AddMinutes(31));
        await SendAsync(ride.Datum.AddHours(11));
        var mail = Assert.Single(await MailsAsync(driver.Email));
        var vehicle = await api.WithDbAsync(db => db.Fahrzeuge.SingleAsync(item => item.Id == ride.FahrzeugId));
        Assert.Equal(("DailyOverview", $"Tagesübersicht für {DailyOverview.NameOf(ride.Datum)}", false), (mail.Type, mail.Subject, mail.IsUrgent));
        AssertInOrder(mail.Text, "<strong>▸ Deine Fahrten: 1</strong>", $"09:00 bis 11:00 Uhr: Testbus ({vehicle.Kennzeichen}), 1 Fahrgast");
        // Nothing that is about the passengers, and the destination can be the address of one.
        Assert.DoesNotMatch("Anna|Testgast|Testziel|Abholstelle|000 100|Testbemerkung|Testfahrt", mail.Text);
        Assert.DoesNotContain("Initiative", mail.Text);

        // Nothing is planned on the day after, but on the next one.
        var next = await PlanAsync(ride.Startzeit.AddDays(2), driver.Driver);
        await ForgetMailsAsync();
        await SendAsync(ride.Datum.AddDays(1).AddHours(7).AddMinutes(30));
        Assert.Empty(await MailsAsync(driver.Email));
        await SendAsync(next.Datum.AddHours(7).AddMinutes(30));
        Assert.Equal($"Tagesübersicht für {DailyOverview.NameOf(next.Datum)}", Assert.Single(await MailsAsync(driver.Email)).Subject);
    }

    // The form stores the next day as the last one of both.
    [MariaDbFact]
    public async Task WhatEndsAroundMidnightBelongsToTheDayItStarts()
    {
        var (initiative, vehicle) = await AddInitiativeAsync();
        var planner = await AddMemberAsync(initiative, AuthUtils.DisponentRole);
        await ChooseAsync(planner.Email, "18:00");
        var day = NextStart().Date;
        await AddRideAsync(initiative, day.AddHours(22), ride => { ride.DatumBis = day.AddDays(1); ride.Endzeit = day.AddDays(1).AddMinutes(30); });
        await AddRideAsync(initiative, day.AddHours(8), ride => { ride.Fahrttyp = "Vermietung"; ride.FahrzeugId = vehicle; ride.DatumBis = day.AddDays(1); ride.Endzeit = day.AddDays(1); });

        await SendAsync(day.AddDays(-1).AddHours(18));
        await SendAsync(day.AddHours(18));

        var mail = Assert.Single(await MailsAsync(planner.Email));
        Assert.Equal($"Tagesübersicht für {DailyOverview.NameOf(day)}", mail.Subject);
        AssertInOrder(mail.Text, "▸ Fahrten der Initiative: 2, davon 1 ohne Fahrer", $"Vermietung am {day:dd.MM.yyyy} von 08:00 bis 00:00 Uhr", "22:00 bis 00:30 Uhr");
    }

    [MariaDbFact]
    public async Task FromNoonOnItIsAboutTheNextDay()
    {
        var driver = await AddDriverWithMailAsync();
        await ChooseAsync(driver.Email, "18:00");
        var ride = await PlanAsync(NextStart(), driver.Driver);
        await ForgetMailsAsync();

        await SendAsync(ride.Datum.AddDays(-1).AddHours(18));

        Assert.Equal($"Tagesübersicht für {DailyOverview.NameOf(ride.Datum)}", Assert.Single(await MailsAsync(driver.Email)).Subject);
    }

    // Existing accounts have chosen nothing, and somebody can switch it off again.
    [MariaDbFact]
    public async Task WithoutAChoiceThereIsNone()
    {
        var (never, off) = (await AddDriverWithMailAsync(), await AddDriverWithMailAsync());
        await ChooseAsync(off.Email, "07:00");
        await ChooseAsync(off.Email, null);
        var day = NextStart();
        await PlanAsync(day, never.Driver);
        await PlanAsync(day, off.Driver);
        await ForgetMailsAsync();

        await SendAsync(day.Date.AddHours(7));

        Assert.Empty(await MailsAsync(never.Email));
        Assert.Empty(await MailsAsync(off.Email));
        Assert.Equal(new TagesuebersichtDto(null), await ReadAsync(never.Email));
        Assert.Equal(new TagesuebersichtDto(null), await ReadAsync(off.Email));
    }

    [MariaDbFact]
    public async Task OnADayWithoutAnythingThereIsNone()
    {
        var driver = await AddDriverWithMailAsync();
        await ChooseAsync(driver.Email, "07:00");
        var day = NextStart().Date;
        await AddRideAsync(api.Data.InitiativeA, day.AddHours(9), ride => { ride.FahrerId = driver.Driver; ride.Status = "Gespeichert"; });
        await AddRideAsync(api.Data.InitiativeA, day.AddHours(9), ride => { ride.FahrerId = driver.Driver; ride.Status = "Storniert"; });
        await AddRideAsync(api.Data.InitiativeA, day.AddHours(9), ride => { ride.FahrerId = driver.Driver; ride.Status = "Abgeschlossen"; });
        await AddRideAsync(api.Data.InitiativeA, day.AddDays(1).AddHours(9), ride => ride.FahrerId = driver.Driver);

        await SendAsync(day.AddHours(7));

        Assert.Empty(await MailsAsync(driver.Email));
    }

    // The server was away over noon. It is still about today, but only about what is left of it.
    [MariaDbFact]
    public async Task AfterAnOutageItIsStillAboutTheSameDay()
    {
        var driver = await AddDriverWithMailAsync();
        await ChooseAsync(driver.Email, "11:00");
        var day = NextStart().Date;
        foreach (var start in new[] { day.AddHours(9), day.AddHours(16), day.AddDays(1).AddHours(17) })
            await AddRideAsync(api.Data.InitiativeA, start, ride => ride.FahrerId = driver.Driver);

        await SendAsync(day.AddHours(13));

        var mail = Assert.Single(await MailsAsync(driver.Email));
        Assert.Equal($"Tagesübersicht für {DailyOverview.NameOf(day)}", mail.Subject);
        AssertInOrder(mail.Text, "▸ Deine Fahrten: 1", "16:00 Uhr");
        Assert.DoesNotMatch("09:00|17:00", mail.Text);
    }

    // Whoever is entered in a ride later gets a mail about it anyway.
    [MariaDbFact]
    public async Task WhatIsPlannedAfterAnEmptyOverviewBringsNoLateOne()
    {
        var driver = await AddDriverWithMailAsync();
        await ChooseAsync(driver.Email, "07:00");
        var day = NextStart().Date;

        await SendAsync(day.AddHours(7));
        await AddRideAsync(api.Data.InitiativeA, day.AddHours(16), ride => ride.FahrerId = driver.Driver);
        await SendAsync(day.AddHours(10));

        Assert.Empty(await MailsAsync(driver.Email));
        Assert.Equal(day.AddHours(7), await DoneUntilAsync(driver.User));
    }

    [MariaDbFact]
    public async Task ARequestIsInItUntilItIsAnswered()
    {
        var (initiative, vehicle) = await AddInitiativeAsync();
        var planner = await AddMemberAsync(initiative, AuthUtils.DisponentRole);
        await ChooseAsync(planner.Email, "07:00");
        var request = await AskAsync(await api.LoginAsync((await AddMemberAsync(initiative, AuthUtils.GastRole)).Email, SeededApiFixture.Password), vehicle, 3);
        await ForgetMailsAsync();
        var day = NextStart().Date;

        await SendAsync(day.AddHours(7));
        AssertInOrder(Assert.Single(await MailsAsync(planner.Email)).Text, "▸ Mietanfragen", "1 Anfrage wartet auf eine Antwort.");

        using (var answered = await (await api.LoginAsync(planner.Email, SeededApiFixture.Password)).PostAsJsonAsync($"/api/v1/rental-requests/{request}/reject", new { }))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, answered);
        await ForgetMailsAsync();
        await SendAsync(day.AddDays(1).AddHours(7));
        Assert.Empty(await MailsAsync(planner.Email));
    }

    [MariaDbFact]
    public async Task TheDispositionSeesItsInitiativeAndTheAdministrationAllOfThem()
    {
        var ((initiative, vehicle), (other, otherVehicle)) = (await AddInitiativeAsync(), await AddInitiativeAsync());
        var (planner, guest) = (await AddMemberAsync(initiative, AuthUtils.DisponentRole), await AddMemberAsync(initiative, AuthUtils.GastRole));
        var admin = await api.CreateExtraAccountAsync(AuthUtils.AdminRole);
        var drivers = new List<int>();
        foreach (var _ in new int[4])
            drivers.Add(await DriverOfAsync((await AddMemberAsync(initiative, AuthUtils.FahrerRole)).Id));
        await AskAsync(await api.LoginAsync(guest.Email, SeededApiFixture.Password), vehicle, 3);
        foreach (var _ in new int[2])
            await AskAsync(await api.LoginAsync((await AddMemberAsync(other, AuthUtils.GastRole)).Email, SeededApiFixture.Password), otherVehicle, 3);
        var day = NextStart().Date;
        await AddRideAsync(initiative, day.AddHours(9), ride => { ride.FahrzeugId = vehicle; ride.FahrerId = drivers[0]; });
        // Entered, but one of them is blocked, one drives for somebody else now and one is no driver any more.
        await AddRideAsync(initiative, day.AddHours(10), ride => { ride.FahrzeugId = vehicle; ride.FahrerId = drivers[1]; });
        await AddRideAsync(initiative, day.AddHours(11), ride => { ride.FahrzeugId = vehicle; ride.FahrerId = drivers[2]; });
        await AddRideAsync(initiative, day.AddHours(11.5), ride => { ride.FahrzeugId = vehicle; ride.FahrerId = drivers[3]; });
        await AddRideAsync(initiative, day.AddHours(12));
        // Began two days before.
        await AddRideAsync(initiative, day.AddDays(-2).AddHours(8), ride => { ride.Fahrttyp = "Vermietung"; ride.FahrzeugId = vehicle; ride.DatumBis = day; ride.Endzeit = day.AddHours(18); });
        await AddRideAsync(other, day.AddHours(13), ride => ride.FahrzeugId = otherVehicle);
        await api.WithDbAsync(db => db.Fahrer.Where(item => item.Id == drivers[1]).ExecuteUpdateAsync(set => set.SetProperty(item => item.Aktiv, false)));
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Fahrer!.Id == drivers[2]).ExecuteUpdateAsync(set => set.SetProperty(user => user.InitiativeId, other)));
        await api.WithDbAsync(db => db.BenutzerRollen.Where(role => role.Benutzer!.Fahrer!.Id == drivers[3]).ExecuteDeleteAsync());
        await ForgetMailsAsync();
        await ChooseAsync(planner.Email, "07:00");
        await ChooseAsync(admin.Email, "07:00");

        await SendAsync(day.AddHours(7));

        var plate = await api.WithDbAsync(db => db.Fahrzeuge.Where(item => item.Id == vehicle).Select(item => item.Kennzeichen).SingleAsync());
        var mail = Assert.Single(await MailsAsync(planner.Email));
        AssertInOrder(mail.Text, "▸ Fahrten der Initiative: 6, davon 4 ohne Fahrer",
            $"\nVermietung vom {day.AddDays(-2):dd.MM.yyyy}, 08:00 Uhr, bis {day:dd.MM.yyyy}, 18:00 Uhr: Testbus ({plate})",
            $"\n09:00 Uhr: Testbus ({plate})\n", $"10:00 Uhr: Testbus ({plate}), Fahrer fehlt\n", $"11:00 Uhr: Testbus ({plate}), Fahrer fehlt\n", $"11:30 Uhr: Testbus ({plate}), Fahrer fehlt\n", "12:00 Uhr: ohne Fahrzeug, Fahrer fehlt",
            "▸ Mietanfragen", "1 Anfrage wartet auf eine Antwort.");
        Assert.DoesNotMatch("13:00|Alle Initiativen|Vereinsausflug|Testverein", mail.Text);

        var names = await api.WithDbAsync(db => db.Initiativen.Where(item => item.Id == initiative || item.Id == other).ToDictionaryAsync(item => item.Id, item => item.Name));
        mail = Assert.Single(await MailsAsync(admin.Email));
        Assert.Contains($"\n{names[initiative]}: 6 Fahrten, davon 4 ohne Fahrer, 1 offene Mietanfrage", mail.Text);
        Assert.Contains($"\n{names[other]}: 1 Fahrt, davon 1 ohne Fahrer, 2 offene Mietanfragen", mail.Text);
        Assert.DoesNotContain("▸ Fahrten der Initiative", mail.Text);
        Assert.Equal([initiative, null], await api.WithDbAsync(async db => new[] { planner.Email, admin.Email }
            .Select(email => db.EmailOutbox.Where(item => item.Recipient == email).Select(item => item.InitiativeId).Single()).ToArray()));
    }

    [MariaDbFact]
    public async Task WhoDrivesAndPlansGetsBothInOneMail()
    {
        var (initiative, vehicle) = await AddInitiativeAsync();
        var member = await AddMemberAsync(initiative, AuthUtils.FahrerRole);
        await api.WithDbAsync(async db =>
        {
            db.BenutzerRollen.Add(new BenutzerRolle { BenutzerId = member.Id, RolleId = await db.Rollen.Where(role => role.Rollenname == AuthUtils.DisponentRole).Select(role => role.Id).SingleAsync() });
            return await db.SaveChangesAsync();
        });
        var driver = await DriverOfAsync(member.Id);
        var day = NextStart().Date;
        await AddRideAsync(initiative, day.AddHours(9), ride => { ride.FahrzeugId = vehicle; ride.FahrerId = driver; });
        await AddRideAsync(initiative, day.AddHours(10), ride => ride.FahrzeugId = vehicle);
        await ChooseAsync(member.Email, "07:00");

        await SendAsync(day.AddHours(7));

        AssertInOrder(Assert.Single(await MailsAsync(member.Email)).Text,
            "▸ Deine Fahrten: 1", "09:00 Uhr", "▸ Fahrten der Initiative: 2, davon 1 ohne Fahrer", "09:00 Uhr", "10:00 Uhr");
    }

    [MariaDbTheory]
    [InlineData("blocked")]
    [InlineData("not a driver")]
    [InlineData("moved")]
    [InlineData("guest")]
    [InlineData("without the role")]
    public async Task WhoIsNotResponsibleAnyMoreGetsNoData(string what)
    {
        var driver = await AddDriverWithMailAsync();
        await ChooseAsync(driver.Email, "07:00");
        var day = NextStart().Date;
        await AddRideAsync(api.Data.InitiativeA, day.AddHours(9), ride => ride.FahrerId = driver.Driver);
        await api.WithDbAsync(db => what switch
        {
            // Older data: today the profile is switched off together with the role.
            "without the role" => db.BenutzerRollen.Where(role => role.BenutzerId == driver.User).ExecuteDeleteAsync(),
            "blocked" => db.Benutzer.Where(user => user.Id == driver.User).ExecuteUpdateAsync(set => set.SetProperty(user => user.Aktiv, false)),
            "moved" => db.Benutzer.Where(user => user.Id == driver.User).ExecuteUpdateAsync(set => set.SetProperty(user => user.InitiativeId, api.Data.InitiativeB)),
            _ => db.Fahrer.Where(item => item.Id == driver.Driver).ExecuteUpdateAsync(set => set.SetProperty(item => item.Aktiv, false))
        });
        if (what == "guest")
            await api.WithDbAsync(async db => await db.BenutzerRollen.Where(role => role.BenutzerId == driver.User)
                .ExecuteUpdateAsync(set => set.SetProperty(role => role.RolleId, db.Rollen.Single(role => role.Rollenname == AuthUtils.GastRole).Id)));

        await SendAsync(day.AddHours(7));

        Assert.Empty(await MailsAsync(driver.Email));
    }

    [MariaDbFact]
    public async Task SeveralServersMakeOneMail()
    {
        var day = NextStart().Date;
        var emails = new List<string>();
        for (var number = 0; number < 5; number++)
        {
            var driver = await AddDriverWithMailAsync();
            await ChooseAsync(driver.Email, "07:00");
            await AddRideAsync(api.Data.InitiativeA, day.AddHours(9), ride => ride.FahrerId = driver.Driver);
            emails.Add(driver.Email);
        }

        for (var attempt = 0; attempt < 3; attempt++)
            await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => SendAsync(day.AddHours(7))));

        foreach (var email in emails)
            Assert.Single(await MailsAsync(email));
    }

    [MariaDbFact]
    public async Task AFailureNeitherLosesNorRepeatsAnything()
    {
        var (driver, other) = (await AddDriverWithMailAsync(), await AddDriverWithMailAsync());
        var day = NextStart().Date;
        foreach (var item in new[] { driver, other })
        {
            await ChooseAsync(item.Email, "07:00");
            await AddRideAsync(api.Data.InitiativeA, day.AddHours(9), ride => ride.FahrerId = item.Driver);
        }

        var log = new ErrorLog<DailyOverviewService>();
        var service = NewService(log);
        await api.WithoutMailToAsync(driver.Email, async () =>
        {
            // Trying it again with every run of the worker would fill the log.
            await service.SendDueAsync(Utc(day.AddHours(7)));
            await service.SendDueAsync(Utc(day.AddHours(7)).AddSeconds(30));
            return true;
        });

        Assert.Empty(await MailsAsync(driver.Email));
        Assert.Equal(0, await api.WithDbAsync(db => db.NotificationRecipients.CountAsync(item => item.UserId == driver.User)));
        Assert.Single(await MailsAsync(other.Email));
        Assert.StartsWith($"Konto {driver.User}: ", Assert.Single(log.Entries));
        Assert.DoesNotContain("example.invalid", log.Entries.Single());

        await service.SendDueAsync(Utc(day.AddHours(7)).AddMinutes(1));
        await service.SendDueAsync(Utc(day.AddHours(7)).AddMinutes(2));
        Assert.Single(await MailsAsync(driver.Email));
        Assert.Single(await MailsAsync(other.Email));
    }

    // Switched off, or changed, at the very moment at which the mail is made.
    [MariaDbFact]
    public async Task WhoIsJustChangingItIsLeftAlone()
    {
        var driver = await AddDriverWithMailAsync();
        await ChooseAsync(driver.Email, "07:00");
        var day = NextStart().Date;
        await AddRideAsync(api.Data.InitiativeA, day.AddHours(9), ride => ride.FahrerId = driver.Driver);

        await api.WithDbAsync(async db =>
        {
            await using var changing = await db.Database.BeginTransactionAsync();
            await db.Benutzer.Where(user => user.Id == driver.User).ExecuteUpdateAsync(set => set.SetProperty(user => user.TagesuebersichtUm, (TimeOnly?)null));
            await SendAsync(day.AddHours(7));
            await changing.CommitAsync();
            return true;
        });
        await SendAsync(day.AddHours(7));

        Assert.Empty(await MailsAsync(driver.Email));
    }

    [MariaDbFact]
    public async Task TheWorkerSendsItByItself()
    {
        var driver = await AddDriverWithMailAsync();
        var now = RideTimes.LocalNow();
        var moment = now.AddMinutes(-1);
        await ChooseAsync(driver.Email, moment.ToString("HH:mm"));
        // As if it had been chosen yesterday.
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == driver.User).ExecuteUpdateAsync(set => set.SetProperty(user => user.TagesuebersichtErledigtBis, now.AddDays(-1))));
        await AddRideAsync(api.Data.InitiativeA, DailyOverview.DayOf(moment).AddHours(23).AddMinutes(59), ride => ride.FahrerId = driver.Driver);

        using var worker = new EmailBackgroundWorker(api.Host.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<EmailBackgroundWorker>.Instance) { Interval = TimeSpan.FromMilliseconds(50) };
        await worker.StartAsync(CancellationToken.None);
        for (var watch = Stopwatch.StartNew(); !await api.WithDbAsync(db => db.NotificationRecipients.AnyAsync(item => item.UserId == driver.User)); await Task.Delay(50))
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), "Der Worker hat die Tagesübersicht nicht vorbereitet.");
        await worker.StopAsync(CancellationToken.None);
    }

    [MariaDbFact]
    public async Task TheTimeStaysAndIsInTheLogWithoutItsValue()
    {
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var client = await api.LoginAsync(email, SeededApiFixture.Password);

        await ChooseAsync(email, "06:05");
        await ChooseAsync(email, "06:05");
        // Another choice leaves it.
        using (var saved = await client.PutAsJsonAsync(Url, new UpdateMailEinstellungenRequest(new() { ["Absagen"] = false })))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);

        Assert.Equal(new TagesuebersichtDto("06:05"), await ReadAsync(email));
        var entries = await api.WithDbAsync(db => db.AuditLogs.AsNoTracking().Where(item => item.EntityType == "User" && item.EntityId == id.ToString()).OrderBy(item => item.Id).ToListAsync());
        Assert.Equal(["Tagesübersicht", "E-Mail-Auswahl"], entries.Select(entry => Regex.Match(Regex.Unescape(entry.MetadataJson!), "\"changes\":\\[\"([^\"]+)\"\\]").Groups[1].Value));
        Assert.All(entries, entry => Assert.DoesNotContain("06:05", entry.MetadataJson));
    }

    // The new time is over for today, or it is still to come: then somebody who tries it out gets one the same day.
    [MariaDbFact]
    public async Task ANewTimeCountsFromNowOn()
    {
        var driver = await AddDriverWithMailAsync();
        await ChooseAsync(driver.Email, "07:00");

        var (before, now) = (await DoneUntilAsync(driver.User), RideTimes.LocalNow());
        Assert.InRange(before!.Value, now.AddMinutes(-1), now);
        await ChooseAsync(driver.Email, "07:00");
        Assert.Equal(before, await DoneUntilAsync(driver.User));
        await ChooseAsync(driver.Email, "08:00");
        Assert.True(await DoneUntilAsync(driver.User) > before);
    }

    [MariaDbFact]
    public async Task WhatIsNoTimeIsRefusedAndChangesNothing()
    {
        var (_, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var client = await api.LoginAsync(email, SeededApiFixture.Password);
        await ChooseAsync(email, "07:00");

        foreach (var um in new[] { "", "7:00", "24:00", "07:60", "07:00:30", "morgens" })
        {
            using var refused = await client.PutAsJsonAsync(Url, new UpdateMailEinstellungenRequest(new() { ["Absagen"] = false }, new(um)));
            await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, refused);
        }
        // Without a time, for example because of a wrong name, it is not switched off.
        foreach (var body in new[] { """{ "tagesuebersicht": {} }""", """{ "tagesuebersicht": { "uhrzeit": "08:00" } }""" })
        {
            using var refused = await client.PutAsync(Url, new StringContent(body, Encoding.UTF8, "application/json"));
            await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, refused);
        }

        var settings = (await client.GetFromJsonAsync<MailEinstellungenDto>(Url))!;
        Assert.Equal(new TagesuebersichtDto("07:00"), settings.Tagesuebersicht);
        Assert.All(settings.Arten, kind => Assert.True(kind.Ausgewaehlt));
    }

    [MariaDbFact]
    public async Task GuestsAreNotAskedAboutIt()
    {
        var (_, email) = await api.CreateExtraAccountAsync(AuthUtils.GastRole);

        Assert.Null(await ReadAsync(email));
        using var refused = await (await api.LoginAsync(email, SeededApiFixture.Password)).PutAsJsonAsync(Url, new UpdateMailEinstellungenRequest(null, new("07:00")));
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, refused);
    }

    private Task SendAsync(DateTime local) => NewService().SendDueAsync(Utc(local));

    // As after a restart: it knows only what is in the database.
    private DailyOverviewService NewService(ILogger<DailyOverviewService>? log = null)
        => new(api.Host.Services.GetRequiredService<IServiceScopeFactory>(), log ?? NullLogger<DailyOverviewService>.Instance);

    private static DateTime Utc(DateTime local) => TimeZoneInfo.ConvertTimeToUtc(local, RideTimes.Berlin);

    private async Task ChooseAsync(string email, string? time)
    {
        using var saved = await (await api.LoginAsync(email, SeededApiFixture.Password)).PutAsJsonAsync(Url, new UpdateMailEinstellungenRequest(null, new(time)));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        Assert.Equal(new TagesuebersichtDto(time), (await saved.Content.ReadFromJsonAsync<MailEinstellungenDto>())!.Tagesuebersicht);
    }

    private async Task<TagesuebersichtDto?> ReadAsync(string email)
        => (await (await api.LoginAsync(email, SeededApiFixture.Password)).GetFromJsonAsync<MailEinstellungenDto>(Url))!.Tagesuebersicht;

    private Task<DateTime?> DoneUntilAsync(int userId)
        => api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == userId).Select(user => user.TagesuebersichtErledigtBis).SingleAsync());

    private Task<int> DriverOfAsync(int userId) => api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == userId).Select(item => item.Id).SingleAsync());

    // Without a request, so that there are no other mails about it.
    private Task<int> AddRideAsync(int initiative, DateTime start, Action<Fahrten>? change = null) => api.WithDbAsync(async db =>
    {
        var ride = new Fahrten
        {
            Titel = "Testfahrt", InitiativeId = initiative, Datum = start.Date, Startzeit = start, Zielort = "Testziel", Fahrttyp = "standard", Status = "Offen",
            AngelegtAm = DateTime.UtcNow, AngelegtVonUserId = await db.Benutzer.Select(user => user.Id).FirstAsync()
        };
        change?.Invoke(ride);
        db.Fahrten.Add(ride);
        await db.SaveChangesAsync();
        return ride.Id;
    });

    private Task<int> ForgetMailsAsync() => api.WithDbAsync(async db =>
    {
        await db.EmailOutbox.ExecuteDeleteAsync();
        return await db.Notifications.ExecuteDeleteAsync();
    });
}
