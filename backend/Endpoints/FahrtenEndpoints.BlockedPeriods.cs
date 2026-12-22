using System.Data;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Endpoints;

public static partial class FahrtenEndpoints
{
    private const string BlockedPeriodEntity = "BlockedPeriod";
    private const string BlockedPeriodNotFound = "Sperrzeit wurde nicht gefunden.";
    private const string SameBlockedPeriod = "Diese Sperrzeit ist für das Fahrzeug schon eingetragen.";

    // Times in which a vehicle is not available (F19), see docs/api-structure.md.
    private static void MapBlockedPeriodEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/blocked-periods", async (AppDbContext db, HttpContext httpContext) =>
        {
            var isPlanner = AuthUtils.CanManageVehicles(httpContext.User);
            // A guest gets only the times, together with the rides, from /vehicles/occupancy.
            if (!isPlanner && !AuthUtils.IsFahrer(httpContext.User))
            {
                return Results.Forbid();
            }

            return Results.Ok(await db.Sperrzeiten
                .AsNoTracking()
                .OrderBy(block => block.Von)
                .ThenBy(block => block.Id)
                .Select(block => new SperrzeitDto(block.Id, block.FahrzeugId, block.Von, block.Bis, isPlanner ? block.Grund : null))
                .ToListAsync());
        })
        .RequireAuthorization();

        app.MapPost("/api/v1/vehicles/{fahrzeugId:int}/blocked-periods", async (
            int fahrzeugId,
            SperrzeitRequest request,
            AppDbContext db,
            HttpContext httpContext,
            AuditService audit,
            RideConflictService conflictService,
            bool? confirmOverlaps
        ) =>
        {
            if (!AuthUtils.CanManageVehicles(httpContext.User))
            {
                return Results.Forbid();
            }

            if (BlockedPeriodRules.Validate(request) is { } error)
            {
                return Results.BadRequest(error);
            }

            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            await RideOccupancyService.LockVehicleAsync(db, fahrzeugId);
            var vehicle = await db.Fahrzeuge.AsNoTracking().FirstOrDefaultAsync(item => item.Id == fahrzeugId);
            if (vehicle is null)
            {
                return Results.NotFound("Fahrzeug wurde nicht gefunden.");
            }

            var block = new Sperrzeit
            {
                FahrzeugId = vehicle.Id, InitiativeId = vehicle.InitiativeId, Von = request.Von, Bis = request.Bis, Grund = request.Grund!.Trim()
            };
            if (await RefuseBlockAsync(db, conflictService, block, confirmOverlaps == true) is { } refusal)
            {
                return refusal;
            }

            db.Sperrzeiten.Add(block);
            await db.SaveChangesAsync();
            await SaveBlockEntryAsync(db, audit, httpContext, "Created", block);
            await transaction.CommitAsync();
            return Results.Created($"/api/v1/blocked-periods/{block.Id}", ToBlockedPeriodDto(block));
        })
        .Produces<SperrzeitDto>(StatusCodes.Status201Created)
        .RequireAuthorization();

        app.MapPut("/api/v1/blocked-periods/{id:int}", async (
            int id,
            SperrzeitRequest request,
            AppDbContext db,
            HttpContext httpContext,
            AuditService audit,
            RideConflictService conflictService,
            bool? confirmOverlaps
        ) =>
        {
            if (!AuthUtils.CanManageVehicles(httpContext.User))
            {
                return Results.Forbid();
            }

            if (BlockedPeriodRules.Validate(request) is { } error)
            {
                return Results.BadRequest(error);
            }

            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            if (await LoadLockedBlockAsync(db, id) is not { } block)
            {
                return Results.NotFound(BlockedPeriodNotFound);
            }

            var isSamePeriod = block.Von == request.Von && block.Bis == request.Bis;
            (block.Von, block.Bis, block.Grund) = (request.Von, request.Bis, request.Grund!.Trim());
            // Who changes only the reason has already been told about the rides.
            if (!isSamePeriod && await RefuseBlockAsync(db, conflictService, block, confirmOverlaps == true) is { } refusal)
            {
                return refusal;
            }

            await SaveBlockEntryAsync(db, audit, httpContext, "Updated", block);
            await transaction.CommitAsync();
            return Results.Ok(ToBlockedPeriodDto(block));
        })
        .Produces<SperrzeitDto>()
        .RequireAuthorization();

        app.MapDelete("/api/v1/blocked-periods/{id:int}", async (int id, AppDbContext db, HttpContext httpContext, AuditService audit) =>
        {
            if (!AuthUtils.CanManageVehicles(httpContext.User))
            {
                return Results.Forbid();
            }

            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            if (await LoadLockedBlockAsync(db, id) is not { } block)
            {
                return Results.NotFound(BlockedPeriodNotFound);
            }

            db.Sperrzeiten.Remove(block);
            await SaveBlockEntryAsync(db, audit, httpContext, "Deleted", block);
            await transaction.CommitAsync();
            return Results.NoContent();
        })
        .RequireAuthorization();
    }

    // With its vehicle locked, as for every ride that is planned with it. Needs a transaction.
    private static async Task<Sperrzeit?> LoadLockedBlockAsync(AppDbContext db, int id)
    {
        if (await db.Sperrzeiten.Where(item => item.Id == id).Select(item => (int?)item.FahrzeugId).FirstOrDefaultAsync() is not int vehicleId)
            return null;

        await RideOccupancyService.LockVehicleAsync(db, vehicleId);
        return await db.Sperrzeiten.FirstOrDefaultAsync(item => item.Id == id);
    }

    // The rides stay as they are. Whoever blocks the vehicle is told about them and decides.
    private static async Task<IResult?> RefuseBlockAsync(AppDbContext db, RideConflictService conflictService, Sperrzeit block, bool confirmed)
    {
        // Also after a double click.
        if (await db.Sperrzeiten.AnyAsync(item => item.Id != block.Id && item.FahrzeugId == block.FahrzeugId && item.Von == block.Von && item.Bis == block.Bis))
            return Results.Conflict(SameBlockedPeriod);

        return OverlapRefusal(confirmed ? [] : await conflictService.FindRidesInBlockAsync(block), confirmed,
            "In diesem Zeitraum ist das Fahrzeug schon eingeplant.");
    }

    // Stored together with the change. Without the reason, which is free text, because the log is kept longer.
    private static async Task SaveBlockEntryAsync(AppDbContext db, AuditService audit, HttpContext httpContext, string action, Sperrzeit block)
    {
        audit.Add(action, BlockedPeriodEntity, "Success", AuthUtils.GetUserId(httpContext.User), block.Id.ToString(), block.InitiativeId, new
        {
            from = block.Von.ToString("yyyy-MM-dd HH:mm"),
            to = block.Bis.ToString("yyyy-MM-dd HH:mm"),
            vehicleId = block.FahrzeugId
        });
        await db.SaveChangesAsync();
    }

    private static SperrzeitDto ToBlockedPeriodDto(Sperrzeit block) => new(block.Id, block.FahrzeugId, block.Von, block.Bis, block.Grund);
}
