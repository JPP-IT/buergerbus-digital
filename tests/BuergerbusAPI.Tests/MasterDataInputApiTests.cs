using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>What regular passengers and vehicles, with their maintenance and damages, may contain.</summary>
[Trait("Bereich", "Stammdaten")]
[Trait("Anforderung", "P6")]
public sealed class MasterDataInputApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private static readonly string Line = new('x', 201);
    private static readonly string Text = new('x', 1001);

    [MariaDbFact]
    public async Task IncompleteRequestsAreRefused()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var ids = await AddAsync();

        foreach (var (path, id) in new[]
        {
            ("/api/v1/passengers", ids.Passenger), ("/api/v1/vehicles", ids.Vehicle), ($"/api/v1/vehicles/{ids.Vehicle}/maintenance", 0), ($"/api/v1/vehicles/{ids.Vehicle}/damages", 0),
            ("/api/v1/maintenance", ids.Maintenance), ("/api/v1/damages", ids.Damage)
        })
        {
            if (!path.EndsWith("/api/v1/maintenance", StringComparison.Ordinal) && !path.EndsWith("/api/v1/damages", StringComparison.Ordinal))
                await RefusedAsync("erforderlich", await dispatcher.PostAsJsonAsync(path, new { initiativeId = api.Data.InitiativeA }));
            if (id != 0)
                await RefusedAsync("erforderlich", await dispatcher.PutAsJsonAsync($"{path}/{id}", new { initiativeId = api.Data.InitiativeA }));
        }

        await RefusedAsync("Vorname und Nachname", await admin.PostAsJsonAsync("/api/v1/passengers", Passenger() with { Vorname = " ", InitiativeId = api.Data.InitiativeA }));
        await RefusedAsync("Vorname und Nachname", await dispatcher.PutAsJsonAsync($"/api/v1/passengers/{ids.Passenger}", Passenger() with { Nachname = "" }));
    }

    // The form does not ask for it either.
    [MariaDbFact]
    public async Task ARegularPassengerNeedsNoAddress()
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);

        using var created = await dispatcher.PostAsJsonAsync("/api/v1/passengers", new { vorname = "Testgast", nachname = "Ohne Adresse", aktiv = true });
        await ApiAssert.StatusAsync(HttpStatusCode.OK, created);
        Assert.Equal("", (await created.Content.ReadFromJsonAsync<FahrgastDto>())!.Adresse);
    }

    [MariaDbFact]
    public async Task TextsAreLimited()
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var ids = await AddAsync();
        var (passenger, vehicle, maintenance, damage) = (Passenger(), Vehicle(), Maintenance(), Damage());

        await TooLongAsync("/api/v1/passengers", $"/api/v1/passengers/{ids.Passenger}",
            ("Vorname", passenger with { Vorname = Line }), ("Nachname", passenger with { Nachname = Line }), ("Adresse", passenger with { Adresse = Line }), ("E-Mail", passenger with { Email = Line }),
            ("Telefonnummer", passenger with { Telefonnummer = Line }), ("Festnetznummer", passenger with { Festnetznummer = Line }), ("Handynummer", passenger with { Handynummer = Line }),
            ("Bemerkungen", passenger with { Bemerkung = Text }));
        await TooLongAsync("/api/v1/vehicles", $"/api/v1/vehicles/{ids.Vehicle}",
            ("Kennzeichen", vehicle with { Kennzeichen = Line }), ("Bezeichnung", vehicle with { Bezeichnung = Line }), ("Status", vehicle with { Status = Line }), ("Bemerkungen", vehicle with { Bemerkung = Text }));
        await TooLongAsync($"/api/v1/vehicles/{ids.Vehicle}/maintenance", $"/api/v1/maintenance/{ids.Maintenance}",
            ("Ort", maintenance with { Ort = Line }), ("Grund", maintenance with { Grund = Text }));
        await TooLongAsync($"/api/v1/vehicles/{ids.Vehicle}/damages", $"/api/v1/damages/{ids.Damage}",
            ("Beschreibung", damage with { Beschreibung = Text }));

        // Blanks at the end count as well, because the notes are stored as they are sent.
        await RefusedAsync("Die Hinweise dürfen höchstens", await dispatcher.PostAsJsonAsync("/api/v1/passengers", passenger with { Hinweise = new string(' ', 1001) }));

        async Task TooLongAsync(string create, string change, params (string Field, object Request)[] requests)
        {
            foreach (var (field, request) in requests)
            {
                await RefusedAsync($"„{field}“ darf höchstens", await dispatcher.PostAsJsonAsync(create, request));
                await RefusedAsync($"„{field}“ darf höchstens", await dispatcher.PutAsJsonAsync(change, request));
            }
        }
    }

    [MariaDbFact]
    public async Task DatesFarAwayAreRefused()
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var ids = await AddAsync();

        foreach (var date in new[] { new DateTime(2019, 12, 31), new DateTime(2101, 1, 1) })
        {
            foreach (var request in new[] { Maintenance() with { LetzterTermin = date }, Maintenance() with { NaechsterTermin = date } })
            {
                await RefusedAsync("zwischen 2020 und 2100", await dispatcher.PostAsJsonAsync($"/api/v1/vehicles/{ids.Vehicle}/maintenance", request));
                await RefusedAsync("zwischen 2020 und 2100", await dispatcher.PutAsJsonAsync($"/api/v1/maintenance/{ids.Maintenance}", request));
            }

            foreach (var request in new[] { Damage() with { EntstandenAm = date }, Damage() with { BehobenAm = date } })
            {
                await RefusedAsync("zwischen 2020 und 2100", await dispatcher.PostAsJsonAsync($"/api/v1/vehicles/{ids.Vehicle}/damages", request));
                await RefusedAsync("zwischen 2020 und 2100", await dispatcher.PutAsJsonAsync($"/api/v1/damages/{ids.Damage}", request));
            }
        }

        // The vehicle itself can be older.
        foreach (var date in new[] { new DateTime(1989, 12, 31), new DateTime(2101, 1, 1) })
        {
            await RefusedAsync("zwischen 1990 und 2100", await dispatcher.PostAsJsonAsync("/api/v1/vehicles", Vehicle() with { Betriebsaufnahme = date }));
            await RefusedAsync("zwischen 1990 und 2100", await dispatcher.PutAsJsonAsync($"/api/v1/vehicles/{ids.Vehicle}", Vehicle() with { Betriebsaufnahme = date }));
        }

        using var created = await dispatcher.PostAsJsonAsync("/api/v1/vehicles", Vehicle() with { Betriebsaufnahme = new DateTime(2016, 3, 1) });
        await ApiAssert.StatusAsync(HttpStatusCode.Created, created);
    }

    // From before these limits.
    [MariaDbFact]
    public async Task WhatIsAlreadyStoredCanStay()
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var ids = await AddAsync();
        var old = new DateTime(1985, 1, 1);
        await api.WithDbAsync(async db =>
        {
            var passenger = await db.Fahrgaeste.SingleAsync(item => item.Id == ids.Passenger);
            (passenger.Vorname, passenger.Nachname, passenger.Adresse, passenger.Bemerkung) = ("", Line, Line, Text);
            var vehicle = await db.Fahrzeuge.SingleAsync(item => item.Id == ids.Vehicle);
            (vehicle.Bezeichnung, vehicle.Bemerkung, vehicle.Betriebsaufnahme) = (Line, Text, old);
            var maintenance = await db.Wartungen.SingleAsync(item => item.Id == ids.Maintenance);
            (maintenance.Ort, maintenance.Grund, maintenance.LetzterTermin) = (Line, Text, old);
            var damage = await db.Schaeden.SingleAsync(item => item.Id == ids.Damage);
            (damage.Beschreibung, damage.Enstanden_Am, damage.Behoben_Am) = (Text, old, old);
            return await db.SaveChangesAsync();
        });

        foreach (var (path, request) in new (string, object)[]
        {
            ($"/api/v1/passengers/{ids.Passenger}", Passenger() with { Vorname = "", Nachname = Line, Adresse = Line, Bemerkung = Text, Handynummer = "+49 000 222" }),
            ($"/api/v1/vehicles/{ids.Vehicle}", Vehicle() with { Bezeichnung = Line, Bemerkung = Text, Betriebsaufnahme = old, Kilometerstand = 200 }),
            ($"/api/v1/maintenance/{ids.Maintenance}", Maintenance() with { Ort = Line, Grund = Text, LetzterTermin = old, Kosten = 20 }),
            ($"/api/v1/damages/{ids.Damage}", Damage() with { Beschreibung = Text, EntstandenAm = old, BehobenAm = old, Status = "Behoben" })
        })
        {
            using var response = await dispatcher.PutAsJsonAsync(path, request);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        }
    }

    private static CreateFahrgastDto Passenger() => new("Testgast", "Stamm", "", null, null, null, null, null, null, null, true, null);

    private CreateFahrzeugRequest Vehicle() => new("T-TT 1", "Testbus", 8, 100, new DateTime(2026, 1, 1), api.Data.InitiativeA, null, null);

    private static CreateWartungRequest Maintenance() => new(new DateTime(2026, 1, 1), null, null, "Testwerkstatt", null);

    private static CreateSchadenRequest Damage() => new("Testschaden", new DateTime(2026, 1, 1), null, "Offen");

    private Task<(int Passenger, int Vehicle, int Maintenance, int Damage)> AddAsync() => api.WithDbAsync(async db =>
    {
        var initiativeId = api.Data.InitiativeA;
        var passenger = new Fahrgast { InitiativeId = initiativeId, Vorname = "Testgast", Nachname = "Stamm", Adresse = "", Aktiv = true, AngelegtAm = DateTime.UtcNow };
        var vehicle = new Fahrzeug { InitiativeId = initiativeId, Kennzeichen = "T-TT 1", Bezeichnung = "Testbus", Kapazitaet = 8, Status = "Einsatzbereit", Aktiv = true, Betriebsaufnahme = new DateTime(2026, 1, 1) };
        var maintenance = new Wartungen { Fahrzeug = vehicle, InitiativeId = initiativeId, Ort = "Testwerkstatt", LetzterTermin = new DateTime(2026, 1, 1) };
        var damage = new Schaden { Fahrzeug = vehicle, InitiativeId = initiativeId, Beschreibung = "Testschaden", Status = "Offen", Enstanden_Am = new DateTime(2026, 1, 1) };
        db.AddRange(passenger, vehicle, maintenance, damage);
        await db.SaveChangesAsync();
        return (passenger.Id, vehicle.Id, maintenance.Id, damage.Id);
    });

    private static async Task RefusedAsync(string reason, HttpResponseMessage response)
    {
        using (response)
        {
            await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
            Assert.Contains(reason, await response.Content.ReadAsStringAsync());
        }
    }
}
