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

// Which role may call the endpoints at all is covered by EndpointRulesApiTests.
[Trait("Bereich", "Fahrerverwaltung")]
[Trait("Anforderung", "F04")]
public sealed class DriverAbsenceApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private static readonly DateTime Now = new(2027, 3, 1, 12, 0, 0);
    private static readonly DateTime Tomorrow = RideTimes.LocalNow().Date.AddDays(1);

    [Theory]
    [InlineData("2027-02-28", "2027-03-02", null)] // has started already
    [InlineData("2027-03-01T14:00", "2027-03-01T16:30", null)]
    [InlineData("2027-03-10", "2027-03-10", "Das Ende muss nach dem Beginn liegen.")]
    [InlineData("2027-03-11", "2027-03-10", "Das Ende muss nach dem Beginn liegen.")]
    [InlineData("2027-02-01", "2027-03-01T12:00", "Der Zeitraum ist schon vorbei.")]
    [InlineData("0001-01-01", "2027-03-10", "Bitte gib an, von wann bis wann die Abwesenheit dauert.")]
    [InlineData("2027-03-28T02:30", "2027-03-29", "Die Uhrzeit 02:30 gibt es am 28.03.2027 wegen der Umstellung auf Sommerzeit nicht.")]
    [InlineData("2027-03-10", "2072-03-10", "Eine Abwesenheit darf höchstens zwei Jahre zurück und zwei Jahre voraus reichen.")]
    [InlineData("1927-03-10", "2027-03-10", "Eine Abwesenheit darf höchstens zwei Jahre zurück und zwei Jahre voraus reichen.")]
    public void PeriodIsChecked(string from, string to, string? error)
        => Assert.Equal(error, AbsenceRules.Validate(new(DateTime.Parse(from), DateTime.Parse(to), AbwesenheitsArt.Urlaub), Now));

    [Fact]
    public void AChangeThatEndsInThePastPointsToDeleting()
        => Assert.Equal("Der Zeitraum ist schon vorbei. Ist die Abwesenheit früher zu Ende, lösche sie.",
            AbsenceRules.Validate(new(Now.AddDays(-3), Now.AddDays(-1), AbwesenheitsArt.Krank), Now, isChange: true));

    [Theory]
    [InlineData(null)]
    [InlineData((AbwesenheitsArt)99)]
    public void KindIsRequired(AbwesenheitsArt? kind)
        => Assert.Equal("Bitte wähle eine Art aus.", AbsenceRules.Validate(new(Now, Now.AddDays(1), kind), Now));

    [Theory]
    [InlineData("2027-03-01T12:00", "Sie ist schon vorbei und steht deshalb nicht mehr in der Liste. Bitte wähle einen späteren Beginn.")]
    [InlineData("2027-03-01T12:30", "Bitte ändere sie oder wähle einen anderen Zeitraum.")]
    public void OnlyAnAbsenceThatIsNotOverIsToBeChanged(string to, string advice)
        => Assert.EndsWith($" Uhr. {advice}", AbsenceRules.OverlapError(Now.AddDays(-3), DateTime.Parse(to), Now));

    [MariaDbTheory]
    [InlineData(AuthUtils.FahrerRole)]
    [InlineData(AuthUtils.DisponentRole)]
    [InlineData(AuthUtils.AdminRole)]
    public async Task DriverAndDispositionEnterChangeAndDeleteAnAbsence(string role)
    {
        var driver = await CreateDriverAsync();
        var sender = role == AuthUtils.FahrerRole ? driver.Client
            : await api.ClientAsync(role == AuthUtils.AdminRole ? TestAccounts.AdminA : TestAccounts.DisponentA);

        var added = await AddAsync(sender, driver.Id, 1, 15, AbwesenheitsArt.Krank);
        Assert.Equal([added], await ReadAsync(sender, driver.Id));
        // Whoever entered it, the driver sees it.
        Assert.Equal([added], await ReadAsync(driver.Client));

        using var changed = await sender.PutAsJsonAsync($"/api/v1/absences/{added.Id}", Period(3, 20, AbwesenheitsArt.Urlaub));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, changed);
        var version = (await changed.Content.ReadFromJsonAsync<AbwesenheitDto>())!.Version;
        Assert.Equal([added with { Von = Tomorrow.AddDays(3), Bis = Tomorrow.AddDays(20), Art = AbwesenheitsArt.Urlaub, Version = version }], await ReadAsync(driver.Client));

        using var deleted = await sender.DeleteAsync($"/api/v1/absences/{added.Id}");
        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, deleted);
        Assert.Empty(await ReadAsync(driver.Client));
        using var again = await sender.DeleteAsync($"/api/v1/absences/{added.Id}");
        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, again);
    }

    [MariaDbFact]
    public async Task DriverNeitherSeesNorChangesTheAbsencesOfAColleague()
    {
        var driver = await CreateDriverAsync();
        var colleague = await CreateDriverAsync();
        var absence = await AddAsync(colleague.Client, colleague.Id, 1, 15, AbwesenheitsArt.Krank);

        Assert.Empty(await ReadAsync(driver.Client));
        Assert.Empty(await ReadAsync(driver.Client, colleague.Id));
        using var added = await driver.Client.PostAsJsonAsync($"/api/v1/drivers/{colleague.Id}/absences", Period(30, 31));
        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, added);
        using var changed = await driver.Client.PutAsJsonAsync($"/api/v1/absences/{absence.Id}", Period(2, 3));
        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, changed);
        using var deleted = await driver.Client.DeleteAsync($"/api/v1/absences/{absence.Id}");
        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, deleted);

        Assert.Equal([absence], await ReadAsync(colleague.Client));
    }

    [MariaDbFact]
    public async Task AbsencesOfADriverDoNotOverlap()
    {
        var driver = await CreateDriverAsync();
        var other = await CreateDriverAsync();
        var first = await AddAsync(driver.Client, driver.Id, 1, 15);
        // One may start when the other ends, and other drivers do not matter.
        var second = await AddAsync(driver.Client, driver.Id, 15, 20);
        await AddAsync(other.Client, other.Id, 1, 15);

        using var added = await driver.Client.PostAsJsonAsync($"/api/v1/drivers/{driver.Id}/absences", Period(14, 15));
        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, added);
        Assert.Equal(AbsenceRules.OverlapError(first.Von, first.Bis, RideTimes.LocalNow()), await added.Content.ReadFromJsonAsync<string>());
        using var moved = await driver.Client.PutAsJsonAsync($"/api/v1/absences/{second.Id}", Period(14, 20));
        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, moved);

        // The absence itself is not in its own way.
        using var extended = await driver.Client.PutAsJsonAsync($"/api/v1/absences/{second.Id}", Period(15, 25));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, extended);
    }

    // The list leaves it out, so nobody can change it.
    [MariaDbFact]
    public async Task AnAbsenceThatIsOverPointsToALaterStart()
    {
        var driver = await CreateDriverAsync();
        await AddPastAsync(driver.Id, -4, -1);
        Assert.Empty(await ReadAsync(driver.Client));

        using var added = await driver.Client.PostAsJsonAsync($"/api/v1/drivers/{driver.Id}/absences", Period(-4, 3, AbwesenheitsArt.Krank));

        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, added);
        Assert.Equal($"In dieser Zeit ist schon eine Abwesenheit eingetragen, und zwar vom {Tomorrow.AddDays(-4):dd.MM.yyyy} bis {Tomorrow.AddDays(-2):dd.MM.yyyy}. "
            + "Sie ist schon vorbei und steht deshalb nicht mehr in der Liste. Bitte wähle einen späteren Beginn.",
            await added.Content.ReadFromJsonAsync<string>());
        await AddAsync(driver.Client, driver.Id, -1, 3, AbwesenheitsArt.Krank);
    }

    [MariaDbFact]
    public async Task TheSameAbsenceEnteredAtTheSameTimeIsStoredOnce()
    {
        var driver = await CreateDriverAsync();
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);

        var answers = await Task.WhenAll(new[] { driver.Client, disposition, driver.Client, disposition }
            .Select(client => client.PostAsJsonAsync($"/api/v1/drivers/{driver.Id}/absences", Period(1, 15))));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.Conflict, HttpStatusCode.Conflict],
            answers.Select(answer => answer.StatusCode).Order());
        Assert.Single(await ReadAsync(driver.Client));
    }

    [MariaDbFact]
    public async Task InvalidEntriesAreRefusedWithAReason()
    {
        var driver = await CreateDriverAsync();
        var absence = await AddAsync(driver.Client, driver.Id, 1, 15);

        using var added = await driver.Client.PostAsJsonAsync($"/api/v1/drivers/{driver.Id}/absences", Period(30, 30));
        using var changed = await driver.Client.PutAsJsonAsync($"/api/v1/absences/{absence.Id}", new { Von = Tomorrow, Bis = Tomorrow.AddDays(1) });
        using var unknown = await driver.Client.PostAsJsonAsync($"/api/v1/drivers/{driver.Id}/absences",
            new { Von = Tomorrow.AddDays(30), Bis = Tomorrow.AddDays(31), Art = "Verschlafen" });

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, added);
        Assert.Equal("Das Ende muss nach dem Beginn liegen.", await added.Content.ReadFromJsonAsync<string>());
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, changed);
        Assert.Equal("Bitte wähle eine Art aus.", await changed.Content.ReadFromJsonAsync<string>());
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, unknown);
        Assert.Equal([absence], await ReadAsync(driver.Client));
    }

    // The driver and the disposition have the same absence open. See DataVersionApiTests for the other forms.
    [MariaDbFact]
    [Trait("Anforderung", "F13")]
    public async Task AnOlderFormTakesNothingBack()
    {
        var driver = await CreateDriverAsync();
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var id = (await AddAsync(driver.Client, driver.Id, 1, 15)).Id;
        var seen = await VersionAsync(driver.Client, id);

        using (var first = await SaveAsync(disposition, id, seen, Period(1, 20)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, first);
        var current = await VersionAsync(driver.Client, id);
        Assert.NotEqual(seen, current);

        // It is refused because it is outdated, also when nothing in it could be saved.
        foreach (var form in new[] { Period(1, 10), Period(5, 5) })
        {
            using var outdated = await SaveAsync(driver.Client, id, seen, form);
            await ApiAssert.StatusAsync(HttpStatusCode.Conflict, outdated);
            var problem = await outdated.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("Diese Abwesenheit wurde inzwischen geändert.", problem.GetProperty("detail").GetString());
            Assert.True(problem.GetProperty("inzwischenGeaendert").GetBoolean());
        }

        using var unreadable = await SaveAsync(driver.Client, id, "", Period(1, 10));
        await ApiAssert.StatusAsync(HttpStatusCode.PreconditionRequired, unreadable);
        Assert.Equal(Tomorrow.AddDays(20), Assert.Single(await ReadAsync(driver.Client)).Bis);

        // The answer has the version of what is stored, so changing it again goes on from there.
        using var saved = await SaveAsync(driver.Client, id, current, Period(1, 10));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        var next = (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetString()!;
        Assert.Equal(await VersionAsync(driver.Client, id), next);
        using var again = await SaveAsync(driver.Client, id, next, Period(1, 11));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, again);
    }

    [MariaDbFact]
    [Trait("Anforderung", "F13")]
    public async Task EveryFieldOfAnAbsenceCounts()
    {
        var driver = await CreateDriverAsync();
        var id = (await AddAsync(driver.Client, driver.Id, 2, 5)).Id;
        var form = Period(2, 5);
        var changes = new Dictionary<string, SaveAbwesenheitRequest>
        {
            [nameof(form.Von)] = form with { Von = form.Von.AddMinutes(1) },
            [nameof(form.Bis)] = form with { Bis = form.Bis.AddMinutes(1) },
            [nameof(form.Art)] = form with { Art = AbwesenheitsArt.Krank }
        };
        // A new field has to be in DataVersion too, or a change of it would be overwritten unseen.
        Assert.Equal(changes.Keys, typeof(SaveAbwesenheitRequest).GetProperties().Select(property => property.Name).Except(["Version"]));

        var seen = await VersionAsync(driver.Client, id);
        foreach (var (field, change) in changes)
        {
            using (var changed = await SaveAsync(driver.Client, id, seen, change))
                await ApiAssert.StatusAsync(HttpStatusCode.OK, changed);
            var version = await VersionAsync(driver.Client, id);
            Assert.True(seen != version, $"{field} fehlt in DataVersion.");

            using (var back = await SaveAsync(driver.Client, id, version, form))
                await ApiAssert.StatusAsync(HttpStatusCode.OK, back);
            Assert.Equal(seen, await VersionAsync(driver.Client, id));
        }
    }

    [MariaDbFact]
    [Trait("Anforderung", "F13")]
    public async Task OfTwoChangesAtTheSameTimeOnlyOneCounts()
    {
        var driver = await CreateDriverAsync();
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var id = (await AddAsync(driver.Client, driver.Id, 1, 100)).Id;
        for (var round = 0; round < 5; round++)
        {
            var seen = await VersionAsync(driver.Client, id);

            var answers = await Task.WhenAll(
                SaveAsync(driver.Client, id, seen, Period(1, 10 + round)),
                SaveAsync(disposition, id, seen, Period(1, 20 + round)));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(answer => answer.StatusCode).Order());
            foreach (var answer in answers)
                answer.Dispose();
        }
    }

    private static Task<HttpResponseMessage> SaveAsync(HttpClient client, int id, string version, SaveAbwesenheitRequest form)
        => client.PutAsJsonAsync($"/api/v1/absences/{id}", new { form.Von, form.Bis, form.Art, Version = version });

    private static async Task<string> VersionAsync(HttpClient client, int id)
        => (await client.GetFromJsonAsync<JsonElement>("/api/v1/absences")).EnumerateArray()
            .Single(item => item.GetProperty("id").GetInt32() == id).GetProperty("version").GetString()!;

    [MariaDbFact]
    public async Task ListHoldsTheCurrentAndTheComingAbsencesInOrder()
    {
        var driver = await CreateDriverAsync();
        var coming = await AddAsync(driver.Client, driver.Id, 5, 6);
        var current = await AddAsync(driver.Client, driver.Id, -10, 1);
        await AddPastAsync(driver.Id, -30, -20);

        Assert.Equal([current, coming], await ReadAsync(driver.Client));
    }

    [MariaDbFact]
    public async Task AdminFiltersByInitiative()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var driver = await CreateDriverAsync();
        var foreignDriver = api.Data.DriverIds[TestAccounts.FahrerB.Key];
        var own = await AddAsync(admin, driver.Id, 1, 2);
        var foreign = await AddAsync(admin, foreignDriver, 1, 2);

        var ofInitiativeB = await admin.GetFromJsonAsync<AbwesenheitDto[]>($"/api/v1/absences?initiativeId={api.Data.InitiativeB}");

        Assert.Equal([foreign], ofInitiativeB!);
        Assert.Equal([own], await ReadAsync(admin, driver.Id));
        Assert.Equal([foreign], await ReadAsync(admin, foreignDriver));
        // For the disposition of initiative A this driver does not exist.
        Assert.Empty(await ReadAsync(await api.ClientAsync(TestAccounts.DisponentA), foreignDriver));
        Assert.Equal(api.Data.InitiativeB, await api.WithDbAsync(db => db.Abwesenheiten
            .Where(item => item.Id == foreign.Id).Select(item => item.InitiativeId).SingleAsync()));
    }

    [MariaDbFact]
    public async Task DispositionFiltersByDriver()
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var (driver, colleague) = (await CreateDriverAsync(), await CreateDriverAsync());
        var first = await AddAsync(dispatcher, driver.Id, 1, 2);
        var second = await AddAsync(dispatcher, driver.Id, 5, 6);
        var other = await AddAsync(dispatcher, colleague.Id, 1, 2);

        Assert.Equal([first, second], await ReadAsync(dispatcher, driver.Id));
        Assert.Equal([other], await ReadAsync(dispatcher, colleague.Id));
        Assert.Equal([first, second], (await dispatcher.GetFromJsonAsync<AbwesenheitDto[]>(
            $"/api/v1/absences?driverId={driver.Id}&initiativeId={api.Data.InitiativeA}"))!);
        Assert.Equal([first, other, second], (await ReadAsync(dispatcher)).Where(item => item.FahrerId == driver.Id || item.FahrerId == colleague.Id));
        Assert.Empty(await ReadAsync(dispatcher, int.MaxValue));
    }

    [MariaDbFact]
    public async Task LogNamesPersonAndPeriodButNotTheKind()
    {
        var driver = await CreateDriverAsync();
        var absence = await AddAsync(driver.Client, driver.Id, 1, 15, AbwesenheitsArt.Krank);
        using var changed = await driver.Client.PutAsJsonAsync($"/api/v1/absences/{absence.Id}", Period(1, 16, AbwesenheitsArt.Krank));
        using var deleted = await driver.Client.DeleteAsync($"/api/v1/absences/{absence.Id}");

        var entries = await api.WithDbAsync(db => db.AuditLogs.AsNoTracking()
            .Where(entry => entry.EntityType == "DriverAbsence" && entry.EntityId == absence.Id.ToString())
            .OrderBy(entry => entry.Id).ToListAsync());

        Assert.Equal(["Created", "Updated", "Deleted"], entries.Select(entry => entry.Action));
        Assert.All(entries, entry =>
        {
            Assert.Equal((driver.UserId, api.Data.InitiativeA), (entry.UserId, entry.InitiativeId));
            Assert.Contains($"\"driverId\":{driver.Id}", entry.MetadataJson);
            Assert.DoesNotContain("krank", entry.MetadataJson, StringComparison.OrdinalIgnoreCase);
        });
    }

    private static SaveAbwesenheitRequest Period(int firstDay, int lastDay, AbwesenheitsArt kind = AbwesenheitsArt.Urlaub)
        => new(Tomorrow.AddDays(firstDay), Tomorrow.AddDays(lastDay), kind);

    private async Task<(int UserId, int Id, HttpClient Client)> CreateDriverAsync()
    {
        var (userId, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var id = await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == userId).Select(item => item.Id).SingleAsync());
        return (userId, id, await api.LoginAsync(email, SeededApiFixture.Password));
    }

    private static async Task<AbwesenheitDto> AddAsync(HttpClient client, int driverId, int firstDay, int lastDay, AbwesenheitsArt kind = AbwesenheitsArt.Urlaub)
    {
        using var response = await client.PostAsJsonAsync($"/api/v1/drivers/{driverId}/absences", Period(firstDay, lastDay, kind));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var absence = (await response.Content.ReadFromJsonAsync<AbwesenheitDto>())!;
        Assert.Equal((driverId, Tomorrow.AddDays(firstDay), Tomorrow.AddDays(lastDay), kind), (absence.FahrerId, absence.Von, absence.Bis, absence.Art));
        return absence;
    }

    // The application refuses to enter one that is over already.
    private Task<int> AddPastAsync(int driverId, int firstDay, int lastDay) => api.WithDbAsync(db =>
    {
        db.Abwesenheiten.Add(new Abwesenheit
        {
            FahrerId = driverId, InitiativeId = api.Data.InitiativeA, Art = AbwesenheitsArt.Urlaub,
            Von = Tomorrow.AddDays(firstDay), Bis = Tomorrow.AddDays(lastDay)
        });
        return db.SaveChangesAsync();
    });

    private static async Task<AbwesenheitDto[]> ReadAsync(HttpClient client, int? driverId = null)
        => (await client.GetFromJsonAsync<AbwesenheitDto[]>("/api/v1/absences" + (driverId is null ? "" : $"?driverId={driverId}")))!;
}
