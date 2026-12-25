using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Endpoints;

public static partial class FahrtenEndpoints
{
    // Rides as a file for the own calendar (F11), see docs/api-structure.md. Such calendars often belong to Google,
    // Apple or Microsoft, so the file has only what every driver sees of every ride: no names, addresses or remarks.
    private static void MapCalendarEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/rides/{id:int}/calendar", async (
            int id,
            HttpContext httpContext,
            AppDbContext db,
            SystemSettingsService settings,
            EmailSettings links
        ) =>
        {
            var user = httpContext.User;
            // Before the query, otherwise guests could count the rides.
            if (!AuthUtils.CanManageRides(user) && !AuthUtils.IsFahrer(user))
            {
                return Results.Forbid();
            }

            var ride = await BuildAccessFilteredQuery(db, user, null).FirstOrDefaultAsync(f => f.Id == id);
            if (ride is null)
            {
                return Results.NotFound("Fahrt wurde nicht gefunden.");
            }

            // In the calendar of a driver the ride of somebody else would look like an own one.
            if (!AuthUtils.CanManageRides(user)
                && (await ResolveFahrerIdAsync(db, AuthUtils.GetUserId(user)) is not { } driverId || ride.FahrerId != driverId))
            {
                return Results.Json("Du bist für diese Fahrt nicht als Fahrer eingetragen.", statusCode: StatusCodes.Status403Forbidden);
            }

            if (!HasFixedDate(ride))
            {
                return Results.BadRequest("Diese Fahrt ist nicht fest geplant. Entwürfe und abgesagte Fahrten kommen nicht in den Kalender.");
            }

            return await ToCalendarFileAsync(db, settings, links, [ride], $"buergerbus-fahrt-{ride.Id}.ics");
        })
        .RequireAuthorization();

        // The rides the account is the driver of, as under "Meine Fahrten", from today on and without an end.
        app.MapGet("/api/v1/rides/mine/calendar", async (
            HttpContext httpContext,
            AppDbContext db,
            SystemSettingsService settings,
            EmailSettings links
        ) =>
        {
            var user = httpContext.User;
            if (!AuthUtils.IsFahrer(user))
            {
                return Results.Forbid();
            }

            var driverId = await ResolveFahrerIdAsync(db, AuthUtils.GetUserId(user));
            if (!driverId.HasValue)
            {
                return Results.NoContent();
            }

            var today = RideTimes.LocalNow().Date;
            var rides = (await BuildAccessFilteredQuery(db, user, null)
                    .Where(f => f.FahrerId == driverId.Value && (f.Datum >= today || f.DatumBis >= today))
                    .OrderBy(f => f.Startzeit)
                    .ThenBy(f => f.Id)
                    .ToListAsync())
                .Where(HasFixedDate)
                .ToList();

            // Calendars refuse a file without appointments.
            return rides.Count == 0
                ? Results.NoContent()
                : await ToCalendarFileAsync(db, settings, links, rides, "buergerbus-meine-fahrten.ics");
        })
        .RequireAuthorization();
    }

    // Older data can hold a published ride without departure.
    private static bool HasFixedDate(Fahrten ride)
        => !IsDraft(ride.Status) && !IsCancelledRideStatus(ride.Status) && ride.Startzeit != default;

    private static async Task<IResult> ToCalendarFileAsync(
        AppDbContext db, SystemSettingsService settings, EmailSettings links, IReadOnlyCollection<Fahrten> rides, string fileName)
    {
        var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
        // Two installations count their rides from 1 on, but somebody can drive for both.
        var host = Uri.TryCreate(links.FrontendUrl, UriKind.Absolute, out var address) ? address.Host : "buergerbus-digital";
        var vehicles = rides.Select(ride => ride.Fahrzeug).OfType<Fahrzeug>().DistinctBy(vehicle => vehicle.Id)
            .ToDictionary(vehicle => vehicle.Id, vehicle => $"{vehicle.Bezeichnung} ({vehicle.Kennzeichen})");
        var now = DateTime.UtcNow;

        // Older rides can have an end before the start. It counts as missing, as in the occupancy of the vehicles.
        foreach (var ride in rides.Where(ride => ride.Endzeit <= ride.Startzeit))
            ride.Endzeit = null;

        // Also for planning and for the own rides only the overview, which leaves out everything personal.
        var entries = (await ToDtosAsync(db, rides, defaultDuration))
            .Select(ToOverview)
            .Select(ride => ToCalendarEntry(ride, host,
                ride.FahrzeugId is int vehicleId ? vehicles.GetValueOrDefault(vehicleId) : null, defaultDuration, now));

        return Results.File(CalendarFile.Write(entries, now), CalendarFile.ContentType, fileName);
    }

    private static CalendarEntry ToCalendarEntry(
        FahrtenDto overview, string host, string? vehicle, int defaultDurationMinutes, DateTime nowUtc)
    {
        // Adding nothing moves a time from the hour skipped in March, which older data can hold, behind the change of
        // the clocks. Calendars would each read it their own way.
        var start = RideTimes.AddMinutes(overview.Startzeit, 0);
        var end = RideTimes.AddMinutes(overview.GeplantesEnde ?? start, 0);
        var isEstimated = overview.Endzeit is null;
        // An appointment has to end after its start. Only older data can still break this rule, for example with a
        // departure in the skipped hour.
        if (end <= start)
        {
            end = RideTimes.AddMinutes(start, defaultDurationMinutes);
            isEstimated = true;
        }

        string?[] description =
        [
            vehicle is null ? null : $"Fahrzeug: {vehicle}",
            string.IsNullOrWhiteSpace(overview.Tour) ? null : $"Tour: {overview.Tour}",
            IsRentalRide(overview.Fahrttyp) ? null : $"Fahrgäste: {overview.AnzahlFahrgaeste}",
            isEstimated ? "Das Ende ist geschätzt." : null,
            $"Stand {RideTimes.ToLocal(nowUtc):dd.MM.yyyy, HH:mm} Uhr. Spätere Änderungen stehen nur in Bürgerbus Digital."
        ];

        return new CalendarEntry(
            $"fahrt-{overview.Id}@{host}",
            RideVersion.Parse(overview.Version)?.Ride ?? 0,
            start,
            end,
            $"Bürgerbus: {overview.Titel}",
            string.Join("\n", description.OfType<string>()));
    }
}
