using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Betrieb")]
[Trait("Anforderung", "P6")]
public sealed class ApiSmokeTests
{
    [Fact]
    public async Task ReadinessOverHttpReturnsServiceUnavailableWithoutDatabase()
    {
        await using var host = new ApiTestHost(Environments.Production);
        using var client = host.CreateApiClient();
        client.BaseAddress = new Uri("http://localhost");

        using var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Unhealthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task LivenessOverHttpNeedsNoDatabase()
    {
        await using var host = new ApiTestHost(Environments.Production);
        using var client = host.CreateApiClient();
        client.BaseAddress = new Uri("http://localhost");

        using var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    // Answers contain personal data and tokens. They must not stay on a computer that several people use.
    [Fact]
    public async Task ApiAnswersAreNotStored()
    {
        await using var host = new ApiTestHost(Environments.Production);
        using var client = host.CreateApiClient();

        using var response = await client.GetAsync("/api/v1/rides");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore, "Cache-Control: no-store fehlt.");
    }

    [Fact]
    public async Task DevelopmentServesOpenApiAndSwaggerUi()
    {
        await using var host = new ApiTestHost();
        using var client = host.CreateApiClient();

        using var documentResponse = await client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, documentResponse.StatusCode);
        Assert.Equal("application/json", documentResponse.Content.Headers.ContentType?.MediaType);
        using var document = JsonDocument.Parse(await documentResponse.Content.ReadAsStringAsync());

        var root = document.RootElement;
        var paths = root.GetProperty("paths");
        Assert.True(paths.GetProperty("/api/v1/auth/login").TryGetProperty("post", out _));
        var rides = paths.GetProperty("/api/v1/rides");
        Assert.True(rides.TryGetProperty("get", out var getRides));
        Assert.True(rides.TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/rides/{id}").TryGetProperty("put", out _));
        var security = getRides.TryGetProperty("security", out var operationSecurity)
            ? operationSecurity
            : root.GetProperty("security");
        Assert.Contains(security.EnumerateArray(), requirement => requirement.TryGetProperty("Bearer", out _));

        var bearer = root.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");
        Assert.Equal("http", bearer.GetProperty("type").GetString());
        Assert.Equal("bearer", bearer.GetProperty("scheme").GetString(), ignoreCase: true);

        using var uiResponse = await client.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, uiResponse.StatusCode);
        Assert.Contains("Swagger UI", await uiResponse.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/swagger/v1/swagger.json")]
    [InlineData("/swagger/index.html")]
    public async Task ProductionDoesNotServeApiDocumentation(string path)
    {
        await using var host = new ApiTestHost(Environments.Production);
        using var client = host.CreateApiClient();

        using var response = await client.GetAsync(path);

        // The same answer as for every path that does not exist, also after logging in there is nothing.
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>(),
            endpoint => endpoint.RoutePattern.RawText!.Contains("swagger", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("192.0.2.10", HttpStatusCode.Unauthorized)]
    [InlineData("192.0.2.11", HttpStatusCode.TemporaryRedirect)]
    [InlineData("127.0.0.1", HttpStatusCode.TemporaryRedirect)]
    public async Task ForwardedHttpsIsAcceptedOnlyFromTheConfiguredProxy(string peer, HttpStatusCode expected)
    {
        await using var host = new ApiTestHost(Environments.Production, knownProxy: "192.0.2.10");
        using var client = host.CreateApiClient(IPAddress.Parse(peer));
        client.BaseAddress = new Uri("http://localhost");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/rides");
        request.Headers.Add("X-Forwarded-For", "198.51.100.20");
        request.Headers.Add("X-Forwarded-Proto", "https");

        using var response = await client.SendAsync(request);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task RideListRequiresAuthentication()
    {
        await using var host = new ApiTestHost();
        using var client = host.CreateApiClient();

        using var response = await client.GetAsync("/api/v1/rides");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, challenge => challenge.Scheme == "Bearer");
    }

    [Fact]
    public async Task LoginRejectsEmptyCredentials()
    {
        await using var host = new ApiTestHost();
        using var client = host.CreateApiClient();

        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest("", ""));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("http://localhost:5173", true)]
    [InlineData("https://example.invalid", false)]
    public async Task LoginPreflightAllowsCredentialsOnlyForConfiguredOrigin(string origin, bool allowed)
    {
        await using var host = new ApiTestHost();
        using var client = host.CreateApiClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/auth/login");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        if (allowed)
        {
            Assert.Equal(origin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
            Assert.Equal("true", Assert.Single(response.Headers.GetValues("Access-Control-Allow-Credentials")));
        }
        else
        {
            Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
            Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
        }
    }
}
