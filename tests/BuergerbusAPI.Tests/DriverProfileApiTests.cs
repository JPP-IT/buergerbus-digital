using System.Net;
using System.Net.Http.Json;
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
    [InlineData("012345678901234567890123456789012345678901234567890", "Die Telefonnummer darf höchstens 50 Zeichen lang sein.")]
    public void PhoneNumberIsChecked(string phone, string? error)
        => Assert.Equal(error, DriverProfileRules.Validate(Request with { Telefonnummer = phone }));

    [Fact]
    public void LengthsAreChecked()
    {
        Assert.Null(DriverProfileRules.Validate(new(null, null, null, null, null)));
        Assert.Null(DriverProfileRules.Validate(new(null, new('a', 200), new('1', 10), new('b', 100), new('c', 1000))));
        Assert.Equal("Die Straße darf höchstens 200 Zeichen lang sein.", DriverProfileRules.Validate(Request with { Strasse = new('a', 201) }));
        Assert.Equal("Die Postleitzahl darf höchstens 10 Zeichen lang sein.", DriverProfileRules.Validate(Request with { Postleitzahl = new('1', 11) }));
        Assert.Equal("Der Ort darf höchstens 100 Zeichen lang sein.", DriverProfileRules.Validate(Request with { Ort = new('b', 101) }));
        Assert.Equal("Die Bemerkung darf höchstens 1000 Zeichen lang sein.", DriverProfileRules.Validate(Request with { Bemerkung = new('c', 1001) }));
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
        });
        var client = await api.LoginAsync(driver.Email, SeededApiFixture.Password);
        var before = await ReadProfileAsync(client);

        using var response = await sender.PutAsJsonAsync($"/api/v1/drivers/{driver.Id}", Request with { Ort = "  Testort " });

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var expected = new FahrerListItemDto(driver.Id, driver.UserId, "Test Person", Request.Telefonnummer, "Aktiv", true, Request.Bemerkung);
        Assert.Equal(expected, await response.Content.ReadFromJsonAsync<FahrerListItemDto>());
        Assert.Contains(expected, (await sender.GetFromJsonAsync<FahrerListItemDto[]>("/api/v1/drivers"))!);

        // The driver is still signed in and sees the new data in the own profile.
        var after = await ReadProfileAsync(client);
        Assert.Equal(Comparable(before with
        {
            Telefonnummer = Request.Telefonnummer, Strasse = Request.Strasse, Postleitzahl = Request.Postleitzahl, Ort = Request.Ort,
            Bemerkung = Request.Bemerkung, Fahrer = before.Fahrer! with { Bemerkung = Request.Bemerkung }
        }), Comparable(after));
    }

    // Lists compare by reference in a record.
    private static object Comparable(UserProfileDto profile) => (string.Join(",", profile.Roles), profile with { Roles = null! });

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
    public async Task OnlyActiveDriversCanBeChanged(string missing)
    {
        var sender = await api.ClientAsync(TestAccounts.DisponentA);
        var driver = await CreateDriverAsync(user =>
        {
            if (missing == "role") user.BenutzerRollen.Clear();
            user.Aktiv = missing != "account";
            user.Fahrer!.Aktiv = missing != "driver";
        });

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
        foreach (var field in new[] { "Telefonnummer", "Strasse", "Postleitzahl", "Bemerkung" })
            Assert.Contains($"\"{field}\"", entry.MetadataJson);
        Assert.DoesNotContain("\"Ort\"", entry.MetadataJson);
        foreach (var content in new[] { Request.Telefonnummer!, "Teststra", Request.Postleitzahl!, Request.Bemerkung! })
            Assert.DoesNotContain(content, entry.MetadataJson);
    }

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
