using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Tests.Seed;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace BuergerbusAPI.Tests;

// The settings page names the version that runs, so a report and a delivery can be matched to the code.
[Trait("Bereich", "Betrieb")]
[Trait("Anforderung", "P3")]
public sealed class VersionApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    [MariaDbTheory]
    [InlineData("v9.8.7-3-gabc1234", "v9.8.7-3-gabc1234")]
    // Started without start.sh, or from a folder without Git.
    [InlineData("", null)]
    [InlineData(" ", null)]
    public async Task Settings_page_gets_the_version_that_runs(string configured, string? shown)
    {
        await using var host = api.Host.WithWebHostBuilder(builder => builder.UseSetting("APP_VERSION", configured));
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = (await api.ClientAsync(TestAccounts.AdminA)).DefaultRequestHeaders.Authorization;

        using var response = await client.GetAsync("/api/v1/admin/version");

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.Equal(new VersionDto(shown), await response.Content.ReadFromJsonAsync<VersionDto>());
    }
}
