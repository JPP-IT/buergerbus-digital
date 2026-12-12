using System.Net;
using Xunit;

namespace BuergerbusAPI.Tests;

// Requests without login are rejected before any endpoint runs, so no database is needed.
// The ride list is covered in ApiSmokeTests.
[Trait("Bereich", "Rollen")]
public sealed class AnonymousAccessApiTests
{
    [Theory]
    [InlineData("/api/v1/passengers")]
    [InlineData("/api/v1/users?page=1&pageSize=25")]
    [InlineData("/api/v1/users/me")]
    [InlineData("/api/v1/vehicles")]
    [InlineData("/api/v1/drivers")]
    [InlineData("/api/v1/admin/initiatives")]
    public async Task ProtectedEndpointsRequireLogin(string path)
    {
        await using var host = new ApiTestHost();
        using var client = host.CreateApiClient();

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
