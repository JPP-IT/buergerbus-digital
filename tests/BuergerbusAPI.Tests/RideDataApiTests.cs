using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Fahrten")]
[Trait("Anforderung", "F07")]
public sealed class RideDataApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    [MariaDbFact]
    public async Task EveryDetailOfARideIsSavedAsItWasSent()
    {
        var (driver, _) = await DriverAsync();
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        await CheckOffAsync(ride.Teilnehmer[1].Id);
        var before = await ReadRideAsync(ride.Id);
        var day = NextStart();
        var vehicle = await AddVehicleAsync(capacity: 4);
        var changed = before with
        {
            Titel = "Ausflug", Datum = day.Date, DatumBis = day.Date.AddDays(1), Zielort = "Rathaus", Fahrttyp = "theme", Startzeit = day, Endzeit = day.Date.AddDays(1).AddHours(1),
            Bemerkung = "Andere Bemerkung", FahrerId = driver, FahrzeugId = vehicle, FahrerEingetragen = true, Status = "Zugewiesen",
            Teilnehmer = [.. before.Teilnehmer.Select(item => item with { HatBegleitperson = true, Hilfsmittel = "Rollator", Teilstrecken = [item.Teilstrecken.Single() with { Startzeit = day.AddMinutes(5) }] })]
        };

        var saved = await SaveAsync(Edit(changed), ride.Id);
        AssertSameContent(changed with { Belegung = saved.Belegung, GeplantesEnde = changed.Endzeit }, saved);
        AssertSame(saved, await ReadRideAsync(ride.Id));

        // And back, with everything that may be empty.
        var emptied = before with { DatumBis = null, Bemerkung = null, FahrerId = null };
        AssertSameContent(emptied, await SaveAsync(Edit(emptied), ride.Id));
        AssertSameContent(emptied, await ReadRideAsync(ride.Id));
        var theme = await SaveAsync(Edit(emptied) with { Fahrt = Edit(emptied).Fahrt with { Fahrttyp = "theme" } }, ride.Id);
        Assert.Equal("Themenfahrt", theme.Status);
    }

    [MariaDbFact]
    public async Task ARideBecomesARentalAndARideAgain()
    {
        var (driver, _) = await DriverAsync();
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        var last = NextStart();
        var asRental = Edit(ride).Fahrt with { Fahrttyp = "rental", FahrerId = driver, Zielort = "", DatumBis = last.Date, Endzeit = last };

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "keine Fahrgäste", await PutAsync(Edit(ride) with { Fahrt = asRental }, ride.Id));
        AssertSame(ride, await ReadRideAsync(ride.Id));

        var rental = await SaveAsync(new UpdateFahrtRequest(asRental, []), ride.Id);
        Assert.Equal(("Vermietung", 0, last), (rental.Status, rental.AnzahlFahrgaeste, rental.Endzeit));
        Assert.Equal(0, await api.WithDbAsync(db => db.Teilstrecken.CountAsync(segment => segment.FahrtId == ride.Id)));

        var again = await SaveAsync(Edit(ride) with { Teilnehmer = [Passenger("Cora")] }, ride.Id);
        Assert.Equal(("Offen", null, ride.Endzeit, "Cora"), (again.Status, again.DatumBis, again.Endzeit, again.Teilnehmer.Single().Vorname));
    }

    [MariaDbFact]
    public async Task WrongDataOfTheRideIsRefusedWithAReason()
    {
        var (driver, _) = await DriverAsync();
        await api.WithDbAsync(db => db.Fahrer.Where(item => item.Id == driver).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Aktiv, false)));
        var oldVehicle = await AddVehicleAsync(capacity: 4, isActive: false);
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        var request = Edit(ride);
        var late = request.Teilnehmer[1] with { Startzeit = ride.Endzeit!.Value.AddMinutes(1) };
        (string Reason, UpdateFahrtRequest Request, bool AlsoInDraft)[] cases =
        [
            ("Titel ist erforderlich", request with { Fahrt = request.Fahrt with { Titel = " " } }, true),
            ("Zielort ist erforderlich", request with { Fahrt = request.Fahrt with { Zielort = "" } }, false),
            ("Fahrttyp ist erforderlich", request with { Fahrt = request.Fahrt with { Fahrttyp = "" } }, false),
            ("Ein Fahrzeug muss", request with { Fahrt = request.Fahrt with { FahrzeugId = null } }, false),
            ("Fahrer ist inaktiv", request with { Fahrt = request.Fahrt with { FahrerId = driver } }, true),
            ("Fahrzeug ist inaktiv", request with { Fahrt = request.Fahrt with { FahrzeugId = oldVehicle } }, true),
            ("aus der Liste", request with { Fahrt = request.Fahrt with { FahrerId = int.MaxValue } }, true),
            ("Endzeit muss nach", request with { Fahrt = request.Fahrt with { Endzeit = ride.Startzeit } }, true),
            ("Enddatum darf nicht", request with { Fahrt = request.Fahrt with { DatumBis = ride.Datum.AddDays(-1) } }, true),
            ("Abfahrtszeit muss am Fahrtdatum", request with { Fahrt = request.Fahrt with { Datum = ride.Datum.AddDays(1) } }, true),
            ("Abholzeit von Bert Testgast liegt nach dem Ende", request with { Teilnehmer = [request.Teilnehmer[0], late] }, true),
            ("Titel ist erforderlich", new UpdateFahrtRequest(request.Fahrt with { Fahrttyp = "rental", Titel = "" }, []), true)
        ];

        foreach (var (reason, wrong, alsoInDraft) in cases)
        {
            foreach (var status in alsoInDraft ? new[] { "Offen", "Gespeichert" } : ["Offen"])
            {
                var sent = wrong with { Fahrt = wrong.Fahrt with { Status = status } };
                await AssertRefusedAsync(HttpStatusCode.BadRequest, reason, await PutAsync(sent, ride.Id));
                await AssertRefusedAsync(HttpStatusCode.BadRequest, reason, await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", sent));
            }
        }

        var unknownType = request with { Fahrt = request.Fahrt with { Fahrttyp = "Ausflug", Status = "Gespeichert" } };
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Fahrttyp ist ungültig", await PutAsync(unknownType, ride.Id));
        AssertSame(ride, await ReadRideAsync(ride.Id));
    }

    // The driver profile normally follows the account. Older data can still hold an active one.
    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADriverWhoCannotDriveAnymoreIsNotPlanned(bool isBlocked)
    {
        var (driver, email) = await DriverAsync();
        await api.WithDbAsync(db => isBlocked
            ? db.Benutzer.Where(user => user.Email == email).ExecuteUpdateAsync(setters => setters.SetProperty(user => user.Aktiv, false))
            : db.BenutzerRollen.Where(role => role.Benutzer!.Email == email).ExecuteDeleteAsync());
        var ride = await CreateRideAsync(Passenger("Anna"));

        foreach (var status in new[] { "Offen", "Gespeichert" })
        {
            var sent = Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrerId = driver, Status = status } };
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "Fahrer ist inaktiv", await PutAsync(sent, ride.Id));
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "Fahrer ist inaktiv", await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", sent));
        }

        AssertSame(ride, await ReadRideAsync(ride.Id));
    }

    // A ride keeps what was accepted once. That does not hold for one that is over and is planned again for a later day.
    [MariaDbFact]
    public async Task AnOldRideThatIsPlannedAgainIsCheckedLikeANewOne()
    {
        var (driver, _) = await DriverAsync();
        var vehicle = await AddVehicleAsync(capacity: 4);
        var past = Request(new DateTime(2025, 3, 4, 9, 0, 0), Passenger("Anna"));
        using var created = await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", past with { Fahrt = past.Fahrt with { FahrerId = driver, FahrzeugId = vehicle } });
        var ride = await ReadRideAsync((await ReadAnswerAsync(created)).Id);
        await DeactivateAsync(driver, vehicle);

        // Still the same ride, also with a corrected day.
        ride = await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Bemerkung = "Nachgetragen" } }, ride.Id);
        ride = await SaveAsync(On(ride, new DateTime(2025, 3, 5, 9, 0, 0)), ride.Id);

        var later = On(ride, NextStart());
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Fahrzeug ist inaktiv", await PutAsync(later, ride.Id));
        later = later with { Fahrt = later.Fahrt with { FahrzeugId = api.Data.VehicleA } };
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Fahrer ist inaktiv", await PutAsync(later, ride.Id));
        AssertSame(ride, await ReadRideAsync(ride.Id));
        Assert.Null((await SaveAsync(later with { Fahrt = later.Fahrt with { FahrerId = null } }, ride.Id)).FahrerId);

        static UpdateFahrtRequest On(FahrtenDto ride, DateTime start) => new(
            Edit(ride).Fahrt with { Datum = start.Date, Startzeit = start, Endzeit = start.AddHours(2) },
            [.. Edit(ride).Teilnehmer.Select(passenger => passenger with { Startzeit = start })]);
    }

    // Without an end it lasts until the end of its last day.
    [MariaDbTheory]
    [InlineData(0, true)]
    [InlineData(-1, false)]
    public async Task ARentalKeepsItsVehicleAndDriverUntilItIsOver(int lastDay, bool isKept)
    {
        var (driver, _) = await DriverAsync();
        var vehicle = await AddVehicleAsync(capacity: 4);
        var today = RideTimes.LocalNow().Date;
        var request = Request(today.AddDays(-5));
        using var created = await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", request with
        {
            Fahrt = request.Fahrt with { Fahrttyp = "rental", DatumBis = today.AddDays(lastDay), Endzeit = null, FahrerId = driver, FahrzeugId = vehicle }
        });
        var rental = await ReadRideAsync((await ReadAnswerAsync(created)).Id);
        await DeactivateAsync(driver, vehicle);

        var start = today.AddDays(1).AddHours(10);
        var later = Edit(rental) with { Fahrt = Edit(rental).Fahrt with { Datum = start.Date, DatumBis = start.Date, Startzeit = start } };

        if (isKept)
            await SaveAsync(later, rental.Id);
        else
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "Fahrzeug ist inaktiv", await PutAsync(later, rental.Id));
    }

    // Older data can hold an end before the start. It counts as missing, so such a ride is not over yet.
    [MariaDbFact]
    public async Task AWrongEndCanBeCorrectedWithoutPlanningTheRideAnew()
    {
        var (driver, _) = await DriverAsync();
        var vehicle = await AddVehicleAsync(capacity: 4);
        var ride = await CreateRideAsync(Passenger("Anna"));
        ride = await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrerId = driver, FahrzeugId = vehicle } }, ride.Id);
        await DeactivateAsync(driver, vehicle);
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Endzeit, new DateTime(2025, 3, 4, 0, 30, 0))));

        AssertSameContent(ride, await SaveAsync(Edit(ride), ride.Id));
    }

    [MariaDbTheory]
    [InlineData("standard")]
    [InlineData("rental")]
    public async Task ARideNeedsAnInitiativeThatExists(string kind)
    {
        var draft = Request(NextStart());
        draft = draft with { Fahrt = draft.Fahrt with { Fahrttyp = kind, Status = "Gespeichert", FahrzeugId = null, InitiativeId = int.MaxValue } };

        await AssertRefusedAsync(HttpStatusCode.NotFound, "Initiative wurde nicht gefunden", await (await api.ClientAsync(TestAccounts.AdminA)).PostAsJsonAsync("/api/v1/rides", draft));
    }

    [MariaDbFact]
    public async Task TheDriverIsToldWhatHasChanged()
    {
        var (driver, email) = await DriverAsync();
        var ride = await CreateRideAsync(Passenger("Anna"));
        async Task<string[]> NewMailsAsync(Func<FahrtMetaDto, FahrtMetaDto> change)
        {
            var before = (await MailsAsync(email)).Length;
            var request = Edit(ride);
            ride = await SaveAsync(request with { Fahrt = change(request.Fahrt), Teilnehmer = [request.Teilnehmer[0] with { Startzeit = null }] }, ride.Id);
            return (await MailsAsync(email))[before..];
        }

        Assert.StartsWith("TripDriverAssigned", Assert.Single(await NewMailsAsync(fahrt => fahrt with { FahrerId = driver, Bemerkung = "Neu" })));
        Assert.Empty(await NewMailsAsync(fahrt => fahrt with { Bemerkung = "Noch einmal neu" }));
        var earlier = ride.Startzeit.AddMinutes(-90);
        Assert.Contains("Startzeit: 09:00 → 07:30", Assert.Single(await NewMailsAsync(fahrt => fahrt with { Startzeit = earlier })));
        Assert.Contains("Endzeit", Assert.Single(await NewMailsAsync(fahrt => fahrt with { Endzeit = fahrt.Endzeit!.Value.AddMinutes(30) })));
        var vehicle = await AddVehicleAsync(capacity: 4);
        Assert.Contains("Fahrzeug", Assert.Single(await NewMailsAsync(fahrt => fahrt with { FahrzeugId = vehicle })));
        Assert.Contains("Fahrtart", Assert.Single(await NewMailsAsync(fahrt => fahrt with { Fahrttyp = "theme" })));
        var (old, day) = (ride.Startzeit, NextStart());
        Assert.Contains($"Datum: {old:dd.MM.yyyy} → {day:dd.MM.yyyy}", Assert.Single(await NewMailsAsync(fahrt => fahrt with { Datum = day.Date, Startzeit = day, Endzeit = day.AddHours(2) })));
        var next = NextStart();
        var onlyTheDay = Assert.Single(await NewMailsAsync(fahrt => fahrt with { Datum = next.Date, Startzeit = next, Endzeit = next.AddHours(2) }));
        Assert.Contains("Datum:", onlyTheDay);
        Assert.DoesNotContain("09:00 → 09:00", onlyTheDay);
        Assert.DoesNotContain("Endzeit", onlyTheDay);

        await CheckOffAsync(ride.Teilnehmer[0].Id);
        ride = await SaveAsync(Edit(await ReadRideAsync(ride.Id)) with { Teilnehmer = [Edit(ride.Teilnehmer[0]), Passenger("Bert")] }, ride.Id);
        Assert.Contains("Status: Abgeschlossen → Zugewiesen", (await MailsAsync(email))[^1]);

        var (otherDriver, otherEmail) = await DriverAsync();
        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrerId = otherDriver } }, ride.Id);
        Assert.StartsWith("TripDriverAssigned", Assert.Single(await MailsAsync(otherEmail)));
    }

    [MariaDbFact]
    public async Task ADraftIsNotSentToTheDriver()
    {
        var (driver, email) = await DriverAsync();
        var request = Request(NextStart(), Passenger("Anna"));
        request = request with { Fahrt = request.Fahrt with { FahrerId = driver, Status = "Gespeichert" } };
        using var created = await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", request);
        var draft = await ReadAnswerAsync(created);
        await SaveAsync(Edit(draft) with { Fahrt = Edit(draft).Fahrt with { Zielort = "Klinik" } }, draft.Id);
        Assert.Empty(await MailsAsync(email));

        // For the driver it is a new ride.
        await SaveAsync(Edit(draft) with { Fahrt = Edit(draft).Fahrt with { Status = "Offen" } }, draft.Id);
        Assert.StartsWith("TripDriverAssigned", Assert.Single(await MailsAsync(email)));

        using var ride = await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", Request(NextStart(), Passenger("Anna")) is var next ? next with { Fahrt = next.Fahrt with { FahrerId = driver } } : null);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, ride);
        Assert.Equal(["TripDriverAssigned", "TripDriverAssigned"], (await MailsAsync(email)).Select(mail => mail.Split(':')[0]));
    }

    // The ride is stored before the mail is written. Reporting a failure would make somebody enter it twice.
    [MariaDbFact]
    public async Task AFailedMailDoesNotReportTheRideAsLost()
    {
        var (driver, email) = await DriverAsync();
        var request = Request(NextStart(), Passenger("Anna"));
        request = request with { Fahrt = request.Fahrt with { FahrerId = driver } };
        await api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("CREATE TRIGGER TestRefusesMail BEFORE INSERT ON EmailOutbox FOR EACH ROW SIGNAL SQLSTATE '45000'"));
        try
        {
            using var created = await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", request);
            var ride = await ReadAnswerAsync(created);
            var changed = Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Zielort = "Klinik" } };
            Assert.Equal("Klinik", (await SaveAsync(changed, ride.Id)).Zielort);
            Assert.Empty(await MailsAsync(email));
        }
        finally
        {
            await api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER TestRefusesMail"));
        }
    }

    // A theme ride goes back to being one when its driver leaves.
    [MariaDbFact]
    public async Task AssigningAndLeavingByOneself()
    {
        var (driver, email) = await DriverAsync();
        var theme = Request(NextStart(), Passenger("Anna"));
        using var created = await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", theme with { Fahrt = theme.Fahrt with { Fahrttyp = "theme" } });
        var ride = await ReadRideAsync((await ReadAnswerAsync(created)).Id);
        var client = await api.LoginAsync(email, SeededApiFixture.Password);
        using (var registration = await client.PostAsync($"/api/v1/rides/{ride.Id}/self-registration", null))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, registration);
        using (var leaving = await client.DeleteAsync($"/api/v1/rides/{ride.Id}/self-registration"))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, leaving);
        AssertSameContent(ride, await ReadRideAsync(ride.Id));
        Assert.Equal(["TripSelfRegistered"], (await MailsAsync(email)).Select(mail => mail.Split(':')[0]));

        foreach (var _ in new[] { 1, 2 })
        {
            using var assigned = await AssignAsync(ride.Id, $"driver/{driver}");
            await ApiAssert.StatusAsync(HttpStatusCode.OK, assigned);
        }
        AssertSameContent(ride with { FahrerId = driver, FahrerEingetragen = true, Status = "Zugewiesen" }, await ReadRideAsync(ride.Id));
        Assert.Equal(["TripSelfRegistered", "TripDriverAssigned"], (await MailsAsync(email)).Select(mail => mail.Split(':')[0]));

        var old = await AddVehicleAsync(capacity: 4, isActive: false);
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Fahrzeug ist inaktiv", await AssignAsync(ride.Id, $"vehicle/{old}"));
    }

    private async Task<(int Id, string Email)> DriverAsync()
    {
        var (user, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        return (await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == user).Select(item => item.Id).SingleAsync()), email);
    }

    private async Task DeactivateAsync(int driver, int vehicle)
    {
        await api.WithDbAsync(db => db.Fahrer.Where(item => item.Id == driver).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Aktiv, false)));
        await api.WithDbAsync(db => db.Fahrzeuge.Where(item => item.Id == vehicle).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Aktiv, false)));
    }

    private async Task<string[]> MailsAsync(string email)
    {
        var mails = await api.WithDbAsync(db => db.EmailOutbox.Where(mail => mail.Recipient == email).OrderBy(mail => mail.CreatedAtUtc).Select(mail => new { mail.EmailType, mail.TemplateDataJson }).ToListAsync());
        return [.. mails.Select(mail => $"{mail.EmailType}: {System.Net.WebUtility.HtmlDecode(JsonDocument.Parse(mail.TemplateDataJson!).RootElement.GetProperty("htmlBody").GetString())}")];
    }
}
