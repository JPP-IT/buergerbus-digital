using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Endpoints;

public static partial class FahrtenEndpoints
{
    // The calendar of the guests: which vehicle is taken and when, see docs/role-permissions.md.
    private static void MapOccupancyEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/vehicles/occupancy", async (
            HttpContext httpContext,
            AppDbContext db,
            SystemSettingsService settings
        ) =>
        {
            var user = httpContext.User;
            if (!AuthUtils.IsAdmin(user) && !AuthUtils.GetInitiativeId(user).HasValue)
            {
                return Results.Forbid();
            }

            var rides = await db.Fahrten
                .AsNoTracking()
                .Where(ride => ride.FahrzeugId != null && ride.Startzeit != default)
                .OrderBy(ride => ride.Startzeit)
                .ThenBy(ride => ride.Id)
                .Select(ride => new
                {
                    FahrzeugId = ride.FahrzeugId!.Value,
                    ride.Status,
                    ride.Fahrttyp,
                    ride.Startzeit,
                    ride.Endzeit,
                    ride.DatumBis,
                    LastPassengerTime = ride.Teilstrecken.Max(segment => segment.Endzeit ?? segment.Startzeit)
                })
                .ToListAsync();
            var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;

            return Results.Ok(rides
                .Where(ride => !IsDraft(ride.Status) && !IsCancelledRideStatus(ride.Status))
                .Select(ride => new FahrzeugBelegungDto(
                    ride.FahrzeugId,
                    ride.Startzeit,
                    PlannedEnd(ride.Startzeit, ride.Endzeit) ?? (IsRentalRide(ride.Fahrttyp)
                        ? (ride.DatumBis ?? ride.Startzeit).Date.AddDays(1)
                        : EndOfRide(ride.Startzeit.AddMinutes(defaultDuration), ride.LastPassengerTime)))));
        })
        .RequireAuthorization();
    }

    // The last check mark enters that moment as the end, maybe days later and always in UTC. It can be told
    // apart by its seconds, planned times have none.
    private static DateTime? PlannedEnd(DateTime start, DateTime? end)
        => end > start && end.Value.Ticks % TimeSpan.TicksPerMinute == 0 ? end : null;

    // A ride in progress has no end, but its passengers may still be on the way after the usual duration.
    private static DateTime EndOfRide(DateTime usualEnd, DateTime? lastPassengerTime)
        => lastPassengerTime > usualEnd ? lastPassengerTime.Value : usualEnd;
}
