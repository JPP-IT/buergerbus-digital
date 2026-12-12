using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Rollen")]
public sealed class RoleAccessApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    [MariaDbTheory]
    [InlineData("fahrer.a", "GET", "/api/v1/passengers")]
    [InlineData("gast.a", "GET", "/api/v1/passengers")]
    [InlineData("fahrer.a", "GET", "/api/v1/users?page=1&pageSize=25")]
    [InlineData("gast.a", "GET", "/api/v1/users?page=1&pageSize=25")]
    [InlineData("fahrer.a", "POST", "/api/v1/users")]
    [InlineData("gast.a", "POST", "/api/v1/users")]
    [InlineData("fahrer.a", "POST", "/api/v1/rides")]
    [InlineData("gast.a", "POST", "/api/v1/rides")]
    [InlineData("disponent.a", "GET", "/api/v1/admin/initiatives")]
    [InlineData("fahrer.a", "GET", "/api/v1/admin/initiatives")]
    [InlineData("gast.a", "GET", "/api/v1/admin/initiatives")]
    [InlineData("disponent.a", "GET", "/api/v1/admin/audit-logs")]
    public async Task ManagementEndpointsAreForbiddenForRolesWithoutPermission(string accountKey, string method, string path)
    {
        var client = await api.ClientAsync(TestAccounts.ByKey(accountKey));
        var marker = $"verboten-{Guid.NewGuid():N}"[..20];

        using var response = (method, path) switch
        {
            ("POST", "/api/v1/users") => await client.PostAsJsonAsync(path, new CreateBenutzerRequest(
                $"Test {marker}", $"{marker}@example.invalid", "Initial password 1!",
                api.Data.RoleIds[AuthUtils.GastRole], api.Data.InitiativeA)),
            ("POST", "/api/v1/rides") => await client.PostAsJsonAsync(path,
                TestData.RideRequest(marker, new DateTime(2030, 9, 1, 9, 0, 0), "Offen")),
            _ => await client.GetAsync(path)
        };

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(await api.WithDbAsync(db => db.Benutzer.AnyAsync(user => user.Email.StartsWith(marker))));
        Assert.False(await api.WithDbAsync(db => db.Fahrten.AnyAsync(ride => ride.Titel == marker)));
    }

    [MariaDbTheory]
    [InlineData(AuthUtils.FahrerRole, "A", HttpStatusCode.Created)]
    [InlineData(AuthUtils.AdminRole, "A", HttpStatusCode.Forbidden)]
    [InlineData(AuthUtils.FahrerRole, "B", HttpStatusCode.Forbidden)]
    public async Task DispatcherCreatesAccountsOnlyWithoutAdminRightsInOwnInitiative(
        string role, string initiativeKey, HttpStatusCode expected)
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var email = $"neu-{suffix}@example.invalid";

        using var response = await dispatcher.PostAsJsonAsync("/api/v1/users", new CreateBenutzerRequest(
            $"Test Neu {suffix}", email, "Initial password 1!", api.Data.RoleIds[role], api.Data.InitiativeId(initiativeKey)));

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(expected == HttpStatusCode.Created,
            await api.WithDbAsync(db => db.Benutzer.AnyAsync(user => user.Email == email)));
    }

    [MariaDbTheory]
    [InlineData("fahrer.a")]
    [InlineData("gast.a")]
    public async Task DriversAndGuestsSeeNoDraftsAndNoOtherInitiative(string accountKey)
    {
        var client = await api.ClientAsync(TestAccounts.ByKey(accountKey));

        var rides = await client.GetFromJsonAsync<FahrtenDto[]>("/api/v1/rides");

        Assert.NotNull(rides);
        Assert.Contains(rides, ride => ride.Id == api.Data.RideA1);
        Assert.DoesNotContain(rides, ride => ride.Id == api.Data.RideA2Draft);
        Assert.DoesNotContain(rides, ride => ride.InitiativeId != api.Data.InitiativeA);
    }

    [MariaDbFact]
    public async Task GuestCalendarOmitsPassengersRemarkAndCreator()
    {
        var guest = await api.ClientAsync(TestAccounts.GastA);

        var rides = await guest.GetFromJsonAsync<FahrtenDto[]>("/api/v1/rides");
        using var detail = await guest.GetAsync($"/api/v1/rides/{api.Data.RideA1}");

        Assert.NotNull(rides);
        // A1 has passengers and a remark in the test data.
        Assert.Contains(rides, ride => ride.Id == api.Data.RideA1);
        Assert.All(rides, ride =>
        {
            Assert.Empty(ride.Teilnehmer);
            Assert.Null(ride.Bemerkung);
            Assert.Empty(ride.AngelegtVonUserName);
        });
        Assert.Equal(HttpStatusCode.Forbidden, detail.StatusCode);
    }
}
