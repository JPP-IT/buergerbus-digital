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

// Which role may change a driver, and that nobody but admins reaches another initiative, is covered by EndpointRulesApiTests.
[Trait("Bereich", "Fahrerverwaltung")]
[Trait("Anforderung", "F04")]
public sealed class DriverProfileApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private static readonly UpdateFahrerRequest Request = new("0123 / 45-67", "Teststraße 5", "01234", "Testort", "Nur dienstags");

    [Theory]
    [InlineData("+49 (123) 45/67-8", null)]
    [InlineData("0123 456 abends", "Die Telefonnummer darf nur Ziffern, Leerzeichen und die Zeichen + ( ) / - enthalten.")]
    [InlineData("012345678901234567890123456789012345678901234567890", "Das Feld „Telefonnummer“ darf höchstens 50 Zeichen lang sein.")]
    public void PhoneNumberIsChecked(string phone, string? error)
        => Assert.Equal(error, DriverProfileRules.Validate(Request with { Telefonnummer = phone }, Stored()));

    [Fact]
    public void LengthsAreChecked()
    {
        Assert.Null(DriverProfileRules.Validate(new(null, null, null, null, null), Stored()));
        // As much as in the own profile.
        Assert.Null(DriverProfileRules.Validate(new(null, new('a', 200), new('1', 50), new('b', 200), new('c', 1000)), Stored()));
        AssertTooLong("Straße", 200, Request with { Strasse = new('a', 201) });
        AssertTooLong("Postleitzahl", 50, Request with { Postleitzahl = new('1', 51) });
        AssertTooLong("Ort", 200, Request with { Ort = new('b', 201) });
        AssertTooLong("Bemerkung", 1000, Request with { Bemerkung = new('c', 1001) });

        static void AssertTooLong(string field, int length, UpdateFahrerRequest request)
            => Assert.Equal($"Das Feld „{field}“ darf höchstens {length} Zeichen lang sein.", DriverProfileRules.Validate(request, Stored()));
    }

    private static Fahrer Stored() => new() { Benutzer = new() { Nutzername = "", Email = "", PasswortHash = "" } };

    // The user administration checks only the length of a phone number, and older entries can be longer than allowed now.
    [MariaDbFact]
    public async Task OlderEntriesMayStayWhileOthersChange()
    {
        var sender = await api.ClientAsync(TestAccounts.DisponentA);
        var (phone, city, remark) = ("0123 456 abends", new string('b', 220), new string('c', 1100));
        var driver = await CreateDriverAsync(user => (user.Telefonnummer, user.Ort, user.Bemerkung) = (phone, city, remark));
        var unchanged = Request with { Telefonnummer = phone, Ort = city, Bemerkung = remark };

        using var saved = await sender.PutAsJsonAsync($"/api/v1/drivers/{driver.Id}", unchanged);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        var user = await ReadAsync(driver.UserId);
        Assert.Equal((phone, Request.Strasse, city, remark), (user.Telefonnummer, user.Strasse, user.Ort, user.Fahrer!.Bemerkung));

        foreach (var request in new[] { unchanged with { Telefonnummer = "0123 456 morgens" }, unchanged with { Ort = city + "b" } })
        {
            using var refused = await sender.PutAsJsonAsync($"/api/v1/drivers/{driver.Id}", request);
            await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, refused);
        }
    }

    [MariaDbTheory]
    [InlineData(AuthUtils.DisponentRole)]
    [InlineData(AuthUtils.AdminRole)]
    public async Task DispositionChangesContactDataAndRemarkButNothingElse(string role)
    {
        var sender = await api.ClientAsync(role == AuthUtils.AdminRole ? TestAccounts.AdminA : TestAccounts.DisponentA);
        var driver = await CreateDriverAsync(user =>
        {
            (user.Vorname, user.Nachname, user.Telefonnummer) = ("Test", "Person", "0000");
            (user.Fuehrerscheinklasse, user.LetzteG25, user.NaechsteG25) = ("D1", new(2026, 1, 2), new(2031, 1, 2));
            // Stored in UTC, in Germany it is the next day already.
            user.Fahrer!.AngelegtAm = new(2025, 6, 30, 22, 30, 0);
        });
        var client = await api.LoginAsync(driver.Email, SeededApiFixture.Password);
        var before = await ReadProfileAsync(client);

        using var response = await sender.PutAsJsonAsync($"/api/v1/drivers/{driver.Id}", Request with { Ort = "  Testort " });

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var expected = new FahrerListItemDto(driver.Id, driver.UserId, "Test Person", Request.Telefonnummer, "Aktiv", true, Request.Bemerkung,
            "Person", new(2025, 7, 1), []);
        Assert.Equivalent(expected, await response.Content.ReadFromJsonAsync<FahrerListItemDto>(), strict: true);
        Assert.Equivalent(expected, (await ListAsync(sender)).Single(item => item.FahrerId == driver.Id), strict: true);

        // The driver is still signed in and sees the new data in the own profile.
        var after = await ReadProfileAsync(client);
        Assert.Equal(Comparable(before with
        {
            Telefonnummer = Request.Telefonnummer, Strasse = Request.Strasse, Postleitzahl = Request.Postleitzahl, Ort = Request.Ort,
            Bemerkung = Request.Bemerkung, Fahrer = before.Fahrer! with { Bemerkung = Request.Bemerkung }
        }), Comparable(after));
    }

    // Lists compare by reference in a record. The versions follow the other fields, see DataVersionApiTests.
    private static object Comparable(UserProfileDto profile)
        => (string.Join(",", profile.Roles), profile with { Roles = null!, Version = "", Fahrer = profile.Fahrer! with { Version = "" } });

    [MariaDbFact]
    public async Task DriverChangesTheOwnProfileAndTheDispositionSeesIt()
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var driver = await CreateDriverAsync(user => (user.Telefonnummer, user.Bemerkung, user.Fahrer!.Bemerkung) = ("0000", "Alt", "Alt"));
        var client = await api.LoginAsync(driver.Email, SeededApiFixture.Password);
        var before = await ReadProfileAsync(client);
        // As the profile page sends it.
        var own = new UpdateUserProfileRequest("Erika", "Beispiel", before.Username, "Eigene Straße 1", "00000", "Eigenort", "D1",
            new(2026, 1, 2), new(2031, 1, 2), "0123 4567", "Nur vormittags", null, new UpdateFahrerProfileRequest("Nur vormittags", null));

        await SaveOwnAsync(own);

        var expected = before with
        {
            Vorname = own.Vorname, Nachname = own.Nachname, Strasse = own.Strasse, Postleitzahl = own.Postleitzahl, Ort = own.Ort,
            Fuehrerscheinklasse = own.Fuehrerscheinklasse, LetzteG25 = own.LetzteG25, NaechsteG25 = own.NaechsteG25,
            Telefonnummer = own.Telefonnummer, Bemerkung = own.Bemerkung, Fahrer = before.Fahrer! with { Bemerkung = own.Bemerkung }
        };
        Assert.Equal(Comparable(expected), Comparable(await ReadProfileAsync(client)));
        Assert.Equal(("Erika Beispiel", "Beispiel", "0123 4567", "Nur vormittags", true), await ListedAsync());

        // Both change the same data, one after the other.
        using var changed = await dispatcher.PutAsJsonAsync($"/api/v1/drivers/{driver.Id}", Request);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, changed);
        await SaveOwnAsync(own with { Telefonnummer = null, Bemerkung = "Wieder ganztags", Fahrer = new("Wieder ganztags", null) });
        Assert.Equal(("Erika Beispiel", "Beispiel", null, "Wieder ganztags", true), await ListedAsync());

        async Task SaveOwnAsync(UpdateUserProfileRequest request)
        {
            using var response = await client.PutAsJsonAsync($"/api/v1/users/{driver.UserId}", request);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        }

        async Task<(string, string?, string?, string?, bool)> ListedAsync()
        {
            var entry = (await ListAsync(dispatcher)).Single(item => item.FahrerId == driver.Id);
            return (entry.Name, entry.Nachname, entry.Telefonnummer, entry.Bemerkung, entry.Aktiv);
        }
    }

    // The disposition has its own request for a driver. The one of the account would also reach name and licence.
    [MariaDbTheory]
    [InlineData("disponent.a")]
    [InlineData("fahrer.a")]
    public async Task TheAccountOfADriverIsClosedForOthers(string accountKey)
    {
        var sender = await api.ClientAsync(TestAccounts.ByKey(accountKey));
        var driver = await CreateDriverAsync(user => (user.Nachname, user.Ort) = ("Person", "Altort"));

        using var response = await sender.PutAsJsonAsync($"/api/v1/users/{driver.UserId}", new UpdateUserProfileRequest(
            "Test", "Anders", "Test Anders", null, null, "Neuort", "B", null, null, null, null, null, new UpdateFahrerProfileRequest("Anders", null)));

        await ApiAssert.StatusAsync(HttpStatusCode.Forbidden, response);
        var user = await ReadAsync(driver.UserId);
        Assert.Equal(("Person", "Altort", null, null), (user.Nachname, user.Ort, user.Fuehrerscheinklasse, user.Fahrer!.Bemerkung));
    }

    [MariaDbFact]
    public async Task EmptyFieldsAreCleared()
    {
        var sender = await api.ClientAsync(TestAccounts.DisponentA);
        var driver = await CreateDriverAsync(user =>
        {
            (user.Telefonnummer, user.Strasse, user.Postleitzahl, user.Ort, user.Bemerkung) = ("0000", "Alt 1", "11111", "Altort", "Alt");
            user.Fahrer!.Bemerkung = "Alt";
        });

        using var response = await sender.PutAsJsonAsync($"/api/v1/drivers/{driver.Id}", new UpdateFahrerRequest("", " ", null, "", ""));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var user = await ReadAsync(driver.UserId);
        Assert.All(new[] { user.Telefonnummer, user.Strasse, user.Postleitzahl, user.Ort, user.Bemerkung, user.Fahrer!.Bemerkung }, Assert.Null);
    }

    // From before the person became a driver. The dialog shows it, because the driver has none.
    [MariaDbFact]
    public async Task RemarkThatOnlyTheAccountHasCanBeCleared()
    {
        var sender = await api.ClientAsync(TestAccounts.DisponentA);
        var driver = await CreateDriverAsync(user => user.Bemerkung = "Alt");

        using var response = await sender.PutAsJsonAsync($"/api/v1/drivers/{driver.Id}", Request with { Bemerkung = "" });

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var user = await ReadAsync(driver.UserId);
        Assert.Equal((Request.Telefonnummer, null, null), (user.Telefonnummer, user.Bemerkung, user.Fahrer!.Bemerkung));
    }

    // The remark of the account and the one of the driver can differ, for example when the role was added later.
    [MariaDbFact]
    public async Task UnchangedRemarkLeavesTheOneOfTheAccountAlone()
    {
        var sender = await api.ClientAsync(TestAccounts.DisponentA);
        var driver = await CreateDriverAsync(user => (user.Bemerkung, user.Fahrer!.Bemerkung) = ("Neu vom Fahrer", "Alt"));

        using var phone = await sender.PutAsJsonAsync($"/api/v1/drivers/{driver.Id}", Request with { Bemerkung = "Alt" });
        await ApiAssert.StatusAsync(HttpStatusCode.OK, phone);
        var user = await ReadAsync(driver.UserId);
        Assert.Equal((Request.Telefonnummer, "Neu vom Fahrer", "Alt"), (user.Telefonnummer, user.Bemerkung, user.Fahrer!.Bemerkung));

        using var remark = await sender.PutAsJsonAsync($"/api/v1/drivers/{driver.Id}", Request);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, remark);
        user = await ReadAsync(driver.UserId);
        Assert.Equal((Request.Bemerkung, Request.Bemerkung), (user.Bemerkung, user.Fahrer!.Bemerkung));
    }

    [MariaDbFact]
    public async Task InvalidEntriesAreRefusedWithAReasonAndNothingIsSaved()
    {
        var sender = await api.ClientAsync(TestAccounts.DisponentA);
        var driver = await CreateDriverAsync(user => user.Ort = "Altort");

        using var response = await sender.PutAsJsonAsync($"/api/v1/drivers/{driver.Id}", Request with { Telefonnummer = "abends" });

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.StartsWith("Die Telefonnummer darf nur", await response.Content.ReadFromJsonAsync<string>());
        Assert.Equal("Altort", (await ReadAsync(driver.UserId)).Ort);
    }

    [MariaDbTheory]
    [InlineData("role")]
    [InlineData("account")]
    [InlineData("driver")]
    public async Task DispositionSeesInactiveDriversOnlyOnRequest(string missing)
    {
        var sender = await api.ClientAsync(TestAccounts.DisponentA);
        var driver = await CreateInactiveDriverAsync(missing);

        Assert.DoesNotContain(await ListAsync(sender), item => item.FahrerId == driver.Id);
        Assert.DoesNotContain(await ListAsync(sender, "?includeInactive=false"), item => item.FahrerId == driver.Id);
        var all = await ListAsync(sender, "?includeInactive=true");

        var entry = Assert.Single(all, item => item.FahrerId == driver.Id);
        Assert.Equal((false, "Inaktiv"), (entry.Aktiv, entry.Status));
        var active = Assert.Single(all, item => item.FahrerId == api.Data.DriverIds[TestAccounts.FahrerA.Key]);
        Assert.Equal((true, "Aktiv"), (active.Aktiv, active.Status));
    }

    [MariaDbFact]
    public async Task InactiveDriversOfAnotherInitiativeStayHidden()
    {
        var driver = await CreateInactiveDriverAsync("driver");

        var other = await ListAsync(await api.ClientAsync(TestAccounts.DisponentB), "?includeInactive=true");

        Assert.NotEmpty(other);
        Assert.DoesNotContain(other, item => item.FahrerId == driver.Id);
    }

    [MariaDbFact]
    public async Task AdminFiltersByInitiativeAndStatus()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var (active, inactive) = (await CreateDriverAsync(_ => { }), await CreateInactiveDriverAsync("driver"));
        var (foreignActive, foreignInactive) = (await CreateDriverAsync(_ => { }), await CreateInactiveDriverAsync("account"));
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == foreignActive.UserId || user.Id == foreignInactive.UserId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.InitiativeId, api.Data.InitiativeB)));
        int[] all = [active.Id, inactive.Id, foreignActive.Id, foreignInactive.Id];

        // Without an initiative it is the one of the admin.
        Assert.Equal([active.Id], await FilterAsync(""));
        Assert.Equal([active.Id, inactive.Id], await FilterAsync("?includeInactive=true"));
        Assert.Equal([active.Id], await FilterAsync($"?initiativeId={api.Data.InitiativeA}"));
        Assert.Equal([foreignActive.Id], await FilterAsync($"?initiativeId={api.Data.InitiativeB}"));
        Assert.Equal([foreignActive.Id, foreignInactive.Id], await FilterAsync($"?initiativeId={api.Data.InitiativeB}&includeInactive=true"));

        async Task<int[]> FilterAsync(string query) => [.. (await ListAsync(admin, query)).Select(item => item.FahrerId).Where(all.Contains)];
    }

    [MariaDbTheory]
    [InlineData("disponent.a")]
    [InlineData("fahrer.a")]
    public async Task OthersFilterOnlyByTheirOwnInitiative(string accountKey)
    {
        var client = await api.ClientAsync(TestAccounts.ByKey(accountKey));

        foreach (var list in new[] { "drivers", "absences" })
        {
            using var own = await client.GetAsync($"/api/v1/{list}?initiativeId={api.Data.InitiativeA}");
            await ApiAssert.StatusAsync(HttpStatusCode.OK, own);
            using var foreign = await client.GetAsync($"/api/v1/{list}?initiativeId={api.Data.InitiativeB}&includeInactive=true");
            await ApiAssert.StatusAsync(HttpStatusCode.Forbidden, foreign);
        }
    }

    [MariaDbFact]
    public async Task DriversDoNotSeeInactiveOnes()
    {
        await CreateInactiveDriverAsync("driver");

        var own = await ListAsync(await api.ClientAsync(TestAccounts.FahrerA), "?includeInactive=true");

        Assert.Equal(api.Data.DriverIds[TestAccounts.FahrerA.Key], Assert.Single(own).FahrerId);
    }

    [MariaDbTheory]
    [InlineData("role")]
    [InlineData("account")]
    [InlineData("driver")]
    public async Task OnlyActiveDriversCanBeChanged(string missing)
    {
        var sender = await api.ClientAsync(TestAccounts.DisponentA);
        var driver = await CreateInactiveDriverAsync(missing);

        using var response = await sender.PutAsJsonAsync($"/api/v1/drivers/{driver.Id}", Request);

        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, response);
        Assert.Null((await ReadAsync(driver.UserId)).Telefonnummer);
    }

    [MariaDbFact]
    public async Task LogNamesTheChangedFieldsButNotTheirContent()
    {
        var sender = await api.ClientAsync(TestAccounts.DisponentA);
        var driver = await CreateDriverAsync(user => user.Ort = Request.Ort);

        // The second time nothing changes.
        for (var i = 0; i < 2; i++)
        {
            using var response = await sender.PutAsJsonAsync($"/api/v1/drivers/{driver.Id}", Request);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        }

        var senderId = (await ReadProfileAsync(sender)).Id;
        var entry = await api.WithDbAsync(db => db.AuditLogs.AsNoTracking()
            .SingleAsync(item => item.Action == "DriverUpdated" && item.EntityId == driver.UserId.ToString()));
        Assert.Equal((senderId, api.Data.InitiativeA), (entry.UserId, entry.InitiativeId));
        using var metadata = JsonDocument.Parse(entry.MetadataJson!);
        Assert.Equal(["Bemerkung", "Bemerkung zum Fahrerprofil", "Postleitzahl", "Straße", "Telefonnummer"],
            metadata.RootElement.GetProperty("changes").EnumerateArray().Select(field => field.GetString()));
        foreach (var content in new[] { Request.Telefonnummer!, "Teststra", Request.Postleitzahl!, Request.Bemerkung! })
            Assert.DoesNotContain(content, entry.MetadataJson);
    }

    private static async Task<FahrerListItemDto[]> ListAsync(HttpClient client, string query = "")
        => (await client.GetFromJsonAsync<FahrerListItemDto[]>($"/api/v1/drivers{query}"))!;

    private Task<(int UserId, int Id, string Email)> CreateInactiveDriverAsync(string missing)
        => CreateDriverAsync(user =>
        {
            if (missing == "role") user.BenutzerRollen.Clear();
            user.Aktiv = missing != "account";
            user.Fahrer!.Aktiv = missing != "driver";
        });

    private async Task<(int UserId, int Id, string Email)> CreateDriverAsync(Action<Benutzer> prepare)
    {
        var (userId, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var id = await api.WithDbAsync(async db =>
        {
            var user = await db.Benutzer.Include(item => item.Fahrer).Include(item => item.BenutzerRollen).SingleAsync(item => item.Id == userId);
            prepare(user);
            await db.SaveChangesAsync();
            return user.Fahrer!.Id;
        });
        return (userId, id, email);
    }

    private Task<Benutzer> ReadAsync(int userId)
        => api.WithDbAsync(db => db.Benutzer.AsNoTracking().Include(item => item.Fahrer).SingleAsync(item => item.Id == userId));

    private static async Task<UserProfileDto> ReadProfileAsync(HttpClient client)
        => (await client.GetFromJsonAsync<UserProfileDto>("/api/v1/users/me"))!;
}
