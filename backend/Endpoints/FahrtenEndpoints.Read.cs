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
            SystemSettingsService settings,
            int? initiativeId,
            DateOnly? from,
            DateOnly? to
        ) =>
        {
            var user = httpContext.User;
            if (!AuthUtils.IsAdmin(user) && !AuthUtils.GetInitiativeId(user).HasValue)
            {
                return Results.Forbid();
            }

            // Guests get the occupancy of the vehicles instead.
            if (!AuthUtils.CanManageRides(user) && !AuthUtils.IsFahrer(user))
            {
                return Results.Forbid();
            }

            if (CalendarPeriod.Read(from, to, out var period) is { } periodError)
            {
                return Results.BadRequest(periodError);
            }

            // Datum is the day a ride starts. A rental can go on for several days, it belongs to each of them.
            var fahrten = await BuildAccessFilteredQuery(db, user, initiativeId)
                .Where(f => f.Datum < period.End && (f.Datum >= period.Start || f.DatumBis >= period.Start))
                .OrderBy(f => f.Datum)
                .ThenBy(f => f.Startzeit)
                .ThenBy(f => f.Id)
                .ToListAsync();

            var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
            return Results.Ok(await ToVisibleDtosAsync(db, user, fahrten, defaultDuration));
        })
        .RequireAuthorization();

        app.MapGet("/api/v1/rides/{id:int}", async (
            int id,
            HttpContext httpContext,
            AppDbContext db,
            SystemSettingsService settings
        ) =>
        {
            // Before the query, otherwise guests could count the rides.
            if (!AuthUtils.CanManageRides(httpContext.User) && !AuthUtils.IsFahrer(httpContext.User))
            {
                return Results.Forbid();
            }

            var ride = await db.Fahrten
                .Include(f => f.Fahrzeug)
                .Include(f => f.Serie)
                .Include(f => f.Teilnehmer)
                    .ThenInclude(tp => tp.Teilstrecken)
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

            var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
            return Results.Ok((await ToVisibleDtosAsync(db, httpContext.User, [ride], defaultDuration)).Single());
        })
        .RequireAuthorization();
    }

    // Admins plan rides for every initiative, so whoever created or changed a ride may belong to another one. As part
    // of the ride query the filter for the initiative would then hide the whole ride; only the names are read here.
    private static async Task<List<FahrtenDto>> ToDtosAsync(
        AppDbContext db, IReadOnlyCollection<Fahrten> rides, int defaultDurationMinutes)
    {
        var userIds = rides.Select(ride => ride.AngelegtVonUserId).Concat(rides.Select(ride => ride.GeaendertVonUserId).OfType<int>()).Distinct().ToList();
        var names = await db.Benutzer.AcrossInitiatives()
            .Where(user => userIds.Contains(user.Id))
            .Select(user => new { user.Id, user.Nutzername })
            .ToDictionaryAsync(user => user.Id, user => user.Nutzername);
        // The version of the series has to be as old as the ride. Read later, it could hide a change made in between, so
        // the queries of the endpoints read both together. Here are only rides that are locked.
        var seriesIds = rides.Where(ride => ride.Serie is null).Select(ride => ride.SerieId).OfType<int>().Distinct().ToList();
        var series = seriesIds.Count == 0 ? new Dictionary<int, FahrtSerie>() : await db.FahrtSerien.AsNoTracking()
            .Where(item => seriesIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id);

        var withoutActiveDriver = await FindRidesWithInactiveDriverAsync(db, rides, defaultDurationMinutes);

        return rides.Select(ride => FahrtenMapper.ToDto(ride,
            names.GetValueOrDefault(ride.AngelegtVonUserId, string.Empty), defaultDurationMinutes,
            ride.Serie ?? (ride.SerieId is int seriesId ? series.GetValueOrDefault(seriesId) : null),
            ride.GeaendertVonUserId is int userId ? names.GetValueOrDefault(userId) : null)
            with { FahrerNichtMehrVerfuegbar = withoutActiveDriver.Contains(ride.Id) }).ToList();
    }

    // Planned rides that keep a driver who cannot drive anymore, see docs/driver-role-coupling.md.
    private static async Task<HashSet<int>> FindRidesWithInactiveDriverAsync(
        AppDbContext db, IReadOnlyCollection<Fahrten> rides, int defaultDurationMinutes)
    {
        var localNow = RideTimes.LocalNow();
        var planned = rides.Where(ride => ride.FahrerId.HasValue && !IsRentalRide(ride.Fahrttyp) && !IsCompleted(ride.Status)
            && IsAhead(ride, defaultDurationMinutes, localNow)).ToList();
        if (planned.Count == 0)
        {
            return [];
        }

        var driverIds = planned.Select(ride => ride.FahrerId!.Value).Distinct().ToList();
        // Each with the initiative they drive for.
        var active = (await FahrerEndpoints.ActiveDrivers(db).AcrossInitiatives()
                .Where(driver => driverIds.Contains(driver.Id))
                .Select(driver => new { driver.Id, driver.Benutzer!.InitiativeId })
                .ToListAsync())
            .Select(driver => (driver.Id, driver.InitiativeId))
            .ToHashSet();
        return [.. planned.Where(ride => !active.Contains((ride.FahrerId!.Value, ride.InitiativeId))).Select(ride => ride.Id)];
    }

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

        // The route segments only by way of their passengers. Next to them, every passenger would be read once for
        // every segment of the ride. In several queries, a change in between could leave rides without passengers.
        var query = db.Fahrten
            .Include(f => f.Fahrzeug)
            .Include(f => f.Serie)
            .Include(f => f.Teilnehmer)
                .ThenInclude(tp => tp.Teilstrecken)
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
