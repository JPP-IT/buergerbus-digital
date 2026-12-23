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
                    Legs = ride.Teilstrecken.Select(segment => new { segment.Startzeit, segment.Terminzeit, segment.Endzeit }).ToList()
                })
                .ToListAsync();
            // A blocked vehicle is taken for a guest like any other, without the reason (F19).
            var blocks = await db.Sperrzeiten
                .AsNoTracking()
                .OrderBy(block => block.Von)
                .ThenBy(block => block.Id)
                .Select(block => new FahrzeugBelegungDto(block.FahrzeugId, block.Von, block.Bis))
                .ToListAsync();
            var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;

            return Results.Ok(rides
                .Where(ride => !IsDraft(ride.Status) && !IsCancelledRideStatus(ride.Status))
                .Select(ride => new FahrzeugBelegungDto(
                    ride.FahrzeugId,
                    ride.Startzeit,
                    ride.Endzeit > ride.Startzeit
                        ? ride.Endzeit.Value
                        : IsRentalRide(ride.Fahrttyp)
                            ? RideTimes.EndOfDay(ride.DatumBis ?? ride.Startzeit)
                            : RideTimes.PlannedEnd(ride.Startzeit, null, ride.Legs.Select(segment =>
                                new RideLegTimes(segment.Startzeit, segment.Terminzeit, segment.Endzeit)), defaultDuration)))
                .Concat(blocks));
        })
        .RequireAuthorization();
    }
}
