using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuergerbusAPI.Tests;

// What people enter for an account ends up in mails, lists and the log, so its length is limited.
[Trait("Bereich", "Eingaben")]
[Trait("Anforderung", "P6")]
public sealed class AccountInputApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    [MariaDbTheory]
    [InlineData("username", "Benutzername", 100)]
    [InlineData("vorname", "Vorname", 200)]
    [InlineData("nachname", "Nachname", 200)]
    [InlineData("strasse", "Straße", 200)]
    [InlineData("postleitzahl", "Postleitzahl", 50)]
    [InlineData("ort", "Ort", 200)]
    [InlineData("fuehrerscheinklasse", "Führerscheinklasse", 50)]
    [InlineData("telefonnummer", "Telefonnummer", 50)]
    [InlineData("bemerkung", "Bemerkung", 1000)]
    [InlineData("fahrer", "Bemerkung zum Fahrerprofil", 1000)]
    public async Task AProfileFieldIsOnlySavedUpToItsLimit(string field, string label, int limit)
    {
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var client = await api.LoginAsync(email, SeededApiFixture.Password);

        using var tooLong = await SaveAsync(client, id, field, Text(limit + 1));
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, tooLong);
        Assert.Equal($"Das Feld „{label}“ darf höchstens {limit} Zeichen lang sein.", await tooLong.Content.ReadFromJsonAsync<string>());

        using var longest = await SaveAsync(client, id, field, Text(limit));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, longest);
    }

    // Accounts from before the limits stay usable: only what somebody changes has to keep to them.
    [MariaDbFact]
    public async Task FormerLongerValuesCanStillBeSaved()
    {
        var (id, _) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var username = $"{Guid.NewGuid():N}{Text(300)}";
        var remark = Text(3_000);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id).ExecuteUpdateAsync(setters => setters
            .SetProperty(user => user.Nutzername, username)
            .SetProperty(user => user.Ort, Text(400) + " ")
            .SetProperty(user => user.Bemerkung, remark)));
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        // The page removes blanks at the ends and sends the same remark for the account and for the driver profile.
        var unchanged = new Dictionary<string, object?>
        {
            ["username"] = username, ["ort"] = Text(400), ["bemerkung"] = remark,
            ["fahrer"] = new { bemerkung = remark }, ["telefonnummer"] = "0000 1"
        };
        using var saved = await admin.PutAsJsonAsync($"/api/v1/users/{id}", unchanged);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        Assert.Equal("0000 1", (await saved.Content.ReadFromJsonAsync<UserProfileDto>())!.Telefonnummer);

        using var changed = await admin.PutAsJsonAsync($"/api/v1/users/{id}",
            new Dictionary<string, object?>(unchanged) { ["ort"] = Text(401) });
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, changed);
    }

    // A year that was not typed to the end, and one far ahead.
    [MariaDbTheory]
    [InlineData("letzteG25", "Letzte G25", "0027-03-15")]
    [InlineData("letzteG25", "Letzte G25", "2101-01-01")]
    [InlineData("naechsteG25", "Nächste G25", "0027-03-15")]
    [InlineData("naechsteG25", "Nächste G25", "2101-01-01")]
    public async Task ADateOfTheG25FarAwayIsRefused(string field, string label, string date)
    {
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);

        foreach (var client in new[] { await api.LoginAsync(email, SeededApiFixture.Password), await api.ClientAsync(TestAccounts.AdminA) })
        {
            using var refused = await SaveAsync(client, id, field, date);
            await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, refused);
            Assert.Equal($"Das Datum im Feld „{label}“ muss zwischen 2020 und 2100 liegen.", await refused.Content.ReadFromJsonAsync<string>());
        }

        Assert.True(await api.WithDbAsync(db => db.Benutzer.AnyAsync(user => user.Id == id && user.LetzteG25 == null && user.NaechsteG25 == null)));
    }

    // Dates from before this limit can stay until somebody corrects them.
    [MariaDbFact]
    public async Task FormerDatesOfTheG25CanStillBeSaved()
    {
        var (id, _) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var former = new DateTime(27, 3, 15);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id).ExecuteUpdateAsync(setters => setters
            .SetProperty(user => user.LetzteG25, former).SetProperty(user => user.NaechsteG25, former)));
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var profile = new Dictionary<string, object?>
        {
            ["username"] = $"Test {Guid.NewGuid():N}", ["letzteG25"] = "0027-03-15", ["naechsteG25"] = "0027-03-15", ["ort"] = "Musterstadt"
        };

        using var unchanged = await admin.PutAsJsonAsync($"/api/v1/users/{id}", profile);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, unchanged);
        using var corrected = await admin.PutAsJsonAsync($"/api/v1/users/{id}", new Dictionary<string, object?>(profile) { ["letzteG25"] = "2026-03-15" });
        await ApiAssert.StatusAsync(HttpStatusCode.OK, corrected);

        var saved = (await corrected.Content.ReadFromJsonAsync<UserProfileDto>())!;
        Assert.Equal((new DateTime(2026, 3, 15), former, "Musterstadt"), (saved.LetzteG25, saved.NaechsteG25, saved.Ort));
    }

    // The same words with many blanks behind them are longer than what was saved.
    [MariaDbTheory]
    [InlineData("vorname")]
    [InlineData("telefonnummer")]
    [InlineData("bemerkung")]
    [InlineData("fahrer")]
    public async Task BlanksDoNotGetAroundTheLimit(string field)
    {
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var client = await api.LoginAsync(email, SeededApiFixture.Password);
        using var saved = await SaveAsync(client, id, field, "Test");
        await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);

        using var padded = await SaveAsync(client, id, field, "Test" + new string(' ', 5_000));

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, padded);
    }

    [MariaDbTheory]
    [InlineData(101, null, "Das Feld „Name“ darf höchstens 100 Zeichen lang sein.")]
    [InlineData(20, 255, "Das Feld „E-Mail“ darf höchstens 254 Zeichen lang sein.")]
    public async Task ANewAccountKeepsToTheLimits(int nameLength, int? emailLength, string message)
    {
        const string domain = "@example.invalid";
        var email = Guid.NewGuid().ToString("N") + domain;
        if (emailLength is { } length)
            email = Text(length - email.Length) + email;

        await AssertNotCreatedAsync(Text(nameLength), email, message);
    }

    // Everything besides the bare address would end up in the login and in the recipient line of mails.
    [MariaDbTheory]
    [InlineData("Probe <probe@example.invalid>")]
    [InlineData("<probe@example.invalid>")]
    [InlineData("\"Probe\" probe@example.invalid")]
    [InlineData("probe@example.invalid (Probe)")]
    [InlineData("probe")]
    public async Task ANewAccountNeedsABareAddress(string email)
        => await AssertNotCreatedAsync($"Test {Guid.NewGuid():N}", email, "E-Mail ist ungültig.");

    [MariaDbTheory]
    [InlineData("POST", "/api/v1/users", "{}")]
    [InlineData("POST", "/api/v1/users", "null")]
    [InlineData("POST", "/api/v1/users", """{"name":null,"email":null,"roleId":1,"initiativeId":1}""")]
    [InlineData("PUT", "/api/v1/users/{id}", "{}")]
    [InlineData("PUT", "/api/v1/users/{id}", "null")]
    [InlineData("PUT", "/api/v1/users/{id}", """{"username":null,"fahrer":{}}""")]
    public async Task EmptyInputIsRefused(string method, string path, string body)
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var (id, _) = await api.CreateExtraAccountAsync();
        using var request = new HttpRequestMessage(new HttpMethod(method), path.Replace("{id}", $"{id}"))
        {
            Content = JsonContent.Create(JsonNode.Parse(body))
        };

        using var response = await admin.SendAsync(request);

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
    }

    // Names from before the limits and names of rides or vehicles would otherwise fill the log with every change.
    [MariaDbFact]
    public async Task TheLogKeepsOnlyTheBeginningOfLongTexts()
    {
        var entityId = Guid.NewGuid().ToString("N");
        await api.WithScopeAsync(async services =>
        {
            await services.GetRequiredService<AuditService>().WriteAsync("Updated", "Test", "Success", entityId: entityId, metadata: new
            {
                title = Text(100_000), number = 7, changes = new Dictionary<string, string> { ["kurz"] = "1 → 2" }, names = new[] { Text(498) + "\U0001F68C\U0001F68C" }
            });
            return true;
        });

        var stored = await api.WithDbAsync(db => db.AuditLogs.Where(entry => entry.EntityId == entityId)
            .Select(entry => entry.MetadataJson).SingleAsync());
        var metadata = JsonDocument.Parse(stored!).RootElement;
        Assert.Equal(Text(499) + "…", metadata.GetProperty("title").GetString());
        // A character of two parts is not cut in half.
        Assert.Equal(Text(498) + "…", metadata.GetProperty("names")[0].GetString());
        Assert.Equal(7, metadata.GetProperty("number").GetInt32());
        Assert.Equal("1 → 2", metadata.GetProperty("changes").GetProperty("kurz").GetString());
    }

    private async Task AssertNotCreatedAsync(string name, string email, string message)
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        using var response = await admin.PostAsJsonAsync("/api/v1/users",
            new CreateBenutzerRequest(name, email, api.Data.RoleIds[AuthUtils.GastRole], api.Data.InitiativeA));

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.Equal(message, await response.Content.ReadFromJsonAsync<string>());
        Assert.False(await api.WithDbAsync(db => db.Benutzer.AnyAsync(user => user.Email == email)));
    }

    private static Task<HttpResponseMessage> SaveAsync(HttpClient client, int id, string field, string value)
    {
        var body = new Dictionary<string, object?> { ["username"] = $"Test {Guid.NewGuid():N}" };
        body[field] = field == "fahrer" ? new { bemerkung = value } : value;
        return client.PutAsJsonAsync($"/api/v1/users/{id}", body);
    }

    private static string Text(int length) => new('a', length);
}
