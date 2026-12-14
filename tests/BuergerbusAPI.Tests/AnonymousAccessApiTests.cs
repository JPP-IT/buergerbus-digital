using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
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

    // New endpoints need a login unless they are opened on purpose, and then they belong in this list.
    [Fact]
    [Trait("Anforderung", "F14")]
    public async Task OnlyTheseEndpointsWorkWithoutLogin()
    {
        await using var host = new ApiTestHost();

        var paths = host.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(endpoint => ((RouteEndpoint)endpoint).RoutePattern.RawText);

        Assert.Equal(
            [
                "/api/v1/auth/forgot-password", "/api/v1/auth/login", "/api/v1/auth/logout",
                "/api/v1/auth/refresh", "/api/v1/auth/reset-password",
                "/api/v1/public/footer", "/api/v1/public/pages/{slug}",
                // Development only
                "/swagger/{documentName}/swagger.json"
            ],
            paths.Order());
    }

    [Fact]
    [Trait("Anforderung", "F14")]
    public async Task PathsWithoutAnyRuleRequireLogin()
    {
        await using var host = new ApiTestHost();
        using var client = host.CreateApiClient();

        using var response = await client.GetAsync("/api/v1/ohne-regel");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
