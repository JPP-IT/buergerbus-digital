using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Fahrgäste")]
[Trait("Anforderung", "F02")]
public sealed class PassengerApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    [MariaDbFact]
    public async Task CreatePassengerStoresPhoneAndNotes()
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var request = PassengerRequest(
            nachname: $"Create-{Guid.NewGuid():N}",
            telefon: "040 111111",
            festnetz: "040 222222",
            handy: "0171 333333",
            hinweise: "Hinweis Create",
            aktiv: true);

        using var response = await dispatcher.PostAsJsonAsync("/api/v1/passengers", request);

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var created = await response.Content.ReadFromJsonAsync<FahrgastDto>();
        Assert.NotNull(created);
        Assert.Equal("040 111111", created.Telefonnummer);
        Assert.Equal("040 222222", created.Festnetznummer);
        Assert.Equal("0171 333333", created.Handynummer);
        Assert.Equal("Hinweis Create", created.Hinweise);

        var stored = await api.WithDbAsync(db => db.Fahrgaeste.AsNoTracking().SingleAsync(item => item.Id == created.Id));
        Assert.Equal("040 111111", stored.Telefonnummer);
        Assert.Equal("040 222222", stored.Festnetznummer);
        Assert.Equal("0171 333333", stored.Handynummer);
        Assert.Equal("Hinweis Create", stored.Hinweise);
        Assert.Equal(api.Data.InitiativeA, stored.InitiativeId);
    }

    // The entry says who was deleted by whom, but not the name, which is deleted at that moment.
    [MariaDbFact]
    [Trait("Anforderung", "P6")]
    public async Task DeletedPassengerWithoutARideIsInTheLogWithoutName()
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var created = await CreatePassengerAsync(dispatcher, $"Delete-{Guid.NewGuid():N}");

        using var response = await dispatcher.DeleteAsync($"/api/v1/passengers/{created.Id}");

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var entry = await api.WithDbAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(item => item.EntityType == "Passenger" && item.EntityId == created.Id.ToString() && item.Action != "Created"));
        var userId = await api.WithDbAsync(db => db.Benutzer.Where(user => user.Email == TestAccounts.DisponentA.Email).Select(user => user.Id).SingleAsync());
        Assert.Equal(("Deleted", "Success", (int?)userId, (int?)api.Data.InitiativeA), (entry.Action, entry.Result, entry.UserId, entry.InitiativeId));
        Assert.Null(entry.MetadataJson);
    }

    // Without the entry nothing is deleted.
    [MariaDbFact]
    [Trait("Anforderung", "P6")]
    public async Task PassengerIsNotDeletedWithoutALogEntry()
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var created = await CreatePassengerAsync(dispatcher, $"Keep-{Guid.NewGuid():N}");

        await Assert.ThrowsAnyAsync<Exception>(() => api.WithoutLogEntryAsync("Deleted", async () =>
        {
            using var response = await dispatcher.DeleteAsync($"/api/v1/passengers/{created.Id}");
            return response.EnsureSuccessStatusCode();
        }));

        Assert.Equal(created.Nachname, await api.WithDbAsync(db => db.Fahrgaeste.Where(item => item.Id == created.Id).Select(item => item.Nachname).SingleAsync()));
    }

    [MariaDbFact]
    public async Task UpdatePassengerChangesPhoneAndNotesAndCanDeactivate()
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var created = await CreatePassengerAsync(dispatcher, $"Update-{Guid.NewGuid():N}");

        var update = PassengerRequest(
            nachname: created.Nachname,
            telefon: "040 444444",
            festnetz: "040 555555",
            handy: "0171 666666",
            hinweise: "Hinweis Update",
            aktiv: false);

        using var response = await dispatcher.PutAsJsonAsync($"/api/v1/passengers/{created.Id}", update);

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var saved = await response.Content.ReadFromJsonAsync<FahrgastDto>();
        Assert.NotNull(saved);
        Assert.False(saved.Aktiv);
        Assert.Equal("040 444444", saved.Telefonnummer);
        Assert.Equal("040 555555", saved.Festnetznummer);
        Assert.Equal("0171 666666", saved.Handynummer);
        Assert.Equal("Hinweis Update", saved.Hinweise);

        var stored = await api.WithDbAsync(db => db.Fahrgaeste.AsNoTracking().SingleAsync(item => item.Id == saved.Id));
        Assert.False(stored.Aktiv);
    }

    [MariaDbFact]
    public async Task DeletePassengerSoftDeletesAndAnonymizes()
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var created = await CreatePassengerAsync(dispatcher, $"Delete-{Guid.NewGuid():N}");

        using var response = await dispatcher.DeleteAsync($"/api/v1/passengers/{created.Id}");

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);

        var stored = await api.WithDbAsync(db => db.Fahrgaeste.AsNoTracking().SingleAsync(item => item.Id == created.Id));
        Assert.False(stored.Aktiv);
        Assert.Equal("Gelöschter", stored.Vorname);
        Assert.Equal("Fahrgast", stored.Nachname);
        Assert.Equal(string.Empty, stored.Adresse);
        Assert.Equal(string.Empty, stored.Telefonnummer);
        Assert.Null(stored.Bemerkung);
        Assert.Null(stored.Festnetznummer);
        Assert.Null(stored.Handynummer);
        Assert.Null(stored.Hinweise);
    }

    [MariaDbFact]
    public async Task AdminCanFilterPassengerListByInitiative()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        var listA = await admin.GetFromJsonAsync<FahrgastDto[]>($"/api/v1/passengers?initiativeId={api.Data.InitiativeA}");
        var listB = await admin.GetFromJsonAsync<FahrgastDto[]>($"/api/v1/passengers?initiativeId={api.Data.InitiativeB}");

        Assert.NotNull(listA);
        Assert.NotNull(listB);
        Assert.NotEmpty(listA);
        Assert.NotEmpty(listB);
        Assert.All(listA, item => Assert.Equal(api.Data.InitiativeA, item.InitiativeId));
        Assert.All(listB, item => Assert.Equal(api.Data.InitiativeB, item.InitiativeId));
    }

    [MariaDbFact]
    public async Task DispatcherCannotAccessPassengerOfOtherInitiative()
    {
        var dispatcherA = await api.ClientAsync(TestAccounts.DisponentA);

        using var listOtherInitiative = await dispatcherA.GetAsync($"/api/v1/passengers?initiativeId={api.Data.InitiativeB}");
        await ApiAssert.StatusAsync(HttpStatusCode.Forbidden, listOtherInitiative);

        using var getForeign = await dispatcherA.GetAsync($"/api/v1/passengers/{api.Data.PassengerB}");
        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, getForeign);

        var update = PassengerRequest(nachname: "Foreign", telefon: "040 777777", festnetz: null, handy: null, hinweise: null, aktiv: true);
        using var putForeign = await dispatcherA.PutAsJsonAsync($"/api/v1/passengers/{api.Data.PassengerB}", update);
        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, putForeign);

        using var deleteForeign = await dispatcherA.DeleteAsync($"/api/v1/passengers/{api.Data.PassengerB}");
        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, deleteForeign);
    }

    private static CreateFahrgastDto PassengerRequest(
        string nachname,
        string? telefon,
        string? festnetz,
        string? handy,
        string? hinweise,
        bool aktiv)
        => new(
            Vorname: "Test",
            Nachname: nachname,
            Adresse: "Teststraße 1, 00000 Testort",
            Email: null,
            Telefonnummer: telefon,
            Bemerkung: null,
            Festnetznummer: festnetz,
            Handynummer: handy,
            Hinweise: hinweise,
            LetzteNutzung: null,
            Aktiv: aktiv,
            InitiativeId: null);

    private static async Task<FahrgastDto> CreatePassengerAsync(HttpClient client, string nachname)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/passengers",
            PassengerRequest(nachname, "040 101010", "040 202020", "0171 303030", "Hinweis", true));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<FahrgastDto>())!;
    }
}
