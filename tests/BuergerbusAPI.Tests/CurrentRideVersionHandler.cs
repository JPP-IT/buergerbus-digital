using System.Text.RegularExpressions;
using BuergerbusAPI.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BuergerbusAPI.Tests;

/// <summary>
/// Every change of an existing ride has to say which version of the ride the client saw. Most tests are about
/// something else, so this adds the current one, as if the client had just loaded the ride. A test that is about the
/// version sends its own, also an empty one, and nothing is added.
/// </summary>
internal sealed partial class CurrentRideVersionHandler(ApiTestHost host) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;
        if (request.Method != HttpMethod.Get && request.Headers.Authorization is not null
            && RideOrPassenger().Match(uri.AbsolutePath) is { Success: true } match && !uri.Query.Contains("version=")
            && await CurrentVersionAsync(match.Groups["kind"].Value == "rides", int.Parse(match.Groups["id"].Value)) is { } version)
        {
            request.RequestUri = new Uri($"{uri}{(uri.Query.Length > 1 ? "&" : uri.OriginalString.EndsWith('?') ? "" : "?")}version={version}");
        }

        return await base.SendAsync(request, cancellationToken);
    }

    private async Task<string?> CurrentVersionAsync(bool isRide, int id)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rides = isRide ? db.Fahrten.Where(ride => ride.Id == id) : db.FahrtTeilnehmer.Where(passenger => passenger.Id == id).Select(passenger => passenger.Fahrt!);
        var found = await rides.Select(ride => new { ride.Version, ride.HakenStand, Serie = ride.Serie == null ? 0 : ride.Serie.Version }).FirstOrDefaultAsync();
        return found is null ? null : $"{found.Version}.{found.HakenStand}.{found.Serie}";
    }

    [GeneratedRegex(@"^/api/v1/(?<kind>rides|participants)/(?<id>\d+)(/|$)")]
    private static partial Regex RideOrPassenger();
}
