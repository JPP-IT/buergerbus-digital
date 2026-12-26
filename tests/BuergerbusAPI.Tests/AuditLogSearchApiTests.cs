using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>What the page of the log finds with its search field and its two filters.</summary>
[Trait("Bereich", "Änderungsprotokoll")]
[Trait("Anforderung", "P6")]
public sealed class AuditLogSearchApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    [MariaDbFact]
    public async Task TheSearchFindsThePersonAndTheInitiativeInTheList()
    {
        var (userId, email) = await api.CreateExtraAccountAsync();
        var name = await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == userId).Select(user => user.Nutzername).SingleAsync());
        var byPerson = await AddAsync("Created", "Passenger", userId, null);
        var ofInitiative = await AddAsync("Created", "Passenger", null, api.Data.InitiativeB);
        var neither = await AddAsync("Created", "Passenger", null, null);

        Assert.Contains(byPerson, await FindAsync($"search={Uri.EscapeDataString(name)}"));
        var found = await FindAsync($"search={Uri.EscapeDataString("Testinitiative B")}");
        Assert.Contains(ofInitiative, found);
        Assert.DoesNotContain(byPerson, found);
        Assert.DoesNotContain(neither, found);
        Assert.NotEqual(name, email);
    }

    // The areas of the application name the same thing differently.
    [MariaDbTheory]
    [InlineData("Updated", "Updated", "Passenger")]
    [InlineData("Updated", "DriverUpdated", "Driver")]
    [InlineData("Updated", "SETTINGS_CHANGED", "SystemSettings")]
    [InlineData("Updated", "EMAIL_SETTINGS_CHANGED", "SystemSettings")]
    [InlineData("Updated", "InitiativeAssigned", "User")]
    [InlineData("Updated", "EMAIL_TEMPLATE_UPDATED", "EmailTemplate")]
    [InlineData("Updated", "EMAIL_TEMPLATE_RESET", "EmailTemplate")]
    [InlineData("Updated", "AdminNotificationUpdated", "AdminNotification")]
    [InlineData("Updated", "AdminNotificationActivated", "AdminNotification")]
    [InlineData("Updated", "AdminNotificationDeactivated", "AdminNotification")]
    [InlineData("Updated", "PassengerAdded", "Ride")]
    [InlineData("Updated", "PassengerUpdated", "Ride")]
    [InlineData("Updated", "PassengerRemoved", "Ride")]
    [InlineData("Updated", "PassengerDataDeleted", "Ride")]
    [InlineData("Updated", "VehicleAssigned", "Ride")]
    [InlineData("Updated", "VehicleRemoved", "Ride")]
    [InlineData("Updated", "DriverRemoved", "Ride")]
    [InlineData("Updated", "DriverSelfRegistrationCancelled", "Ride")]
    [InlineData("Updated", "CheckMarksChanged", "Ride")]
    [InlineData("Updated", "InitiativeDeleted", "Ride")]
    [InlineData("Created", "AdminNotificationCreated", "AdminNotification")]
    public async Task AnActionFindsItsOtherNamesAsWell(string filter, string action, string entityType)
    {
        var entry = await AddAsync(action, entityType, null, null);
        var other = await AddAsync("Deleted", entityType, null, null);

        var found = await FindAsync($"action={filter}");

        Assert.Contains(entry, found);
        Assert.DoesNotContain(other, found);
    }

    [MariaDbFact]
    public async Task TheUsersIncludeTheirLoginsAndPasswords()
    {
        var login = await AddAsync("login", "Benutzer", null, null);
        var roles = await AddAsync("RolesChanged", "User", null, null);
        var other = await AddAsync("Updated", "Driver", null, null);

        var found = await FindAsync("entityType=User");

        Assert.Contains(login, found);
        Assert.Contains(roles, found);
        Assert.DoesNotContain(other, found);
    }

    private Task<long> AddAsync(string action, string entityType, int? userId, int? initiativeId) => api.WithDbAsync(async db =>
    {
        // The newest one, so that it is on the first page.
        var entry = new AuditLog
        {
            TimestampUtc = DateTime.UtcNow, Action = action, EntityType = entityType, UserId = userId, InitiativeId = initiativeId, Result = "Success"
        };
        db.AuditLogs.Add(entry);
        await db.SaveChangesAsync();
        return entry.Id;
    });

    private async Task<long[]> FindAsync(string filter)
        => [.. (await (await api.ClientAsync(TestAccounts.AdminA)).GetFromJsonAsync<PagedAuditLogResultDto>(
            $"/api/v1/admin/audit-logs?page=1&pageSize=100&{filter}"))!.Items.Select(entry => entry.Id)];
}
