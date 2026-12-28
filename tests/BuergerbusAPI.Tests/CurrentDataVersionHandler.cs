using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BuergerbusAPI.Data;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BuergerbusAPI.Tests;

/// <summary>
/// The same for regular passengers, target addresses, vehicles, drivers, accounts and absences as
/// <see cref="CurrentRideVersionHandler"/> for rides: their forms send the version with the other fields. A test that
/// sends its own, also an empty one, keeps it.
/// </summary>
internal sealed partial class CurrentDataVersionHandler(ApiTestHost host) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method == HttpMethod.Put && request.Headers.Authorization is not null && request.Content is JsonContent
            && Entry().Match(request.RequestUri!.AbsolutePath) is { Success: true } match
            && JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken)) is JsonObject form && form["version"] is null
            && await CurrentVersionAsync(match.Groups["kind"].Value, int.Parse(match.Groups["id"].Value)) is { } version)
        {
            form["version"] = version;
            request.Content = JsonContent.Create(form);
        }

        return await base.SendAsync(request, cancellationToken);
    }

    private async Task<string?> CurrentVersionAsync(string kind, int id)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return kind switch
        {
            "passengers" => await db.Fahrgaeste.FindAsync(id) is { } passenger ? DataVersion.Of(passenger) : null,
            "target-addresses" => await db.Zieladressen.FindAsync(id) is { } address ? DataVersion.Of(address) : null,
            "vehicles" => await db.Fahrzeuge.FindAsync(id) is { } vehicle ? DataVersion.Of(vehicle) : null,
            "users" => await db.Benutzer.Include(user => user.Fahrer).FirstOrDefaultAsync(user => user.Id == id) is { } user ? DataVersion.Of(user) : null,
            "absences" => await db.Abwesenheiten.FindAsync(id) is { } absence ? DataVersion.Of(absence) : null,
            _ => await db.Fahrer.Include(driver => driver.Benutzer).FirstOrDefaultAsync(driver => driver.Id == id) is { } driver ? DataVersion.Of(driver, driver.Benutzer!) : null
        };
    }

    [GeneratedRegex(@"^/api/v1/(?<kind>passengers|target-addresses|vehicles|drivers|users|absences)/(?<id>\d+)$")]
    private static partial Regex Entry();
}
