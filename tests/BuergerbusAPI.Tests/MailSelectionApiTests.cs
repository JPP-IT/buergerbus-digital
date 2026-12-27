using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>Everybody chooses in the profile which mails they get (F12.3).</summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F12")]
public sealed class MailSelectionApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string Url = "/api/v1/users/me/mail-settings";

    [MariaDbFact]
    public async Task TheSelectionStaysAfterSigningInAgain()
    {
        var (_, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var client = await api.LoginAsync(email, SeededApiFixture.Password);
        // As before F12: whoever has chosen nothing gets everything.
        Assert.Equal("", await DeselectedAsync(client));

        await ChooseAsync(client, new() { ["Absagen"] = false, ["Aenderungen"] = false });
        await ChooseAsync(client, new() { ["Aenderungen"] = true });
        Assert.Equal("Absagen", await DeselectedAsync(client));
        using (var signedOut = await client.PostAsync("/api/v1/auth/logout", null))
            Assert.Equal(HttpStatusCode.NoContent, signedOut.StatusCode);

        Assert.Equal("Absagen", await DeselectedAsync(await api.LoginAsync(email, SeededApiFixture.Password)));
    }

    [MariaDbFact]
    public async Task NobodyElseIsConcerned()
    {
        var (first, second) = (await api.CreateExtraAccountAsync(), await api.CreateExtraAccountAsync());

        await ChooseAsync(await api.LoginAsync(first.Email, SeededApiFixture.Password), new() { ["Mietanfragen"] = false });

        Assert.Equal("", await DeselectedAsync(await api.LoginAsync(second.Email, SeededApiFixture.Password)));
        Assert.Equal((Mailarten.Mietanfragen, Mailarten.Keine), (await StoredAsync(first.Id), await StoredAsync(second.Id)));
    }

    [MariaDbFact]
    public async Task TwoTabsSavingTogetherKeepBothChoices()
    {
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var client = await api.LoginAsync(email, SeededApiFixture.Password);
        string[] kinds = ["NeueFahrten", "EigeneAnmeldungen", "Aenderungen", "KurzfristigeAenderungen", "Absagen"];

        await Task.WhenAll(kinds.Select(kind => ChooseAsync(client, new() { [kind] = false })));

        Assert.Equal((Mailarten)31, await StoredAsync(id));
    }

    [MariaDbFact]
    public async Task WhatIsNotKnownIsRefusedAndChangesNothing()
    {
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var client = await api.LoginAsync(email, SeededApiFixture.Password);

        // Dictionaries, because the names of anonymous objects are sent with a small first letter.
        object[] requests =
        [
            new { },
            new UpdateMailEinstellungenRequest(new() { ["Absagen"] = false, ["PasswordReset"] = false }),
            new { arten = new Dictionary<string, string> { ["Absagen"] = "nein" } }
        ];
        foreach (var request in requests)
        {
            using var refused = await client.PutAsJsonAsync(Url, request);
            await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, refused);
        }

        Assert.Equal(Mailarten.Keine, await StoredAsync(id));
    }

    // The two switches of the administration stand next to each other everywhere.
    [MariaDbTheory]
    [InlineData(false, true, "NeueFahrten")]
    [InlineData(true, false, "EigeneAnmeldungen")]
    public async Task EachSwitchOfTheAdministrationHidesOnlyItsOwnMail(bool assignments, bool registrations, string hidden)
    {
        const string settings = "/api/v1/admin/settings";
        var (_, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var (driver, admin) = (await api.LoginAsync(email, SeededApiFixture.Password), await api.ClientAsync(TestAccounts.AdminA));
        var all = (await ReadAsync(driver)).Select(kind => kind.Art).ToList();
        var before = (await admin.GetFromJsonAsync<SystemSettingsDto>(settings))!;
        try
        {
            using (var saved = await admin.PutAsJsonAsync(settings, before with { EnableDriverAssignmentEmails = assignments, EnableSelfRegistrationEmails = registrations }))
                await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);

            var shown = (await admin.GetFromJsonAsync<SystemSettingsDto>(settings))!;
            Assert.Equal((assignments, registrations), (shown.EnableDriverAssignmentEmails, shown.EnableSelfRegistrationEmails));
            Assert.Equal([hidden], all.Except((await ReadAsync(driver)).Select(kind => kind.Art)));
        }
        finally
        {
            using var restored = await admin.PutAsJsonAsync(settings, before);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, restored);
        }
    }

    [MariaDbFact]
    public async Task SavingTheProfileOrOtherRolesLeaveTheSelection()
    {
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var client = await api.LoginAsync(email, SeededApiFixture.Password);
        await ChooseAsync(client, new() { ["Absagen"] = false });

        using (var saved = await client.PutAsJsonAsync($"/api/v1/users/{id}", new { username = email.Split('@')[0], ort = "Testort" }))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        using (var roles = await (await api.ClientAsync(TestAccounts.AdminA)).PutAsJsonAsync($"/api/v1/users/{id}/roles", new UpdateRolesRequest([AuthUtils.DisponentRole], null)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, roles);

        client = await api.LoginAsync(email, SeededApiFixture.Password);
        Assert.Equal(["FahrerGesucht", "UebernommeneFahrten", "Mietanfragen"], (await ReadAsync(client)).Select(kind => kind.Art));
        Assert.Equal(Mailarten.Absagen, await StoredAsync(id));
    }

    [MariaDbFact]
    public async Task AChoiceIsInTheLogButNotTheSameOneAgain()
    {
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var client = await api.LoginAsync(email, SeededApiFixture.Password);

        await ChooseAsync(client, new() { ["Absagen"] = false });
        await ChooseAsync(client, new() { ["Absagen"] = false });

        var entry = await api.WithDbAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(item => item.EntityType == "User" && item.EntityId == id.ToString()));
        Assert.Equal(("Updated", (int?)id, (int?)api.Data.InitiativeA), (entry.Action, entry.UserId, entry.InitiativeId));
        Assert.Contains("E-Mail-Auswahl", System.Text.RegularExpressions.Regex.Unescape(entry.MetadataJson!));
        Assert.DoesNotContain("Absagen", entry.MetadataJson);
    }

    private static async Task ChooseAsync(HttpClient client, Dictionary<string, bool> choices)
    {
        using var saved = await client.PutAsJsonAsync(Url, new UpdateMailEinstellungenRequest(choices));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        var kinds = (await saved.Content.ReadFromJsonAsync<MailEinstellungenDto>())!.Arten;
        Assert.All(choices, choice => Assert.Equal(choice.Value, kinds.Single(kind => kind.Art == choice.Key).Ausgewaehlt));
    }

    private static async Task<IReadOnlyList<MailArtDto>> ReadAsync(HttpClient client)
        => (await client.GetFromJsonAsync<MailEinstellungenDto>(Url))!.Arten;

    private static async Task<string> DeselectedAsync(HttpClient client)
        => string.Join(" ", (await ReadAsync(client)).Where(kind => !kind.Ausgewaehlt).Select(kind => kind.Art));

    private Task<Mailarten> StoredAsync(int id)
        => api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id).Select(user => user.AbgewaehlteMails).SingleAsync());
}
