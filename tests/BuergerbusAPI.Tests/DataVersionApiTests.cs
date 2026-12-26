using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// Whoever saves a regular passenger, a target address, a vehicle or a driver later does not take back what somebody
// else has changed since the form was opened. Rides have the same, see RideVersionApiTests.
[Trait("Bereich", "Stammdaten")]
[Trait("Anforderung", "F13")]
public sealed class DataVersionApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    // The form of each kind, with one field for the own change and one for that of somebody else.
    private static readonly Dictionary<string, (JsonObject Form, string Mine, string Theirs)> Kinds = new()
    {
        ["passengers"] = (new() { ["vorname"] = "Anna", ["nachname"] = "Testgast", ["adresse"] = "Teststraße 1", ["hinweise"] = null, ["handynummer"] = null, ["aktiv"] = true }, "hinweise", "handynummer"),
        ["target-addresses"] = (new() { ["bezeichnung"] = "Testklinik", ["adresse"] = "Teststraße 2", ["hinweise"] = null }, "hinweise", "adresse"),
        ["vehicles"] = (new() { ["kennzeichen"] = "T-TT 1", ["bezeichnung"] = "Testbus", ["kapazitaet"] = 8, ["kilometerstand"] = 100, ["betriebsaufnahme"] = "2024-01-01", ["bemerkung"] = null, ["status"] = "Einsatzbereit" }, "bemerkung", "status"),
        ["drivers"] = (new() { ["telefonnummer"] = null, ["strasse"] = null, ["postleitzahl"] = null, ["ort"] = null, ["bemerkung"] = null }, "bemerkung", "telefonnummer")
    };

    public static TheoryData<string> AllKinds => [.. Kinds.Keys];

    [MariaDbTheory]
    [MemberData(nameof(AllKinds))]
    public async Task AFormOpenedBeforeAnotherChangeOverwritesNothing(string kind)
    {
        var (form, mine, theirs) = Kinds[kind];
        var id = await AddAsync(kind);
        var seen = await VersionAsync(kind, id);

        using (var first = await SaveAsync(TestAccounts.AdminA, kind, id, seen, With(form, theirs, "1234")))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, first);
        var current = await VersionAsync(kind, id);
        var entries = await CountEntriesAsync(kind, id);
        Assert.NotEqual(seen, current);

        foreach (var unreadable in new[] { "", "abc", new string('x', 500) })
            await AssertRefusedAsync(HttpStatusCode.PreconditionRequired, "lade die Seite neu", await SaveAsync(TestAccounts.DisponentA, kind, id, unreadable, With(form, mine, "Von mir")));
        var problem = await AssertRefusedAsync(HttpStatusCode.Conflict, "inzwischen geändert", await SaveAsync(TestAccounts.DisponentA, kind, id, seen, With(form, mine, "Von mir")));
        Assert.True(problem.GetProperty("inzwischenGeaendert").GetBoolean());

        Assert.Equal(current, await VersionAsync(kind, id));
        Assert.Equal(entries, await CountEntriesAsync(kind, id));

        // Both changes together, as the form sends them once it has the current state.
        using var saved = await SaveAsync(TestAccounts.DisponentA, kind, id, current, With(With(form, theirs, "1234"), mine, "Von mir"));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        Assert.Equal(entries + 1, await CountEntriesAsync(kind, id));
    }

    // A page from before the update sends no version at all.
    [Fact]
    public void AFormWithoutAVersionIsAskedToReload()
        => Assert.Equal(StatusCodes.Status428PreconditionRequired, Assert.IsType<ProblemHttpResult>(DataVersion.RefuseOutdated(null, new string('0', 32), "")).StatusCode);

    // An older form is refused because it is outdated, not because of what is in it.
    [MariaDbTheory]
    [InlineData("passengers", "hinweise")]
    [InlineData("vehicles", "bemerkung")]
    [InlineData("drivers", "bemerkung")]
    public async Task TheChangeIsNamedBeforeAnythingElse(string kind, string field)
    {
        var (form, _, theirs) = Kinds[kind];
        var id = await AddAsync(kind);
        var seen = await VersionAsync(kind, id);
        using (var first = await SaveAsync(TestAccounts.AdminA, kind, id, seen, With(form, theirs, "1234")))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, first);

        await AssertRefusedAsync(HttpStatusCode.Conflict, "inzwischen geändert", await SaveAsync(TestAccounts.DisponentA, kind, id, seen, With(form, field, new string('x', 2000))));
    }

    // Both have opened the same form.
    [MariaDbTheory]
    [MemberData(nameof(AllKinds))]
    public async Task OfTwoFormsSavedAtTheSameTimeOnlyOneCounts(string kind)
    {
        var (form, mine, theirs) = Kinds[kind];
        var id = await AddAsync(kind);
        for (var round = 0; round < 5; round++)
        {
            var seen = await VersionAsync(kind, id);

            var answers = await Task.WhenAll(
                SaveAsync(TestAccounts.DisponentA, kind, id, seen, With(form, mine, $"Runde {round}")),
                SaveAsync(TestAccounts.AdminA, kind, id, seen, With(form, theirs, $"{round}{round}")));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(answer => answer.StatusCode).Order());
            foreach (var answer in answers)
                answer.Dispose();
        }
    }

    // Saving again right away goes on from the answer, and saving without a change does not disturb anybody.
    [MariaDbTheory]
    [InlineData("passengers")]
    [InlineData("target-addresses")]
    [InlineData("vehicles")]
    public async Task TheAnswerHasTheVersionOfWhatIsStored(string kind)
    {
        var (form, mine, _) = Kinds[kind];
        var id = await AddAsync(kind);
        var changed = With(form, mine, "  Mit Leerzeichen, Ümlaut und 🚌  ");

        var version = await ReadVersionAsync(await SaveAsync(TestAccounts.DisponentA, kind, id, await VersionAsync(kind, id), changed));
        Assert.Equal(await VersionAsync(kind, id), version);

        Assert.Equal(version, await ReadVersionAsync(await SaveAsync(TestAccounts.DisponentA, kind, id, version, changed)));
    }

    // A new field of a form has to be in DataVersion too, or a change of it would be overwritten unseen.
    [MariaDbTheory]
    [InlineData("passengers", typeof(CreateFahrgastDto))]
    [InlineData("target-addresses", typeof(SaveZieladresseRequest))]
    [InlineData("vehicles", typeof(UpdateFahrzeugRequest))]
    [InlineData("drivers", typeof(UpdateFahrerRequest))]
    public async Task EveryFieldOfTheFormCounts(string kind, Type request)
    {
        // The last use follows the rides.
        foreach (var field in request.GetProperties().Select(property => JsonNamingPolicy.CamelCase.ConvertName(property.Name)).Except(["version", "letzteNutzung"]))
        {
            var id = await AddAsync(kind);
            var seen = await VersionAsync(kind, id);
            var form = (JsonObject)Kinds[kind].Form.DeepClone();
            form[field] = field switch
            {
                "initiativeId" => api.Data.InitiativeB,
                "aktiv" => false,
                "kapazitaet" or "kilometerstand" => 5,
                "betriebsaufnahme" => "2023-01-01",
                "email" => "gast@example.invalid",
                _ => "1234"
            };

            using var saved = await SaveAsync(TestAccounts.AdminA, kind, id, seen, form);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
            Assert.True(seen != await VersionAsync(kind, id), $"{field} fehlt in DataVersion.");
        }
    }

    // Otherwise somebody would be told about a change that the form does not even have.
    [MariaDbFact]
    public async Task WhatTheFormDoesNotSaveDoesNotCount()
    {
        var (passenger, vehicle, driver) = (await AddAsync("passengers"), await AddAsync("vehicles"), await AddAsync("drivers"));
        var before = (await VersionAsync("passengers", passenger), await VersionAsync("vehicles", vehicle), await VersionAsync("drivers", driver));

        await api.WithDbAsync(async db =>
        {
            (await db.Fahrgaeste.SingleAsync(item => item.Id == passenger)).LetzteNutzung = DateTime.UtcNow.AddDays(3);
            db.Schaeden.Add(new Schaden { FahrzeugId = vehicle, InitiativeId = api.Data.InitiativeA, Beschreibung = "Testschaden", Status = "Offen", Enstanden_Am = new DateTime(2026, 1, 1) });
            var user = (await db.Fahrer.Include(item => item.Benutzer).SingleAsync(item => item.Id == driver)).Benutzer!;
            (user.Vorname, user.Nachname) = ("Neu", "Neu");
            return await db.SaveChangesAsync();
        });

        Assert.Equal(before, (await VersionAsync("passengers", passenger), await VersionAsync("vehicles", vehicle), await VersionAsync("drivers", driver)));
    }

    // A remark from before the person became a driver is only with the account. The form shows it, and saving copies it.
    [MariaDbFact]
    public async Task TheRemarkOfADriverCountsAsTheFormShowsIt()
    {
        var id = await AddAsync("drivers");
        async Task<string> WithRemarksAsync(string account, string? driver)
        {
            await api.WithDbAsync(async db =>
            {
                var stored = await db.Fahrer.Include(item => item.Benutzer).SingleAsync(item => item.Id == id);
                (stored.Benutzer!.Bemerkung, stored.Bemerkung) = (account, driver);
                return await db.SaveChangesAsync();
            });
            return await VersionAsync("drivers", id);
        }

        var seen = await WithRemarksAsync("Alt", null);
        using (var unchanged = await SaveAsync(TestAccounts.DisponentA, "drivers", id, seen, With(Kinds["drivers"].Form, "bemerkung", "Alt")))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, unchanged);
        Assert.Equal(seen, await VersionAsync("drivers", id));

        Assert.NotEqual(seen, await WithRemarksAsync("Alt", "Neu"));
        Assert.NotEqual(seen, await WithRemarksAsync("Neu", "Alt"));
    }

    // The nightly job makes passengers inactive. A form that is still open must not undo it unseen.
    [MariaDbFact]
    public async Task AChangeByTheApplicationItselfCountsToo()
    {
        var id = await AddAsync("passengers");
        var seen = await VersionAsync("passengers", id);
        await api.WithDbAsync(db => db.Fahrgaeste.Where(item => item.Id == id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Aktiv, false)));

        await AssertRefusedAsync(HttpStatusCode.Conflict, "inzwischen geändert", await SaveAsync(TestAccounts.DisponentA, "passengers", id, seen, Kinds["passengers"].Form));
    }

    // They do not see the remark, and the version would tell when it changes.
    [MariaDbFact]
    public async Task DriversGetNoVersionOfAVehicle()
    {
        var id = await AddAsync("vehicles");
        var seen = await (await api.ClientAsync(TestAccounts.FahrerA)).GetFromJsonAsync<JsonElement>("/api/v1/vehicles");

        Assert.Equal(JsonValueKind.Null, seen.EnumerateArray().Single(item => item.GetProperty("id").GetInt32() == id).GetProperty("version").ValueKind);
    }

    private static JsonObject With(JsonObject form, string field, string value)
    {
        var changed = (JsonObject)form.DeepClone();
        changed[field] = value;
        return changed;
    }

    private async Task<HttpResponseMessage> SaveAsync(TestAccount account, string kind, int id, string version, JsonObject form)
    {
        var sent = With(form, "version", version);
        if (kind != "drivers")
            sent["initiativeId"] ??= api.Data.InitiativeA;
        return await (await api.ClientAsync(account)).PutAsJsonAsync($"/api/v1/{kind}/{id}", sent);
    }

    // As the form gets it: that of a driver loads the profile.
    private async Task<string> VersionAsync(string kind, int id)
    {
        var client = await api.ClientAsync(TestAccounts.AdminA);
        if (kind == "drivers")
        {
            var userId = await api.WithDbAsync(db => db.Fahrer.Where(item => item.Id == id).Select(item => item.BenutzerId).SingleAsync());
            return (await client.GetFromJsonAsync<JsonElement>($"/api/v1/users/{userId}")).GetProperty("fahrer").GetProperty("version").GetString()!;
        }

        var list = await client.GetFromJsonAsync<JsonElement>($"/api/v1/{kind}");
        return list.EnumerateArray().Single(item => item.GetProperty("id").GetInt32() == id).GetProperty("version").GetString()!;
    }

    private static async Task<string> ReadVersionAsync(HttpResponseMessage response)
    {
        using (response)
        {
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetString()!;
        }
    }

    private static async Task<JsonElement> AssertRefusedAsync(HttpStatusCode status, string reason, HttpResponseMessage response)
    {
        using (response)
        {
            await ApiAssert.StatusAsync(status, response);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Contains(reason, problem.GetProperty("detail").GetString());
            return problem;
        }
    }

    private Task<int> CountEntriesAsync(string kind, int id) => api.WithDbAsync(async db =>
    {
        var entity = kind switch { "passengers" => "Passenger", "target-addresses" => "TargetAddress", "vehicles" => "Vehicle", _ => "Driver" };
        var entityId = kind == "drivers" ? await db.Fahrer.Where(item => item.Id == id).Select(item => item.BenutzerId).SingleAsync() : id;
        return await db.AuditLogs.CountAsync(entry => entry.EntityType == entity && entry.EntityId == entityId.ToString());
    });

    private async Task<int> AddAsync(string kind)
    {
        if (kind == "drivers")
        {
            var (userId, _) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
            return await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == userId).Select(item => item.Id).SingleAsync());
        }

        return await api.WithDbAsync(async db =>
        {
            var initiativeId = api.Data.InitiativeA;
            object added = kind switch
            {
                "passengers" => new Fahrgast { InitiativeId = initiativeId, Vorname = "Anna", Nachname = "Testgast", Adresse = "Teststraße 1", Aktiv = true, AngelegtAm = DateTime.UtcNow },
                "target-addresses" => new Zieladresse { InitiativeId = initiativeId, Bezeichnung = "Testklinik", Adresse = "Teststraße 2" },
                _ => new Fahrzeug { InitiativeId = initiativeId, Kennzeichen = "T-TT 1", Bezeichnung = "Testbus", Kapazitaet = 8, Kilometerstand = 100, Betriebsaufnahme = new DateTime(2024, 1, 1), Status = "Einsatzbereit", Aktiv = true }
            };
            db.Add(added);
            await db.SaveChangesAsync();
            return (int)db.Entry(added).Property("Id").CurrentValue!;
        });
    }
}
