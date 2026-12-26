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

// Which role may call which endpoint at all is covered in EndpointRulesApiTests.
[Trait("Bereich", "Rollen")]
[Trait("Anforderung", "F14")]
public sealed class RoleAccessApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    [MariaDbTheory]
    [InlineData(AuthUtils.FahrerRole, "A", HttpStatusCode.Created)]
    [InlineData(AuthUtils.AdminRole, "A", HttpStatusCode.Forbidden)]
    [InlineData(AuthUtils.FahrerRole, "B", HttpStatusCode.NotFound)]
    public async Task DispatcherCreatesAccountsOnlyWithoutAdminRightsInOwnInitiative(
        string role, string initiativeKey, HttpStatusCode expected)
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var email = $"neu-{suffix}@example.invalid";

        using var response = await dispatcher.PostAsJsonAsync("/api/v1/users", new CreateBenutzerRequest(
            $"Test Neu {suffix}", email, api.Data.RoleIds[role], api.Data.InitiativeId(initiativeKey)));

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(expected == HttpStatusCode.Created,
            await api.WithDbAsync(db => db.Benutzer.AnyAsync(user => user.Email == email)));
    }

    [MariaDbFact]
    public async Task DriversSeeNoDraftsAndNoOtherInitiative()
    {
        var driver = await api.ClientAsync(TestAccounts.FahrerA);

        var rides = await driver.GetFromJsonAsync<FahrtenDto[]>(CalendarPaths.Rides(TestData.FirstDay, TestData.LastDay));

        Assert.NotNull(rides);
        Assert.Contains(rides, ride => ride.Id == api.Data.RideA1);
        Assert.DoesNotContain(rides, ride => ride.Id == api.Data.RideA2Draft);
        Assert.DoesNotContain(rides, ride => ride.InitiativeId != api.Data.InitiativeA);
    }

    [MariaDbFact]
    public async Task GuestsGetNoRides()
    {
        var guest = await api.ClientAsync(TestAccounts.GastA);

        // The same answer for ids that do not exist, otherwise guests could count rides and passengers.
        foreach (var path in new[] { CalendarPaths.Rides(TestData.FirstDay), $"/api/v1/rides/{api.Data.RideA1}", "/api/v1/rides/999999" })
        {
            using var response = await guest.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        using var check = await guest.PatchAsJsonAsync("/api/v1/participants/999999/completion", new FahrtTeilnehmerCheckDto(true));
        Assert.Equal(HttpStatusCode.Forbidden, check.StatusCode);
    }

    // Admins can ask for any profile this way, everybody else only for the own one.
    [MariaDbTheory]
    [InlineData("fahrer.a")]
    [InlineData("gast.a")]
    public async Task NobodyReadsAnotherProfileThroughTheOwnOne(string accountKey)
    {
        var client = await api.ClientAsync(TestAccounts.ByKey(accountKey));
        var (id, _) = await api.CreateExtraAccountAsync();

        using var byId = await client.GetAsync($"/api/v1/users/me?userId={id}");

        Assert.Equal(HttpStatusCode.Forbidden, byId.StatusCode);
    }

    // What stands in the address of a request ends up in logs, so people are not looked up by their e-mail address there.
    [MariaDbTheory]
    [InlineData("admin.a")]
    [InlineData("fahrer.a")]
    [InlineData("gast.a")]
    public async Task TheOwnProfileIsNotFoundByAnEmailAddress(string accountKey)
    {
        var account = TestAccounts.ByKey(accountKey);
        var client = await api.ClientAsync(account);
        var (_, email) = await api.CreateExtraAccountAsync();

        var profile = await client.GetFromJsonAsync<UserProfileDto>($"/api/v1/users/me?email={email}");

        Assert.Equal(account.Email, profile!.Email);
    }

    [MariaDbTheory]
    [InlineData("admin.a", AdminNotificationAudience.Admin)]
    [InlineData("disponent.a", AdminNotificationAudience.Dispatcher)]
    [InlineData("fahrer.a", AdminNotificationAudience.Driver)]
    [InlineData("gast.a", AdminNotificationAudience.Guest)]
    [InlineData("disponent-fahrer.a", AdminNotificationAudience.Dispatcher, AdminNotificationAudience.Driver)]
    [InlineData("disponent-gast.a", AdminNotificationAudience.Dispatcher, AdminNotificationAudience.Guest)]
    public async Task NoticesReachOnlyTheirAudienceAndInitiative(string accountKey, params AdminNotificationAudience[] ownAudiences)
    {
        var client = await api.ClientAsync(TestAccounts.ByKey(accountKey));
        var marker = $"{Guid.NewGuid():N}";
        await api.WithDbAsync(db =>
        {
            foreach (var audience in Enum.GetValues<AdminNotificationAudience>())
            foreach (var initiativeKey in new[] { TestAccounts.InitiativeA, TestAccounts.InitiativeB })
                db.AdminNotifications.Add(new AdminNotification
                {
                    Id = Guid.NewGuid(), Title = $"{marker} {audience} {initiativeKey}", Message = "Testtext", Audience = audience,
                    InitiativeId = api.Data.InitiativeId(initiativeKey), IsActive = true, ValidFromUtc = DateTime.UtcNow.AddDays(-1)
                });
            return db.SaveChangesAsync();
        });

        var notices = await client.GetFromJsonAsync<JsonElement[]>("/api/v1/notifications/active");

        Assert.Equal(ownAudiences.Append(AdminNotificationAudience.All).Select(audience => $"{marker} {audience} A").Order(), notices!
            .Select(notice => notice.GetProperty("title").GetString()!).Where(title => title.StartsWith(marker)).Order());
    }

    [MariaDbTheory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.NotFound)]
    public async Task OnlyPublishedPagesArePublic(bool isPublished, HttpStatusCode expected)
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var slug = $"test-{Guid.NewGuid():N}";
        using var created = await admin.PostAsJsonAsync("/api/v1/admin/pages",
            new CreatePageRequest(slug, "Testseite", "Testtext", isPublished, false, null));
        Assert.True(created.IsSuccessStatusCode);

        using var response = await api.CreateAnonymousClient().GetAsync($"/api/v1/public/pages/{slug}");

        Assert.Equal(expected, response.StatusCode);
    }
}
