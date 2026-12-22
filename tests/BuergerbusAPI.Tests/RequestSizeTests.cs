using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Tests.Seed;
using Xunit;

namespace BuergerbusAPI.Tests;

// Runs on Kestrel, because the in-memory test server ignores size limits.
[Trait("Bereich", "Eingaben")]
[Trait("Anforderung", "P6")]
public sealed class RequestSizeTests
{
    [MariaDbTheory]
    [InlineData("Development")]
    [InlineData("Staging")]
    public async Task NoEndpointAcceptsMoreThanOneMegabyte(string environment)
    {
        const string email = "first-admin@example.invalid";
        const string password = "Synthetic start value for tests";
        var database = TestDatabase.CreateIsolatedConnectionString();
        try
        {
            await using var host = new ApiTestHost(environment, database, settings: new Dictionary<string, string?>
            {
                ["SEED_INITIATIVE_NAME"] = "Default", ["SEED_ADMIN_EMAIL"] = email, ["SEED_ADMIN_PASSWORD"] = password
            });
            host.UseKestrel(0);
            host.StartServer();
            using var client = new HttpClient { BaseAddress = host.ClientOptions.BaseAddress };
            using var loggedIn = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
            await ApiAssert.StatusAsync(HttpStatusCode.OK, loggedIn);
            var login = await loggedIn.Content.ReadFromJsonAsync<LoginResponseDto>();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);

            // The smaller one is read and refused because of its content.
            Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(client, 900_000));
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, await PostAsync(client, 1_100_000));
        }
        finally
        {
            await TestDatabase.DropQuietlyAsync(database);
        }
    }

    private static async Task<HttpStatusCode> PostAsync(HttpClient client, int length)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/users", new CreateBenutzerRequest("", new string('a', length), 0, 0));
        return response.StatusCode;
    }
}
