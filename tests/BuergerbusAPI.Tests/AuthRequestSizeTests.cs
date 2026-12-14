using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace BuergerbusAPI.Tests;

// Runs on Kestrel, because the in-memory test server ignores size limits.
[Trait("Bereich", "Anmeldung")]
[Trait("Anforderung", "F01")]
public sealed class AuthRequestSizeTests
{
    [Theory]
    [InlineData("/api/v1/auth/login")]
    [InlineData("/api/v1/auth/forgot-password")]
    [InlineData("/api/v1/auth/reset-password")]
    public async Task EndpointsWithoutLoginAcceptOnlySmallRequests(string path)
    {
        await using var host = new ApiTestHost();
        host.UseKestrel(0);
        host.StartServer();
        using var client = new HttpClient { BaseAddress = host.ClientOptions.BaseAddress };

        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(client, path, 1_000));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, await PostAsync(client, path, 20_000));
    }

    // Incomplete input, so the endpoints answer before they need a database.
    private static async Task<HttpStatusCode> PostAsync(HttpClient client, string path, int length)
    {
        using var response = await client.PostAsJsonAsync(path, new { email = new string('a', length), password = "" });
        return response.StatusCode;
    }
}
