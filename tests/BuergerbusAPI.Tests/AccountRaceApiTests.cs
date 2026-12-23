using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// Rules about several accounts also hold when requests arrive at the same moment.
[Trait("Bereich", "Konten")]
[Trait("Anforderung", "P6")]
public sealed class AccountRaceApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string LastAdminMessage = "Es muss immer einen aktiven Admin geben. Eingeladene zählen erst, wenn sie ihr Passwort gesetzt haben.";

    // The login accepts both, so two accounts with the same one would lock each other out.
    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyOneOfSeveralSimultaneousAccountsGetsTheAddressOrName(bool sameEmail)
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var shared = Guid.NewGuid().ToString("N");

        var statuses = await AtOnceAsync(6, index => dispatcher.PostAsJsonAsync("/api/v1/users", new CreateBenutzerRequest(
            sameEmail ? $"Test {shared} {index}" : $"Test {shared}",
            sameEmail ? $"{shared}@example.invalid" : $"{shared}-{index}@example.invalid",
            api.Data.RoleIds[AuthUtils.GastRole],
            api.Data.InitiativeA)));

        Assert.Single(statuses, HttpStatusCode.Created);
        Assert.Equal(5, statuses.Count(status => status == HttpStatusCode.BadRequest));
        Assert.Equal(1, await api.WithDbAsync(db => db.Benutzer.CountAsync(user => user.Email.Contains(shared))));
    }

    [MariaDbFact]
    public async Task OnlyOneOfSeveralSimultaneousRenamesGetsTheName()
    {
        var accounts = new List<(int Id, HttpClient Client)>();
        for (var index = 0; index < 4; index++)
            accounts.Add(await LoginWithRolesAsync(AuthUtils.GastRole));
        var name = $"Test {Guid.NewGuid():N}";

        var statuses = await AtOnceAsync(accounts.Count, index => accounts[index].Client.PutAsJsonAsync(
            $"/api/v1/users/{accounts[index].Id}", new Dictionary<string, object?> { ["username"] = name }));

        Assert.Single(statuses, HttpStatusCode.OK);
        Assert.Equal(1, await api.WithDbAsync(db => db.Benutzer.CountAsync(user => user.Nutzername == name)));
    }

    // Without an admin nobody could give the role to anyone again.
    [MariaDbFact]
    public async Task TheLastActiveAdminKeepsTheRole()
    {
        var (id, admin) = await LoginWithRolesAsync(AuthUtils.AdminRole);
        var (otherId, _) = await api.CreateExtraAccountAsync(AuthUtils.AdminRole);

        await OnlyActiveAdminsAsync([id], async () =>
        {
            using var refused = await SaveRolesAsync(admin, id, AuthUtils.DisponentRole);
            await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, refused);
            Assert.Equal(LastAdminMessage, await refused.Content.ReadFromJsonAsync<string>());
            Assert.Equal(1, await AdminsAsync(id));
        });

        await OnlyActiveAdminsAsync([id, otherId], async () =>
        {
            using var accepted = await SaveRolesAsync(admin, id, AuthUtils.DisponentRole);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, accepted);
            Assert.Equal(0, await AdminsAsync(id));
        });
    }

    [MariaDbFact]
    public async Task TwoAdminsCannotTakeTheRoleFromEachOtherAtOnce()
    {
        for (var round = 0; round < 5; round++)
        {
            var first = await LoginWithRolesAsync(AuthUtils.AdminRole);
            var second = await LoginWithRolesAsync(AuthUtils.AdminRole);

            await OnlyActiveAdminsAsync([first.Id, second.Id], async () =>
            {
                var statuses = await AtOnceAsync(2, index => index == 0
                    ? SaveRolesAsync(first.Client, second.Id, AuthUtils.GastRole)
                    : SaveRolesAsync(second.Client, first.Id, AuthUtils.GastRole));

                Assert.Single(statuses, HttpStatusCode.OK);
                Assert.DoesNotContain(HttpStatusCode.InternalServerError, statuses);
                Assert.Equal(1, await AdminsAsync(first.Id, second.Id));
            });
        }
    }

    // The request was allowed when it came in. It must not bring back what was taken away while it waited.
    [MariaDbTheory]
    [InlineData("roles")]
    [InlineData("create")]
    [InlineData("delete")]
    [InlineData("profile")]
    [InlineData("initiative")]
    [InlineData("invitation")]
    [InlineData("driver")]
    public async Task ARoleThatIsTakenAwayMeanwhileAllowsNothingAnymore(string request)
    {
        var (id, admin) = await LoginWithRolesAsync(AuthUtils.AdminRole);
        var (otherId, _) = await api.CreateExtraAccountAsync(request == "driver" ? AuthUtils.FahrerRole : AuthUtils.GastRole);
        var driverId = await api.WithDbAsync(db => db.Fahrer.Where(driver => driver.BenutzerId == otherId).Select(driver => driver.Id).FirstOrDefaultAsync());
        var newEmail = $"{Guid.NewGuid():N}@example.invalid";
        Task<HttpResponseMessage> SendAsync() => request switch
        {
            "roles" => SaveRolesAsync(admin, id, AuthUtils.AdminRole, AuthUtils.DisponentRole),
            "create" => admin.PostAsJsonAsync("/api/v1/users", new CreateBenutzerRequest($"Test {Guid.NewGuid():N}", newEmail, api.Data.RoleIds[AuthUtils.AdminRole], api.Data.InitiativeA)),
            "profile" => admin.PutAsJsonAsync($"/api/v1/users/{otherId}", new Dictionary<string, object?> { ["username"] = $"Test {otherId}", ["aktiv"] = false }),
            "initiative" => admin.PutAsJsonAsync($"/api/v1/users/{otherId}/initiative", new UpdateInitiativeRequest(api.Data.InitiativeB)),
            "invitation" => admin.PostAsync($"/api/v1/users/{otherId}/invitation", null),
            "driver" => admin.PutAsJsonAsync($"/api/v1/drivers/{driverId}", new { Telefonnummer = "0" }),
            _ => admin.DeleteAsync($"/api/v1/users/{otherId}")
        };
        if (request == "invitation")
            await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == otherId).ExecuteUpdateAsync(set => set.SetProperty(user => user.AktiviertAm, (DateTime?)null).SetProperty(user => user.PasswortHash, "")));
        var gast = api.Data.RoleIds[AuthUtils.GastRole];

        var status = await api.WithDbAsync(async db =>
        {
            await using var other = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM Rollen ORDER BY Id FOR UPDATE");
            var waiting = SendAsync();
            Assert.NotSame(waiting, await Task.WhenAny(waiting, Task.Delay(500)));
            await db.BenutzerRollen.Where(role => role.BenutzerId == id).ExecuteUpdateAsync(set => set.SetProperty(role => role.RolleId, gast));
            await db.Benutzer.Where(user => user.Id == id).ExecuteUpdateAsync(set => set.SetProperty(user => user.AuthVersion, user => user.AuthVersion + 1));
            await other.CommitAsync();
            using var response = await waiting;
            return response.StatusCode;
        });

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal([gast], await api.WithDbAsync(db => db.BenutzerRollen.Where(role => role.BenutzerId == id).Select(role => role.RolleId).ToListAsync()));
        Assert.False(await api.WithDbAsync(async db => await db.Benutzer.AnyAsync(user => user.Email == newEmail) || await db.PasswordResetTokens.AnyAsync(token => token.UserId == otherId)));
        Assert.Equal((true, api.Data.InitiativeA, null), await api.WithDbAsync(async db =>
        {
            var other = await db.Benutzer.SingleAsync(user => user.Id == otherId);
            return (other.Aktiv, other.InitiativeId, other.Telefonnummer);
        }));
    }

    // Whoever has no password yet cannot log in, and the invitation may never arrive.
    [MariaDbFact]
    public async Task AnInvitedAdminDoesNotCount()
    {
        var (id, admin) = await LoginWithRolesAsync(AuthUtils.AdminRole);
        var (invitedId, _) = await api.CreateExtraAccountAsync(AuthUtils.AdminRole);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == invitedId).ExecuteUpdateAsync(set => set
            .SetProperty(user => user.PasswortHash, "").SetProperty(user => user.AktiviertAm, (DateTime?)null)));

        await OnlyActiveAdminsAsync([id, invitedId], async () =>
        {
            using var refused = await SaveRolesAsync(admin, id, AuthUtils.DisponentRole);
            await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, refused);
            Assert.Equal(LastAdminMessage, await refused.Content.ReadFromJsonAsync<string>());
        });
    }

    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoAdminsCannotRemoveEachOtherAtOnce(bool delete)
    {
        for (var round = 0; round < 5; round++)
        {
            var first = await LoginWithRolesAsync(AuthUtils.AdminRole);
            var second = await LoginWithRolesAsync(AuthUtils.AdminRole);

            await OnlyActiveAdminsAsync([first.Id, second.Id], async () =>
            {
                var statuses = await AtOnceAsync(2, index => index == 0 ? RemoveAsync(first.Client, second.Id) : RemoveAsync(second.Client, first.Id));

                Assert.Single(statuses, status => status is HttpStatusCode.OK or HttpStatusCode.NoContent);
                Assert.DoesNotContain(HttpStatusCode.InternalServerError, statuses);
                Assert.Equal(1, await api.WithDbAsync(db => db.Benutzer.CountAsync(user => user.Aktiv && (user.Id == first.Id || user.Id == second.Id))));
            });
        }

        Task<HttpResponseMessage> RemoveAsync(HttpClient client, int id)
            => delete ? client.DeleteAsync($"/api/v1/users/{id}") : client.PutAsJsonAsync(
                $"/api/v1/users/{id}", new Dictionary<string, object?> { ["username"] = $"Test {id}", ["aktiv"] = false });
    }

    // The entry in the log needs the own account too, which the other one is just changing.
    [MariaDbTheory]
    [InlineData("")]
    [InlineData("/initiative")]
    public async Task TwoAdminsCanChangeEachOtherAtOnce(string what)
    {
        for (var round = 0; round < 5; round++)
        {
            var first = await LoginWithRolesAsync(AuthUtils.AdminRole);
            var second = await LoginWithRolesAsync(AuthUtils.AdminRole);

            var statuses = await AtOnceAsync(2, index => index == 0 ? ChangeAsync(first.Client, second.Id) : ChangeAsync(second.Client, first.Id));

            // Moved to another initiative, the slower one can already have to log in again.
            Assert.All(statuses, status => Assert.True(status == HttpStatusCode.OK || (what != "" && status == HttpStatusCode.Unauthorized), $"unexpected answer {status}"));
        }

        async Task<HttpResponseMessage> ChangeAsync(HttpClient client, int id)
        {
            var name = await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id).Select(user => user.Nutzername).SingleAsync());
            return await client.PutAsJsonAsync($"/api/v1/users/{id}{what}", what == ""
                ? new Dictionary<string, object?> { ["username"] = name, ["ort"] = "Musterstadt" }
                : new Dictionary<string, object?> { ["initiativeId"] = api.Data.InitiativeB });
        }
    }

    // Somebody of the disposition can be a driver as well.
    [MariaDbTheory]
    [InlineData("")]
    [InlineData("/absences")]
    [InlineData("/duty-times")]
    [Trait("Anforderung", "F04")]
    public async Task TwoDriversOfTheDispositionCanChangeEachOtherAtOnce(string what)
    {
        var first = await LoginWithRolesAsync(AuthUtils.DisponentRole, AuthUtils.FahrerRole);
        var second = await LoginWithRolesAsync(AuthUtils.DisponentRole, AuthUtils.FahrerRole);
        var drivers = await api.WithDbAsync(db => db.Fahrer.Where(driver => driver.BenutzerId == first.Id || driver.BenutzerId == second.Id)
            .ToDictionaryAsync(driver => driver.BenutzerId, driver => driver.Id));

        for (var round = 0; round < 5; round++)
        {
            var statuses = await AtOnceAsync(2, index => index == 0
                ? ChangeAsync(first.Client, drivers[second.Id], round) : ChangeAsync(second.Client, drivers[first.Id], round));

            Assert.All(statuses, status => Assert.Equal(HttpStatusCode.OK, status));
        }

        Task<HttpResponseMessage> ChangeAsync(HttpClient client, int driver, int round)
        {
            var day = DateTime.Today.AddDays(round + 1);
            return what switch
            {
                "/absences" => client.PostAsJsonAsync($"/api/v1/drivers/{driver}{what}", new SaveAbwesenheitRequest(day, day.AddDays(1), AbwesenheitsArt.Urlaub)),
                "/duty-times" => client.PostAsJsonAsync($"/api/v1/drivers/{driver}{what}", new { wochentage = new[] { round + 1 }, von = "08:00", bis = "12:00" }),
                _ => client.PutAsJsonAsync($"/api/v1/drivers/{driver}", new { Telefonnummer = $"{round}" })
            };
        }
    }

    [MariaDbFact]
    [Trait("Anforderung", "F04")]
    public async Task AnAbsenceCanBeChangedWhileItIsBeingDeleted()
    {
        var disposition = await LoginWithRolesAsync(AuthUtils.DisponentRole);
        var driver = await LoginWithRolesAsync(AuthUtils.FahrerRole);
        var driverId = await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == driver.Id).Select(item => item.Id).SingleAsync());
        var day = DateTime.Today.AddDays(1);

        for (var round = 0; round < 15; round++)
        {
            using var added = await driver.Client.PostAsJsonAsync($"/api/v1/drivers/{driverId}/absences", new SaveAbwesenheitRequest(day, day.AddDays(1), AbwesenheitsArt.Urlaub));
            await ApiAssert.StatusAsync(HttpStatusCode.OK, added);
            var url = $"/api/v1/absences/{(await added.Content.ReadFromJsonAsync<AbwesenheitDto>())!.Id}";

            var statuses = await AtOnceAsync(2, index => index == 0
                ? disposition.Client.DeleteAsync(url)
                : driver.Client.PutAsJsonAsync(url, new SaveAbwesenheitRequest(day, day.AddDays(2), AbwesenheitsArt.Urlaub)));

            Assert.Equal(HttpStatusCode.NoContent, statuses[0]);
            Assert.True(statuses[1] is HttpStatusCode.OK or HttpStatusCode.NotFound, $"unexpected answer {statuses[1]}");
        }
    }

    private static async Task<List<HttpStatusCode>> AtOnceAsync(int count, Func<int, Task<HttpResponseMessage>> send)
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, count).Select(send));
        var statuses = responses.Select(response => response.StatusCode).ToList();
        foreach (var response in responses)
            response.Dispose();
        return statuses;
    }

    // Blocks every other admin for the time of the test.
    private async Task OnlyActiveAdminsAsync(int[] ids, Func<Task> run)
    {
        var others = await api.WithDbAsync(db => db.Benutzer
            .Where(user => user.Aktiv && !ids.Contains(user.Id) && user.BenutzerRollen.Any(item => item.Rolle!.Rollenname == AuthUtils.AdminRole))
            .Select(user => user.Id).ToListAsync());
        await SetActiveAsync(others, false);
        try
        {
            await run();
        }
        finally
        {
            await SetActiveAsync(others, true);
        }
    }

    private Task<int> SetActiveAsync(List<int> ids, bool active)
        => api.WithDbAsync(db => db.Benutzer.Where(user => ids.Contains(user.Id))
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.Aktiv, active)));

    private Task<int> AdminsAsync(params int[] ids)
        => api.WithDbAsync(db => db.BenutzerRollen
            .CountAsync(item => ids.Contains(item.BenutzerId) && item.Rolle!.Rollenname == AuthUtils.AdminRole));

    private async Task<(int Id, HttpClient Client)> LoginWithRolesAsync(params string[] roles)
    {
        var (id, email) = await api.CreateExtraAccountAsync(roles);
        return (id, await api.LoginAsync(email, SeededApiFixture.Password));
    }

    private static Task<HttpResponseMessage> SaveRolesAsync(HttpClient client, int id, params string[] roles)
        => client.PutAsJsonAsync($"/api/v1/users/{id}/roles", new UpdateRolesRequest([.. roles], null));
}
