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

// Which role may call what is covered by EndpointRulesApiTests.
[Trait("Bereich", "Zieladressen")]
[Trait("Anforderung", "F03")]
public sealed class TargetAddressApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string Url = "/api/v1/target-addresses";
    private const string Address = "Teststraße 5, 00000 Testort";

    [MariaDbFact]
    public async Task DispatcherAddsChangesAndDeletesATargetAddress()
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);

        var added = await SaveAsync(dispatcher, HttpMethod.Post, Url, new(" Testklinik ", $" {Address} ", " Aufzug links ", null));
        Assert.Equal(new ZieladresseDto(added.Id, "Testklinik", Address, "Aufzug links", api.Data.InitiativeA, "Testinitiative A", added.Version), added);
        Assert.Contains(added, await ListAsync(dispatcher));

        var changed = await SaveAsync(dispatcher, HttpMethod.Put, $"{Url}/{added.Id}", new("Testbahnhof", "Testplatz 1", " ", api.Data.InitiativeA));
        Assert.Equal(added with { Bezeichnung = "Testbahnhof", Adresse = "Testplatz 1", Hinweise = null, Version = changed.Version }, changed);
        Assert.Contains(changed, await ListAsync(dispatcher));

        using var deleted = await dispatcher.DeleteAsync($"{Url}/{added.Id}");
        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, deleted);
        Assert.DoesNotContain(await ListAsync(dispatcher), item => item.Id == added.Id);

        // Somebody else still has the page open.
        using var again = await dispatcher.DeleteAsync($"{Url}/{added.Id}");
        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, again);
        using var late = await dispatcher.PutAsJsonAsync($"{Url}/{added.Id}", new SaveZieladresseRequest("Testklinik", Address, null, null));
        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, late);
    }

    [MariaDbFact]
    public async Task DispatchersSeeTheirOwnInitiativeAndAdminsSeeAll()
    {
        var name = $"Test {Guid.NewGuid():N}";
        await api.WithDbAsync(db =>
        {
            foreach (var initiative in new[] { api.Data.InitiativeA, api.Data.InitiativeB })
                db.Zieladressen.Add(new Zieladresse { Bezeichnung = name, Adresse = Address, InitiativeId = initiative });
            return db.SaveChangesAsync();
        });

        Assert.Equal(["Testinitiative A"], await InitiativesAsync(TestAccounts.DisponentA));
        Assert.Equal(["Testinitiative B"], await InitiativesAsync(TestAccounts.DisponentB));
        Assert.Equal(["Testinitiative A", "Testinitiative B"], await InitiativesAsync(TestAccounts.AdminA));

        async Task<IEnumerable<string?>> InitiativesAsync(TestAccount account)
            => (await ListAsync(await api.ClientAsync(account))).Where(item => item.Bezeichnung == name).Select(item => item.InitiativeName).Order();
    }

    [MariaDbFact]
    public async Task AdminChoosesTheInitiativeAndCanChangeIt()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        var added = await SaveAsync(admin, HttpMethod.Post, Url, new("Testklinik", Address, null, api.Data.InitiativeB));
        Assert.Equal("Testinitiative B", added.InitiativeName);
        var moved = await SaveAsync(admin, HttpMethod.Put, $"{Url}/{added.Id}", new("Testklinik", Address, null, api.Data.InitiativeA));
        Assert.Equal("Testinitiative A", moved.InitiativeName);

        Assert.DoesNotContain(await ListAsync(await api.ClientAsync(TestAccounts.DisponentB)), item => item.Id == added.Id);
        Assert.Contains(moved, await ListAsync(await api.ClientAsync(TestAccounts.DisponentA)));

        using var without = await admin.PostAsJsonAsync(Url, new SaveZieladresseRequest("Testklinik", Address, null, null));
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, without);
        using var unknown = await admin.PostAsJsonAsync(Url, new SaveZieladresseRequest("Testklinik", Address, null, int.MaxValue));
        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, unknown);
    }

    [MariaDbFact]
    public async Task NobodyChangesOrAddsATargetAddressOfAnotherInitiative()
    {
        var foreign = await SaveAsync(await api.ClientAsync(TestAccounts.AdminA), HttpMethod.Post, Url, new("Testklinik", Address, null, api.Data.InitiativeB));
        var before = await ReadAllAsync();
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);

        // It answers like an entry that does not exist, so nobody learns that there is one.
        foreach (var id in new[] { foreign.Id, int.MaxValue })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, "Diese Zieladresse gibt es nicht mehr.", dispatcher.DeleteAsync($"{Url}/{id}"));
            await AssertRefusedAsync(HttpStatusCode.NotFound, "Diese Zieladresse gibt es nicht mehr.",
                dispatcher.PutAsJsonAsync($"{Url}/{id}", new SaveZieladresseRequest("Übernommen", Address, null, null)));
        }
        foreach (var request in new[] { dispatcher.PostAsJsonAsync(Url, Foreign()), dispatcher.PutAsJsonAsync($"{Url}/{foreign.Id}", Foreign()) })
            await AssertRefusedAsync(HttpStatusCode.Forbidden, "", request);

        Assert.Equal(before, await ReadAllAsync());

        SaveZieladresseRequest Foreign() => new("Untergeschoben", Address, null, api.Data.InitiativeB);
        Task<List<string>> ReadAllAsync()
            => api.WithDbAsync(db => db.Zieladressen.OrderBy(item => item.Id).Select(item => $"{item.Id}|{item.Bezeichnung}|{item.Adresse}|{item.InitiativeId}").ToListAsync());
    }

    [MariaDbTheory]
    [InlineData(" ", Address, 0, "Bitte gib eine Bezeichnung an.")]
    [InlineData("Testklinik", null, 0, "Bitte gib eine Adresse an.")]
    [InlineData("Testklinik", Address, InputRules.RemarkLength + 1, "Das Feld „Hinweise“ darf höchstens 1000 Zeichen lang sein.")]
    public async Task IncompleteOrTooLongTargetAddressIsRejected(string? name, string? address, int hintsLength, string message)
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var before = await api.WithDbAsync(db => db.Zieladressen.CountAsync());

        using var response = await dispatcher.PostAsJsonAsync(Url, new SaveZieladresseRequest(name, address, new string('x', hintsLength), null));

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.Equal(message, await response.Content.ReadFromJsonAsync<string>());
        Assert.Equal(before, await api.WithDbAsync(db => db.Zieladressen.CountAsync()));
    }

    [MariaDbFact]
    public async Task LongestTextsAreStored()
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var longest = new SaveZieladresseRequest(new string('ä', InputRules.TextLength),
            new string('ö', InputRules.TextLength), new string('ü', InputRules.RemarkLength), null);

        // Spaces at the edges are removed, so they do not count.
        var added = await SaveAsync(dispatcher, HttpMethod.Post, Url, longest with { Adresse = $" {longest.Adresse} " });

        Assert.Equal((longest.Bezeichnung, longest.Adresse, longest.Hinweise), (added.Bezeichnung, added.Adresse, added.Hinweise));
        foreach (var (field, tooLong) in new[] { ("Bezeichnung", longest with { Bezeichnung = longest.Bezeichnung + "x" }), ("Adresse", longest with { Adresse = longest.Adresse + "x" }) })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, $"Das Feld „{field}“ darf höchstens 200 Zeichen lang sein.", dispatcher.PostAsJsonAsync(Url, tooLong));
            await AssertRefusedAsync(HttpStatusCode.BadRequest, $"Das Feld „{field}“ darf höchstens 200 Zeichen lang sein.", dispatcher.PutAsJsonAsync($"{Url}/{added.Id}", tooLong));
        }
    }

    [MariaDbFact]
    public async Task ATargetAddressThatIsBeingDeletedIsGoneForWhoeverChangesIt()
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var id = (await SaveAsync(dispatcher, HttpMethod.Post, Url, new("Testklinik", Address, null, null))).Id;
        Task<HttpResponseMessage>? change = null;

        await api.WithDbAsync(async db =>
        {
            await using var deletion = await db.Database.BeginTransactionAsync();
            await db.Zieladressen.Where(item => item.Id == id).ExecuteDeleteAsync();
            change = dispatcher.PutAsJsonAsync($"{Url}/{id}", new SaveZieladresseRequest("Testbahnhof", Address, null, null));
            await Task.Delay(1000);
            Assert.False(change.IsCompleted);
            await deletion.CommitAsync();
            return true;
        });

        await AssertRefusedAsync(HttpStatusCode.NotFound, "Diese Zieladresse gibt es nicht mehr.", change!);
    }

    private static async Task<ZieladresseDto> SaveAsync(HttpClient client, HttpMethod method, string url, SaveZieladresseRequest request)
    {
        using var message = new HttpRequestMessage(method, url) { Content = JsonContent.Create(request) };
        using var response = await client.SendAsync(message);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<ZieladresseDto>())!;
    }

    private static async Task AssertRefusedAsync(HttpStatusCode status, string message, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        await ApiAssert.StatusAsync(status, response);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(message, body.StartsWith('"') ? JsonSerializer.Deserialize<string>(body)! : body);
    }

    private static async Task<ZieladresseDto[]> ListAsync(HttpClient client)
        => (await client.GetFromJsonAsync<ZieladresseDto[]>(Url))!;
}
