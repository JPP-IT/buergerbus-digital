using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Mappers;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace BuergerbusAPI.Endpoints;

public static partial class FahrtenEndpoints
{
    private static void MapReadEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/rides", async (
            HttpContext httpContext,
            AppDbContext db,
            int? initiativeId
        ) =>
        {
            var user = httpContext.User;
            if (!AuthUtils.IsAdmin(user) && !AuthUtils.GetInitiativeId(user).HasValue)
            {
                return Results.Forbid();
            }

            var query = BuildAccessFilteredQuery(db, user, initiativeId);
            var fahrten = await query
                .OrderBy(f => f.Datum)
                .ThenBy(f => f.Startzeit)
                .ThenBy(f => f.Id)
                .ToListAsync();

            // A guest needs only the calendar overview. Do not leak passengers,
            // remarks, creator information, or other protected ride details.
            var result = await ToDtosAsync(db, fahrten);
            return Results.Ok(AuthUtils.CanManageRides(user) || AuthUtils.IsFahrer(user)
                ? result
                : result.Select(ride => ride with
                {
                    Bemerkung = null,
                    AngelegtVonUserName = string.Empty,
                    Teilnehmer = []
                }));
        })
        .RequireAuthorization();

        app.MapGet("/api/v1/rides/{id:int}", async (
            int id,
            HttpContext httpContext,
            AppDbContext db
        ) =>
        {
            var ride = await db.Fahrten
                .Include(f => f.Teilnehmer)
                    .ThenInclude(tp => tp.Fahrgast)
                .Include(f => f.Teilnehmer)
                    .ThenInclude(tp => tp.Teilstrecken)
                        .ThenInclude(t => t.Fahrgast)
                .Include(f => f.Teilstrecken)
                    .ThenInclude(t => t.Fahrgast)
                .AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == id);

            if (ride is null)
            {
                return Results.NotFound("Fahrt wurde nicht gefunden.");
            }

            var access = ValidateRideAccess(httpContext.User, ride);
            if (access is not null)
            {
                return access;
            }

            return Results.Ok((await ToDtosAsync(db, [ride])).Single());
        })
        .RequireAuthorization();
    }

    // Admins plan rides for every initiative, so the creator may belong to another one. As part of the
    // ride query the filter for the initiative would then hide the whole ride; only the name is read here.
    private static async Task<List<FahrtenDto>> ToDtosAsync(AppDbContext db, IReadOnlyCollection<Fahrten> rides)
    {
        var creatorIds = rides.Select(ride => ride.AngelegtVonUserId).Distinct().ToList();
        var names = await db.Benutzer.AcrossInitiatives()
            .Where(user => creatorIds.Contains(user.Id))
            .Select(user => new { user.Id, user.Nutzername })
            .ToDictionaryAsync(user => user.Id, user => user.Nutzername);

        return rides.Select(ride => FahrtenMapper.ToDto(ride, names.GetValueOrDefault(ride.AngelegtVonUserId, string.Empty))).ToList();
    }

    private static bool IsPublished(string? status)
        => !string.IsNullOrWhiteSpace(status)
           && status.Contains("veröffentlicht", StringComparison.OrdinalIgnoreCase)
           || status?.Contains("published", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsOpenRideStatus(string? status)
        => string.Equals(status, "Offen", StringComparison.OrdinalIgnoreCase)
           || string.Equals(status, "Open", StringComparison.OrdinalIgnoreCase);

    private static bool IsDriverVisibleRide(Fahrten ride, int? fahrerId)
          => IsPublished(ride.Status)
              || IsOpenRideStatus(ride.Status)
           || IsThemeRide(ride.Fahrttyp)
           || IsRentalRide(ride.Fahrttyp)
           || (fahrerId.HasValue && ride.FahrerId == fahrerId.Value);

    private static async Task<int?> ResolveFahrerIdAsync(AppDbContext db, int? userId)
    {
        if (!userId.HasValue)
        {
            return null;
        }

        return await db.Fahrer
            .AsNoTracking()
            .Where(f => f.BenutzerId == userId.Value)
            .Select(f => (int?)f.Id)
            .FirstOrDefaultAsync();
    }

    private static IResult? ValidateRideAccess(
        ClaimsPrincipal principal,
        Fahrten ride,
        int? selectedInitiativeId = null)
    {
        var initiativeId = AuthUtils.GetInitiativeId(principal);

        if (AuthUtils.IsAdmin(principal))
        {
            if (selectedInitiativeId.HasValue && ride.InitiativeId != selectedInitiativeId.Value)
            {
                return Results.Forbid();
            }

            return null;
        }

        if (!initiativeId.HasValue || ride.InitiativeId != initiativeId.Value)
        {
            return Results.Forbid();
        }

        if (AuthUtils.CanManageRides(principal))
        {
            return null;
        }

        // Drafts are only for planning, and guests never receive detail records.
        return AuthUtils.IsFahrer(principal) && !IsDraft(ride.Status) ? null : Results.Forbid();
    }

    private static IQueryable<Fahrten> BuildAccessFilteredQuery(
        AppDbContext db,
        ClaimsPrincipal principal,
        int? selectedInitiativeId)
    {
        var initiativeId = AuthUtils.GetInitiativeId(principal);

        var query = db.Fahrten
            .Include(f => f.Teilnehmer)
                .ThenInclude(tp => tp.Fahrgast)
            .Include(f => f.Teilnehmer)
                .ThenInclude(tp => tp.Teilstrecken)
                    .ThenInclude(t => t.Fahrgast)
            .Include(f => f.Teilstrecken)
                .ThenInclude(t => t.Fahrgast)
            .AsNoTracking();

        if (AuthUtils.IsAdmin(principal))
        {
            if (selectedInitiativeId.HasValue)
            {
                query = query.Where(f => f.InitiativeId == selectedInitiativeId.Value);
            }

            return query;
        }

        if (!initiativeId.HasValue)
        {
            return query.Where(_ => false);
        }

        query = query.Where(f => f.InitiativeId == initiativeId.Value);

        if (!AuthUtils.CanManageRides(principal))
        {
            return query.Where(f => f.Status != "Gespeichert" && f.Status != "Saved" && f.Status != "Entwurf" && f.Status != "Draft");
        }

        return query;
    }
}
