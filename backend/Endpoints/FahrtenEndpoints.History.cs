using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BuergerbusAPI.Endpoints;

// Who changed what in a ride (F13), read from the audit log, so it goes back as far as the log is kept.
public static partial class FahrtenEndpoints
{
    private const int MaxHistoryEntries = 200;

    private sealed record RideEntry(
        [property: JsonPropertyName("version")] int? Version,
        [property: JsonPropertyName("checks")] int? Checks,
        [property: JsonPropertyName("changes")] List<RideChange>? Changes);

    private static void MapHistoryEndpoints(IEndpointRouteBuilder app)
    {
        // With the version somebody has seen, only what happened since.
        app.MapGet("/api/v1/rides/{id:int}/history", async (int id, string? since, HttpContext httpContext, AppDbContext db) =>
        {
            if (!AuthUtils.CanManageRides(httpContext.User))
            {
                return Results.Forbid();
            }

            var ride = await db.Fahrten.AsNoTracking().Include(item => item.Teilnehmer).FirstOrDefaultAsync(item => item.Id == id);
            if (ride is null)
            {
                return Results.NotFound("Fahrt wurde nicht gefunden.");
            }

            var access = ValidateRideAccess(httpContext.User, ride);
            if (access is not null)
            {
                return access;
            }

            var seen = RideVersion.Parse(since);
            if (seen is null && !string.IsNullOrEmpty(since))
            {
                return Results.BadRequest("Der Stand der Fahrt ist ungültig.");
            }

            var entityId = id.ToString();
            var log = await db.AuditLogs.AsNoTracking()
                .Where(entry => entry.EntityType == "Ride" && entry.EntityId == entityId)
                .OrderByDescending(entry => entry.Id)
                .Take(MaxHistoryEntries)
                .ToListAsync();
            // The dates of a series are created together, with one entry for all.
            if (ride.SerieId is int seriesId)
            {
                var seriesEntityId = seriesId.ToString();
                log.AddRange(await db.AuditLogs.AsNoTracking()
                    .Where(entry => entry.EntityType == "RideSeries" && entry.EntityId == seriesEntityId && entry.Action == "Created")
                    .ToListAsync());
            }

            var steps = log.Select(entry => (Log: entry, Entry: ReadEntry(entry))).Where(step => seen is { } version
                ? step.Entry?.Changes is not null && (step.Entry.Version > version.Ride || step.Entry.Checks > version.CheckMarks)
                : step.Entry?.Changes is not null || step.Log.Action == "Created").ToList();

            return Results.Ok(await DescribeAsync(db, ride, steps));
        })
        .RequireAuthorization();
    }

    // Entries from before the history have other details, which can name people. They are left out.
    private static RideEntry? ReadEntry(AuditLog entry)
    {
        try
        {
            var read = entry.MetadataJson is null ? null : JsonSerializer.Deserialize<RideEntry>(entry.MetadataJson);
            return read?.Version is null ? null : read;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>As the disposition sees them everywhere, with the name of the account as long as somebody has entered no other.</summary>
    internal static async Task<Dictionary<int, string>> DriverNamesAsync(AppDbContext db, IReadOnlyCollection<int> driverIds, CancellationToken ct = default)
        => await db.Fahrer.AcrossInitiatives().Where(driver => driverIds.Contains(driver.Id))
            .Select(driver => new { driver.Id, driver.Benutzer!.Vorname, driver.Benutzer.Nachname, driver.Benutzer.Nutzername })
            .ToDictionaryAsync(driver => driver.Id, driver => FullName(driver.Vorname ?? string.Empty, driver.Nachname ?? string.Empty) is { Length: > 0 } name ? name : driver.Nutzername, ct);

    // Newest first. The ids become names only here, so somebody whose data is deleted has no name in the history either.
    private static async Task<List<FahrtVerlaufDto>> DescribeAsync(AppDbContext db, Fahrten ride, List<(AuditLog Log, RideEntry? Entry)> steps)
    {
        var userIds = steps.Select(step => step.Log.UserId).OfType<int>().Distinct().ToList();
        // Admins plan rides for every initiative, so these can be accounts of another one.
        var users = await db.Benutzer.AcrossInitiatives().Where(user => userIds.Contains(user.Id)).ToDictionaryAsync(user => user.Id, user => user.Nutzername);
        var driverIds = steps.SelectMany(step => step.Entry?.Changes ?? []).SelectMany(change => new[] { change.AltFahrerId, change.NeuFahrerId }).OfType<int>().Distinct().ToList();
        var drivers = await DriverNamesAsync(db, driverIds);
        string? DriverName(int? id) => id is int known ? drivers.GetValueOrDefault(known, "gelöschtes Konto") : null;

        // Before somebody took their place, a passenger was somebody else, who is not in the ride anymore.
        var passengers = ride.Teilnehmer.ToDictionary(passenger => passenger.Id, passenger => FullName(passenger.Vorname, passenger.Nachname));
        var history = new List<FahrtVerlaufDto>();
        foreach (var (log, entry) in steps)
        {
            var changes = entry?.Changes ?? [];
            history.Add(new FahrtVerlaufDto(
                log.TimestampUtc,
                log.UserId is int userId ? users.GetValueOrDefault(userId) : null,
                log.Action == "Created" ? "Angelegt" : "Geaendert",
                [.. changes.Select(change => new FahrtAenderungDto(
                    change.Feld,
                    change.Alt ?? DriverName(change.AltFahrerId),
                    change.Neu ?? DriverName(change.NeuFahrerId),
                    change.TeilnehmerId is int id && passengers.GetValueOrDefault(id) is { Length: > 0 } name ? name : null))]));

            foreach (var id in changes.Where(change => change.Feld == PassengerReplaced).Select(change => change.TeilnehmerId).OfType<int>())
                passengers.Remove(id);
        }

        return history;
    }
}
