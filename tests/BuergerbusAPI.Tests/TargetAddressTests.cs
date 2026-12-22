using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// The separation of the initiatives is covered by InitiativeFilterTests, which checks every table.
[Trait("Bereich", "Zieladressen")]
[Trait("Anforderung", "F03")]
public sealed class TargetAddressTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    [MariaDbTheory]
    [InlineData("Eingang über den Hof, Aufzug links")]
    [InlineData(null)]
    public async Task TargetAddressIsStoredForItsInitiative(string? hints)
    {
        var id = await AddAsync(api.Data.InitiativeA, hints);

        var stored = await api.WithDbAsync(db => db.Zieladressen.AsNoTracking().Include(item => item.Initiative).SingleAsync(item => item.Id == id));

        Assert.Equal(("Testklinik", "Teststraße 5, 00000 Testort", hints), (stored.Bezeichnung, stored.Adresse, stored.Hinweise));
        Assert.Equal("Testinitiative A", stored.Initiative!.Name);
    }

    [MariaDbFact]
    public async Task DeletedInitiativeTakesOnlyItsOwnTargetAddressesAlong()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var initiativeId = await api.AddDeletableInitiativeAsync();
        var deletedId = await AddAsync(initiativeId);
        var keptId = await AddAsync(api.Data.InitiativeA);

        var preview = await admin.GetFromJsonAsync<InitiativeDeletePreviewDto>($"/api/v1/admin/initiatives/{initiativeId}/delete-preview");
        using var response = await admin.DeleteAsync($"/api/v1/admin/initiatives/{initiativeId}");

        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, response);
        Assert.Equal(1, preview!.Affected.TargetAddresses);
        Assert.Equal([keptId], await api.WithDbAsync(db => db.Zieladressen
            .Where(item => item.Id == deletedId || item.Id == keptId).Select(item => item.Id).ToListAsync()));
    }

    private Task<int> AddAsync(int initiativeId, string? hints = null) => api.WithDbAsync(async db =>
    {
        var address = new Zieladresse { Bezeichnung = "Testklinik", Adresse = "Teststraße 5, 00000 Testort", Hinweise = hints, InitiativeId = initiativeId };
        db.Zieladressen.Add(address);
        await db.SaveChangesAsync();
        return address.Id;
    });
}
