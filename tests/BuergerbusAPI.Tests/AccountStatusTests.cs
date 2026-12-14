using BuergerbusAPI.Mappers;
using BuergerbusAPI.Models;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Anmeldung")]
[Trait("Anforderung", "F01")]
public sealed class AccountStatusTests
{
    [Theory]
    [InlineData(true, false, false, "invited")]
    [InlineData(true, true, true, "active")]
    // An older release stored no activation date.
    [InlineData(true, false, true, "active")]
    [InlineData(false, true, true, "inactive")]
    // Deactivated before the invitation was accepted.
    [InlineData(false, false, false, "inactive")]
    public void StatusFollowsFromActivationAndPassword(bool enabled, bool activated, bool hasPassword, string expected)
    {
        var user = new Benutzer
        {
            Nutzername = "Test Person",
            Email = "test@example.invalid",
            Aktiv = enabled,
            AktiviertAm = activated ? new DateTime(2027, 1, 15, 8, 0, 0, DateTimeKind.Utc) : null,
            PasswortHash = hasPassword ? "hash" : string.Empty
        };

        Assert.Equal(expected, UserMapper.GetAccountStatus(user));
    }
}
