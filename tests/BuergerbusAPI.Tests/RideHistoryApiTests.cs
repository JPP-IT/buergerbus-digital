using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// Who changed what in a ride and when. Kept in the audit log, which has no personal data of the passengers.
[Trait("Anforderung", "F13")]
public sealed class RideHistoryApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    private int DriverA => api.Data.DriverIds[TestAccounts.FahrerA.Key];

    [MariaDbFact]
    public async Task TheHistoryTellsWhoChangedWhat()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        var vehicle = await AddVehicleAsync(8);
        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Startzeit = ride.Startzeit.AddMinutes(-30), Bemerkung = "Neu" } }, ride.Id, TestAccounts.AdminA);
        await ReadAnswerAsync(await AddAsync(ride.Id, Passenger("Bert") with { Startzeit = ride.Startzeit }));
        await ReadAnswerAsync(await ChangeAsync(ride.Teilnehmer[0].Id, Edit(ride.Teilnehmer[0]) with { Telefonnummer = "+49 000 222", Startzeit = ride.Startzeit.AddMinutes(15) }));
        await ReadAnswerAsync(await RemoveAsync((await ReadRideAsync(ride.Id)).Teilnehmer.Single(passenger => passenger.Vorname == "Bert").Id));
        foreach (var assigned in new[] { $"vehicle/{vehicle}", $"driver/{api.Data.DriverIds[TestAccounts.DisponentFahrerA.Key]}" })
            using (var response = await AssignAsync(ride.Id, assigned))
                await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var edit = Edit(await ReadRideAsync(ride.Id));
        await SaveAsync(edit with { Fahrt = edit.Fahrt with { FahrerId = null } }, ride.Id);
        var driver = await api.ClientAsync(TestAccounts.FahrerA);
        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Delete })
            using (var response = await driver.SendAsync(new HttpRequestMessage(method, $"/api/v1/rides/{ride.Id}/self-registration")))
                await ApiAssert.StatusAsync(HttpStatusCode.OK, response);

        var history = await ReadHistoryAsync(ride.Id);

        Assert.Equal(
        [
            "Test Fahrer A: Fahrer Test Fahrer A → -",
            "Test Fahrer A: Fahrer - → Test Fahrer A",
            "Test Disponent A: Fahrer Test Disponent Fahrer A → -",
            "Test Disponent A: Fahrer - → Test Disponent Fahrer A",
            $"Test Disponent A: Fahrzeug {await VehicleNameAsync(api.Data.VehicleA)} → {await VehicleNameAsync(vehicle)}",
            "Test Disponent A: Fahrgast entfernt",
            "Test Disponent A: Telefon (Anna Testgast), Abholung 09:00 → 09:15 (Anna Testgast)",
            "Test Disponent A: Fahrgast hinzugefügt",
            "Test Admin A: Abfahrt 09:00 → 08:30, Bemerkungen",
            "Test Disponent A: Angelegt"
        ], history.Select(Describe));
        Assert.All(history, entry => Assert.InRange(entry.Zeitpunkt, DateTime.UtcNow.AddMinutes(-2), DateTime.UtcNow));
        Assert.All(history, entry => Assert.Equal(DateTimeKind.Utc, entry.Zeitpunkt.Kind));

        // With the version somebody has seen, only what happened since.
        var seen = (await ReadRideAsync(ride.Id)).Version;
        Assert.Empty(await ReadHistoryAsync(ride.Id, seen));
        Assert.Equal(9, (await ReadHistoryAsync(ride.Id, ride.Version)).Count);
        Assert.Equal(history.Take(2).Select(Describe), (await ReadHistoryAsync(ride.Id, "7.0.0")).Select(Describe));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Stand", await (await DispatcherAsync()).GetAsync($"/api/v1/rides/{ride.Id}/history?since=abc"));
    }

    // Every detail that a form can send, one at a time: how it is called and which values the history keeps.
    private static readonly Dictionary<string, (Func<UpdateFahrtRequest, UpdateFahrtRequest> Change, string Expected)> Details = new()
    {
        ["Fahrt.Titel"] = (OfRide(ride => ride with { Titel = "Geheim" }), "Titel"),
        ["Fahrt.Datum"] = (MovedByOneDay, "Datum {Tag} → {Folgetag}"),
        ["Fahrt.DatumBis"] = (OfRide(ride => ride with { DatumBis = ride.Datum.AddDays(1) }), "Enddatum - → {Folgetag}"),
        ["Fahrt.Zielort"] = (OfRide(ride => ride with { Zielort = "Geheim" }), "Fahrtziel"),
        ["Fahrt.Fahrttyp"] = (OfRide(ride => ride with { Fahrttyp = "theme" }), "Fahrtart Standardfahrt → Themenfahrt"),
        ["Fahrt.Startzeit"] = (OfRide(ride => ride with { Startzeit = ride.Startzeit.AddMinutes(-5) }), "Abfahrt 09:00 → 08:55"),
        ["Fahrt.Endzeit"] = (OfRide(ride => ride with { Endzeit = null }), "Endzeit 11:00 → -"),
        ["Fahrt.Bemerkung"] = (OfRide(ride => ride with { Bemerkung = "Geheim" }), "Bemerkungen"),
        ["Fahrt.Status"] = (OfRide(ride => ride with { Status = "Gespeichert" }), "Status Geplant → Entwurf"),
        ["Fahrt.FahrerId"] = (OfRide(ride => ride with { FahrerId = -1 }), "Fahrer - → Test Fahrer A"),
        ["Fahrt.FahrzeugId"] = (OfRide(ride => ride with { FahrzeugId = -1 }), "Fahrzeug {Fahrzeug} → {Anderes}"),
        ["Fahrt.InitiativeId"] = (ride => ride, ""),
        ["Fahrt.Tour"] = (OfRide(ride => ride with { Tour = "2" }), "Fahrzeugtour - → 2"),
        ["FahrgastId"] = (OfPassenger(passenger => passenger with { FahrgastId = -1 }), "Fahrgast ersetzt"),
        ["Vorname"] = (OfPassenger(passenger => passenger with { Vorname = "Anne" }), "Name"),
        ["Nachname"] = (OfPassenger(passenger => passenger with { Nachname = "Geheim" }), "Name"),
        // Belongs to the master data and is only taken over with another person.
        ["Adresse"] = (OfPassenger(passenger => passenger with { Adresse = "Geheim" }), ""),
        ["Telefonnummer"] = (OfPassenger(passenger => passenger with { Telefonnummer = "+49 000 222" }), "Telefon"),
        ["AlsStammgastSpeichern"] = (OfPassenger(passenger => passenger with { AlsStammgastSpeichern = true, Adresse = "Geheim" }), "Stammgast, Anschrift"),
        ["Abholadresse"] = (OfPassenger(passenger => passenger with { Abholadresse = "Geheim" }), "Abholort"),
        ["Zieladresse"] = (OfPassenger(passenger => passenger with { Zieladresse = "Geheim" }), "Ziel"),
        ["Startzeit"] = (OfPassenger(passenger => passenger with { Startzeit = passenger.Startzeit!.Value.AddMinutes(5) }), "Abholung 09:00 → 09:05"),
        ["Endzeit"] = (OfPassenger(passenger => passenger with { Endzeit = passenger.Startzeit!.Value.AddMinutes(20) }), "Ausstieg - → 09:20"),
        ["Reihenfolge"] = (OfPassenger(passenger => passenger with { Reihenfolge = 7 }), "Reihenfolge"),
        ["Status"] = (OfPassenger(passenger => passenger with { Status = "Unterwegs" }), "Streckenstatus"),
        ["HatBegleitperson"] = (OfPassenger(passenger => passenger with { HatBegleitperson = true }), "Begleitperson"),
        ["Hilfsmittel"] = (OfPassenger(passenger => passenger with { Hilfsmittel = "Rollator" }), "Hinweise für die Fahrt"),
        ["Terminzeit"] = (OfPassenger(passenger => passenger with { Terminzeit = passenger.Startzeit!.Value.AddMinutes(30) }), "Termin/Ankunft - → 09:30"),
        ["Rueckfahrt"] = (OfPassenger(passenger => passenger with { Rueckfahrt = Back(passenger) }), "Rückfahrt nein → ja"),
        ["Id"] = (OfPassenger(passenger => passenger with { Id = null }), "Fahrgast entfernt, Fahrgast hinzugefügt"),
        ["Festnetznummer"] = (OfPassenger(passenger => passenger with { Festnetznummer = "+49 000 222" }), "Telefon"),
        ["Handynummer"] = (OfPassenger(passenger => passenger with { Handynummer = "+49 000 222" }), "Telefon"),
        ["Hinweise"] = (OfPassenger(passenger => passenger with { Hinweise = "Geheim" }), "Hinweise für die Fahrt"),
        ["Rueckfahrt.Abholadresse"] = (OfWayBack(back => back with { Abholadresse = "Geheim" }), "Abholort Rückfahrt"),
        ["Rueckfahrt.Zieladresse"] = (OfWayBack(back => back with { Zieladresse = "Geheim" }), "Ziel Rückfahrt"),
        ["Rueckfahrt.Startzeit"] = (OfWayBack(back => back with { Startzeit = back.Startzeit!.Value.AddMinutes(5) }), "Abholung Rückfahrt 10:00 → 10:05"),
        ["Rueckfahrt.Endzeit"] = (OfWayBack(back => back with { Endzeit = back.Startzeit!.Value.AddMinutes(30) }), "Ankunft Rückfahrt - → 10:30")
    };

    public static TheoryData<string> AllDetails => [.. Details.Keys];

    // A detail that is missing here would be a change nobody notices: the version would stay the same.
    [Fact]
    public void EveryDetailOfARideIsInTheTable()
    {
        static IEnumerable<string> Of<T>(string prefix) => typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => prefix + property.Name);

        Assert.Equal(
            Of<FahrtMetaDto>("Fahrt.").Concat(Of<CreateFahrtTeilnehmerDto>("")).Concat(Of<CreateRueckfahrtDto>("Rueckfahrt.")).Order(StringComparer.Ordinal),
            Details.Keys.Order(StringComparer.Ordinal));
    }

    [MariaDbTheory]
    [MemberData(nameof(AllDetails))]
    public async Task EveryDetailIsCountedAndNamed(string detail)
    {
        var (change, expected) = Details[detail];
        var ride = await CreateRideAsync(Passenger("Anna"));
        // The day after it stays free, because one of the changes moves the ride there.
        NextStart();
        if (detail.StartsWith("Rueckfahrt."))
            ride = await SaveAsync(OfPassenger(passenger => passenger with { Rueckfahrt = Back(passenger) })(Edit(ride)), ride.Id);
        var request = change(Edit(ride));
        if (request.Fahrt.FahrerId == -1)
            request = request with { Fahrt = request.Fahrt with { FahrerId = DriverA } };
        if (request.Fahrt.FahrzeugId == -1)
            request = request with { Fahrt = request.Fahrt with { FahrzeugId = await AddVehicleAsync(8) } };
        if (request.Teilnehmer[0].FahrgastId == -1)
            request = request with { Teilnehmer = [request.Teilnehmer[0] with { FahrgastId = await AddRegularPassengerAsync() }] };

        var saved = await ReadAnswerAsync(await (await DispatcherAsync()).PutAsJsonAsync($"/api/v1/rides/{ride.Id}?version={ride.Version}&confirmOverlaps=true", request));

        var entries = await ReadHistoryAsync(ride.Id, ride.Version);
        if (expected.Length == 0)
        {
            Assert.Equal((ride.Version, 0), (saved.Version, entries.Count));
            return;
        }

        expected = expected.Replace("{Tag}", $"{ride.Datum:dd.MM.yyyy}").Replace("{Folgetag}", $"{ride.Datum.AddDays(1):dd.MM.yyyy}")
            .Replace("{Fahrzeug}", await VehicleNameAsync(api.Data.VehicleA)).Replace("{Anderes}", await VehicleNameAsync(saved.FahrzeugId!.Value));
        Assert.NotEqual(ride.Version, saved.Version);
        Assert.Equal($"Test Disponent A: {expected}", Describe(Assert.Single(entries) with { Aenderungen = [.. entries[0].Aenderungen.Select(item => item with { Fahrgast = null })] }));
    }

    // The destination of a theme ride belongs to the ride. Every passenger has it too, but that is one change.
    [MariaDbFact]
    public async Task TheDestinationOfAThemeRideIsOneChange()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        ride = await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Fahrttyp = "theme" } }, ride.Id);
        var edit = Edit(ride);

        await SaveAsync(new UpdateFahrtRequest(edit.Fahrt with { Zielort = "Markt" }, [.. edit.Teilnehmer.Select(passenger => passenger with { Zieladresse = "Markt" })]), ride.Id);

        Assert.Equal("Test Disponent A: Fahrtziel", Describe((await ReadHistoryAsync(ride.Id))[0]));
    }

    [MariaDbFact]
    public async Task EveryDateOfASeriesHasItsOwnHistory()
    {
        var rides = await CreateSeriesAsync(3);
        var form = Edit(rides[1]);
        using (var saved = await (await api.ClientAsync(TestAccounts.AdminA)).PutAsJsonAsync($"/api/v1/rides/{rides[1].Id}/series?version={rides[1].Version}&confirmOverlaps=true",
            new UpdateFahrtSerieRequest(form.Fahrt with { Startzeit = rides[1].Startzeit.AddMinutes(-15), Bemerkung = "Neu" }, form.Teilnehmer, false)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);

        Assert.Equal(["Test Disponent A: Angelegt"], (await ReadHistoryAsync(rides[0].Id)).Select(Describe));
        foreach (var ride in rides.Skip(1))
            Assert.Equal(["Test Admin A: Abfahrt 09:00 → 08:45, Bemerkungen", "Test Disponent A: Angelegt"], (await ReadHistoryAsync(ride.Id)).Select(Describe));
    }

    // What a driver taps is not listed one by one. That the ride is completed or a check mark is gone matters for planning.
    [MariaDbFact]
    public async Task CheckMarksAreListedWhenTheyMatter()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        await AssignAsync(ride.Id, $"driver/{DriverA}");
        var seen = await ReadRideAsync(ride.Id);
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        Assert.Empty(await ReadHistoryAsync(ride.Id, seen.Version));

        await CheckOffAsync(ride.Teilnehmer[1].Id);
        await CheckOffAsync(ride.Teilnehmer[1].Id);
        await CheckOffAsync(ride.Teilnehmer[0].Id, false);
        await CheckOffAsync(ride.Teilnehmer[1].Id, false);

        Assert.Equal(
        [
            "Test Disponent A: Haken entfernt (Bert Testgast)",
            "Test Disponent A: Status Abgeschlossen → Geplant, Haken entfernt (Anna Testgast)",
            "Test Disponent A: Status Geplant → Abgeschlossen"
        ], (await ReadHistoryAsync(ride.Id, seen.Version)).Select(Describe));
    }

    // The history keeps no names of passengers. What happened to somebody before must not appear as somebody else's.
    [MariaDbFact]
    public async Task WhatConcernedSomebodyBeforeIsNotShownForTheirReplacement()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        var id = ride.Teilnehmer[0].Id;
        await CheckOffAsync(id);
        await ReadAnswerAsync(await ChangeAsync(id, Edit(ride.Teilnehmer[0]) with { Telefonnummer = "+49 000 222" }));
        await ReadAnswerAsync(await ChangeAsync(id, Edit(ride.Teilnehmer[0]) with { Vorname = "Dora", Nachname = "Anders", Telefonnummer = "+49 000 333" }));
        await ReadAnswerAsync(await ChangeAsync(id, Edit(ride.Teilnehmer[0]) with { Vorname = "Dora", Nachname = "Anders", Telefonnummer = "+49 000 444" }));

        Assert.Equal(
        [
            "Test Disponent A: Telefon (Dora Anders)",
            "Test Disponent A: Fahrgast ersetzt (Dora Anders), Haken entfernt",
            "Test Disponent A: Telefon",
            "Test Disponent A: Angelegt"
        ], (await ReadHistoryAsync(ride.Id)).Select(Describe));
    }

    // The same rule as for the check mark, which stays here.
    [MariaDbFact]
    public async Task ACorrectedNameThatIsSavedAsARegularPassengerIsTheSamePerson()
    {
        var ride = await CreateRideAsync(Passenger("Ana"), Passenger("Bert"));
        await CheckOffAsync(ride.Teilnehmer[0].Id);

        await ReadAnswerAsync(await ChangeAsync(ride.Teilnehmer[0].Id, Edit(ride.Teilnehmer[0]) with { Vorname = "Anna", AlsStammgastSpeichern = true, Adresse = "Testweg 1" }));

        Assert.True((await ReadRideAsync(ride.Id)).Teilnehmer[0].IstAbgehakt);
        Assert.Equal("Test Disponent A: Name (Anna Testgast), Stammgast (Anna Testgast), Anschrift (Anna Testgast)", Describe((await ReadHistoryAsync(ride.Id))[0]));
    }

    // They named the title of the ride and had other changes, or none at all.
    [MariaDbFact]
    public async Task EntriesFromBeforeTheHistoryAreLeftOut()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        await api.WithDbAsync(async db =>
        {
            foreach (var changes in new[] { "[]", "[\"Ziel wurde geändert\"]" })
                db.AuditLogs.Add(new AuditLog { Action = "Updated", EntityType = "Ride", EntityId = $"{ride.Id}", Result = "Success", InitiativeId = api.Data.InitiativeA, MetadataJson = $$"""{"title":"Test","changes":{{changes}},"driverChanged":false,"participantCount":1}""" });
            return await db.SaveChangesAsync();
        });

        Assert.Equal(["Test Disponent A: Angelegt"], (await ReadHistoryAsync(ride.Id)).Select(Describe));
    }

    [MariaDbFact]
    public async Task DeletedAccountsVehiclesAndPassengersStayRecognisableAsSuch()
    {
        var (user, email) = await api.CreateExtraAccountAsync(AuthUtils.DisponentRole, AuthUtils.FahrerRole);
        var planner = await api.LoginAsync(email, SeededApiFixture.Password);
        var driver = await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == user).Select(item => item.Id).SingleAsync());
        var vehicle = await AddVehicleAsync(8);
        var vehicleName = await VehicleNameAsync(vehicle);
        var ride = await CreateRideAsync(Passenger("Anna") with { FahrgastId = await AddRegularPassengerAsync("Anna", "Testgast") });
        ride = await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrzeugId = vehicle, FahrerId = driver } }, ride.Id);
        await ReadAnswerAsync(await planner.PutAsJsonAsync($"/api/v1/rides/{ride.Id}", Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Bemerkung = "Neu" } }));

        var admin = await api.ClientAsync(TestAccounts.AdminA);
        foreach (var path in new[] { $"users/{user}", $"vehicles/{vehicle}", $"passengers/{ride.Teilnehmer[0].FahrgastId}" })
            using (var deleted = await admin.DeleteAsync($"/api/v1/{path}"))
                Assert.True(deleted.IsSuccessStatusCode, path);

        Assert.Equal(
        [
            "Test Admin A: Fahrgastdaten gelöscht",
            $"Test Admin A: Fahrzeug {vehicleName} → -",
            "Test Admin A: Fahrer gelöschtes Konto → -",
            "?: Bemerkungen",
            $"Test Disponent A: Fahrzeug {await VehicleNameAsync(api.Data.VehicleA)} → {vehicleName}, Fahrer - → gelöschtes Konto",
            "Test Disponent A: Angelegt"
        ], (await ReadHistoryAsync(ride.Id)).Select(Describe));
    }

    // An admin can plan for another initiative, and the account of a driver can move there.
    [MariaDbFact]
    public async Task AccountsOfOtherInitiativesAreNamed()
    {
        var (user, _) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var driver = await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == user).Select(item => item.Id).SingleAsync());
        var name = await api.WithDbAsync(db => db.Benutzer.Where(item => item.Id == user).Select(item => item.Nutzername).SingleAsync());
        var ride = await CreateRideAsync(Passenger("Anna"));
        await AssignAsync(ride.Id, $"driver/{driver}");
        using (var moved = await (await api.ClientAsync(TestAccounts.AdminA)).PutAsJsonAsync($"/api/v1/users/{user}/initiative", new { InitiativeId = api.Data.InitiativeB }))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, moved);
        Assert.Equal($"Test Disponent A: Fahrer - → {name}", Describe((await ReadHistoryAsync(ride.Id))[0]));

        var dispatcher = await api.ClientAsync(TestAccounts.DisponentB);
        var request = Request(NextStart(), Passenger("Anna"));
        ride = await ReadAnswerAsync(await dispatcher.PostAsJsonAsync("/api/v1/rides", request with { Fahrt = request.Fahrt with { FahrzeugId = api.Data.VehicleB } }));
        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Bemerkung = "Neu" } }, ride.Id, TestAccounts.AdminA);
        Assert.Equal(["Test Admin A: Bemerkungen", "Test Disponent B: Angelegt"],
            (await dispatcher.GetFromJsonAsync<List<FahrtVerlaufDto>>($"/api/v1/rides/{ride.Id}/history"))!.Select(Describe));
    }

    [MariaDbFact]
    public async Task TheLastDayOfARentalAndANewDestinationAreNamedOnce()
    {
        var start = NextStart().AddYears(-3);
        var rental = Request(start) with { Fahrt = Request(start).Fahrt with { Fahrttyp = "rental", DatumBis = start.Date.AddDays(1), Endzeit = start.AddDays(1), FahrzeugId = await AddVehicleAsync(8) } };
        var ride = await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", rental));
        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { DatumBis = start.Date.AddDays(2), Endzeit = start.AddDays(2) } }, ride.Id);
        Assert.Equal($"Test Disponent A: Enddatum {start.AddDays(1):dd.MM.yyyy} → {start.AddDays(2):dd.MM.yyyy}, Endzeit {start.AddDays(1):dd.MM.yyyy HH:mm} → {start.AddDays(2):dd.MM.yyyy HH:mm}",
            Describe((await ReadHistoryAsync(ride.Id))[0]));

        ride = await CreateRideAsync(Passenger("Anna"));
        await SaveAsync(new UpdateFahrtRequest(Edit(ride).Fahrt with { Zielort = "Neues Ziel" }, [Edit(ride.Teilnehmer[0]) with { Zieladresse = "Neues Ziel" }]), ride.Id);
        Assert.Equal("Test Disponent A: Ziel (Anna Testgast)", Describe((await ReadHistoryAsync(ride.Id))[0]));
    }

    // Neither in the history nor in the log behind it, whatever is entered, changed or removed.
    [MariaDbFact]
    public async Task PersonalDataOfPassengersStaysOutOfTheLog()
    {
        const string secret = "Vertraulich";
        var anna = Passenger($"{secret}Vorname") with
        {
            Nachname = $"{secret}Nachname", Adresse = $"{secret}Weg 1", Telefonnummer = "+49 999 1", Festnetznummer = "+49 999 2", Handynummer = "+49 999 3",
            Abholadresse = $"{secret}Weg 2", Zieladresse = $"{secret}Weg 3", Hilfsmittel = $"{secret} Rollstuhl", Hinweise = $"{secret} Hinweis"
        };
        var before = await api.WithDbAsync(db => db.AuditLogs.MaxAsync(entry => (long?)entry.Id)) ?? 0;
        var ride = await CreateRideAsync(anna, Passenger("Bert"));
        ride = await SaveAsync(Edit(ride) with { Teilnehmer = [Edit(ride).Teilnehmer[0] with { Rueckfahrt = Back(Edit(ride).Teilnehmer[0]) }, Edit(ride).Teilnehmer[1]] }, ride.Id);
        var edit = Edit(ride);
        ride = await SaveAsync(new UpdateFahrtRequest(edit.Fahrt with { Titel = $"{secret} Titel", Zielort = $"{secret} Ziel", Bemerkung = $"{secret} Bemerkung" },
        [
            edit.Teilnehmer[0] with { Telefonnummer = "+49 999 4", Abholadresse = $"{secret}Weg 6", Hinweise = $"{secret} anders", Rueckfahrt = edit.Teilnehmer[0].Rueckfahrt! with { Zieladresse = $"{secret}Weg 7" } },
            edit.Teilnehmer[1] with { Vorname = $"{secret}Neu", Nachname = $"{secret}Person", AlsStammgastSpeichern = true, Adresse = $"{secret}Weg 8" }
        ]), ride.Id);
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        await CheckOffAsync(ride.Teilnehmer[0].Id, false);
        await ReadAnswerAsync(await RemoveAsync(ride.Teilnehmer[0].Id));
        var history = await (await DispatcherAsync()).GetStringAsync($"/api/v1/rides/{ride.Id}/history");
        using (var deleted = await DeleteAsync(ride.Id))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, deleted);

        // The passenger who is in the ride now is named, and that is all.
        Assert.DoesNotContain("49 999", history);
        Assert.DoesNotContain(secret, history.Replace($"{secret}Neu {secret}Person", ""));
        var log = await api.WithDbAsync(db => db.AuditLogs.Where(entry => entry.Id > before && entry.EntityType == "Ride").Select(entry => entry.MetadataJson!).ToListAsync());
        Assert.Equal(6, log.Count);
        Assert.All(log, entry => Assert.False(entry.Contains(secret) || entry.Contains("49 999"), entry));

        // The ride is gone, so its history cannot be opened anymore.
        await AssertRefusedAsync(HttpStatusCode.NotFound, "Fahrt wurde nicht gefunden.", await (await DispatcherAsync()).GetAsync($"/api/v1/rides/{ride.Id}/history"));
    }

    // Admins see the same entries in the log of the application, in words.
    [MariaDbFact]
    public async Task TheAuditLogNamesTheChanges()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Startzeit = ride.Startzeit.AddMinutes(-30), Bemerkung = "Neu", FahrerId = DriverA } }, ride.Id);
        var entry = await api.WithDbAsync(db => db.AuditLogs.Where(item => item.EntityType == "Ride" && item.EntityId == $"{ride.Id}" && item.Action == "Updated").Select(item => item.Id).SingleAsync());

        using var detail = JsonDocument.Parse(await (await api.ClientAsync(TestAccounts.AdminA)).GetStringAsync($"/api/v1/admin/audit-logs/{entry}"));

        Assert.Equal($"Fahrer: - → Nr. {DriverA}, Abfahrt: 09:00 → 08:30, Bemerkungen", detail.RootElement.GetProperty("metadata").GetProperty("changes").GetString());
    }

    private async Task<List<FahrtVerlaufDto>> ReadHistoryAsync(int rideId, string? since = null)
        => (await (await DispatcherAsync()).GetFromJsonAsync<List<FahrtVerlaufDto>>($"/api/v1/rides/{rideId}/history{(since is null ? "" : $"?since={since}")}"))!;

    private Task<string> VehicleNameAsync(int id)
        => api.WithDbAsync(db => db.Fahrzeuge.Where(vehicle => vehicle.Id == id).Select(vehicle => vehicle.Bezeichnung + " (" + vehicle.Kennzeichen + ")").SingleAsync());

    private static string Describe(FahrtVerlaufDto entry) => $"{entry.Person ?? "?"}: "
        + (entry.Art == "Angelegt" && entry.Aenderungen.Count == 0 ? "Angelegt" : string.Join(", ", entry.Aenderungen.Select(Describe)));

    private static string Describe(FahrtAenderungDto change) => change.Feld
        + (change.Alt is null && change.Neu is null ? "" : $" {change.Alt ?? "-"} → {change.Neu ?? "-"}")
        + (change.Fahrgast is null ? "" : $" ({change.Fahrgast})");

    private static Func<UpdateFahrtRequest, UpdateFahrtRequest> OfRide(Func<FahrtMetaDto, FahrtMetaDto> change)
        => request => request with { Fahrt = change(request.Fahrt) };

    private static Func<UpdateFahrtRequest, UpdateFahrtRequest> OfPassenger(Func<CreateFahrtTeilnehmerDto, CreateFahrtTeilnehmerDto> change)
        => request => request with { Teilnehmer = [change(request.Teilnehmer[0])] };

    private static Func<UpdateFahrtRequest, UpdateFahrtRequest> OfWayBack(Func<CreateRueckfahrtDto, CreateRueckfahrtDto> change)
        => OfPassenger(passenger => passenger with { Rueckfahrt = change(passenger.Rueckfahrt!) });

    private static CreateRueckfahrtDto Back(CreateFahrtTeilnehmerDto passenger)
        => new(passenger.Zieladresse, passenger.Abholadresse, passenger.Startzeit!.Value.AddHours(1), null);

    // All clock times stay as they are, so they are no change of their own.
    private static UpdateFahrtRequest MovedByOneDay(UpdateFahrtRequest request) => new(
        request.Fahrt with { Datum = request.Fahrt.Datum.AddDays(1), Startzeit = request.Fahrt.Startzeit.AddDays(1), Endzeit = request.Fahrt.Endzeit?.AddDays(1) },
        [.. request.Teilnehmer.Select(passenger => passenger with { Startzeit = passenger.Startzeit?.AddDays(1) })]);
}
