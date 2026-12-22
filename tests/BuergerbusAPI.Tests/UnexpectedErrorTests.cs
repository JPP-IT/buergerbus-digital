using System.Net;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Betrieb")]
[Trait("Anforderung", "P6")]
public sealed class UnexpectedErrorTests
{
    // Nothing listens at the address of the database, so every endpoint that needs it fails.
    [Theory]
    [InlineData("Staging")]
    [InlineData("Production")]
    public async Task AFailureOfTheServerIsAnsweredWithoutDetails(string environment)
    {
        await using var host = new ApiTestHost(environment);
        using var client = host.CreateApiClient();
        // The application may run at another address than the API, and only with this header can it read the answer.
        client.DefaultRequestHeaders.Add("Origin", "http://localhost:5173");

        using var response = await client.GetAsync("/api/v1/public/footer");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("http://localhost:5173", Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.True(response.Headers.CacheControl?.NoStore);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("detail", text);
        Assert.DoesNotContain("Exception", text);
        Assert.DoesNotContain("MySql", text, StringComparison.OrdinalIgnoreCase);
    }
}
