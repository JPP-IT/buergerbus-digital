using System.Security.Claims;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Endpoints;

/// <summary>
/// Feste Dienstzeiten der Fahrer (F04). Fahrer sehen und ändern nur die eigenen, die Disposition die aller Fahrer ihrer
/// Initiative, wie bei den Abwesenheiten. Bei der Zuordnung zu Fahrten werden sie nicht geprüft.
/// </summary>
public static class DienstzeitEndpoints
{
    private const string DutyTimeEntity = "DriverDutyTime";

    public static IEndpointRouteBuilder MapDienstzeitEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/drivers/{driverId:int}/duty-times", async (int driverId, HttpContext httpContext, AppDbContext db) =>
        {
            if (!AbwesenheitEndpoints.MayUse(httpContext.User))
            {
                return Results.Forbid();
            }

            return await DriversFor(httpContext.User, db).AnyAsync(item => item.Id == driverId)
                ? Results.Ok(await ReadAsync(db, driverId))
                : Results.NotFound("Fahrer wurde nicht gefunden.");
        })
        .RequireAuthorization();

        // Answers with all duty times of the driver, because one entry can be for several days.
        app.MapPost("/api/v1/drivers/{driverId:int}/duty-times", async (
            int driverId, CreateDienstzeitenRequest request, HttpContext httpContext, AppDbContext db, AuditService audit) =>
        {
            var principal = httpContext.User;
            if (!AbwesenheitEndpoints.MayUse(principal))
            {
                return Results.Forbid();
            }

            if (DutyTimeRules.Validate(request) is { } error)
            {
                return Results.BadRequest(error);
            }

            var account = await DriversFor(principal, db)
                .Where(item => item.Id == driverId)
                .Select(item => new { item.BenutzerId, item.Benutzer!.InitiativeId })
                .FirstOrDefaultAsync();
            if (account is null)
            {
                return Results.NotFound("Fahrer wurde nicht gefunden.");
            }

            await using var transaction = await AbwesenheitEndpoints.LockAsync(db, account.BenutzerId);
            if (DutyTimeRules.FindOverlap(request, await db.Dienstzeiten.AsNoTracking().Where(item => item.FahrerId == driverId).ToListAsync()) is { } overlap)
            {
                return Results.Conflict(overlap);
            }

            var days = request.Wochentage!.Distinct().Order().ToList();
            db.Dienstzeiten.AddRange(days.Select(day => new Dienstzeit
            {
                FahrerId = driverId, InitiativeId = account.InitiativeId, Wochentag = day, Von = request.Von, Bis = request.Bis
            }));
            await db.SaveChangesAsync();
            await audit.WriteAsync("Created", DutyTimeEntity, "Success", AuthUtils.GetUserId(principal), driverId.ToString(), account.InitiativeId,
                new { driverId, days, from = request.Von, to = request.Bis });
            await transaction.CommitAsync();

            return Results.Ok(await ReadAsync(db, driverId));
        })
        .RequireAuthorization();

        app.MapDelete("/api/v1/duty-times/{id:int}", async (int id, HttpContext httpContext, AppDbContext db, AuditService audit) =>
        {
            var principal = httpContext.User;
            if (!AbwesenheitEndpoints.MayUse(principal))
            {
                return Results.Forbid();
            }

            var drivers = DriversFor(principal, db);
            var time = await db.Dienstzeiten.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == id && drivers.Any(driver => driver.Id == item.FahrerId));
            await using var transaction = await db.Database.BeginTransactionAsync();
            if (time is null || await db.Dienstzeiten.Where(item => item.Id == id).ExecuteDeleteAsync() == 0)
            {
                return Results.NotFound("Diese Dienstzeit gibt es nicht mehr.");
            }

            await audit.WriteAsync("Deleted", DutyTimeEntity, "Success", AuthUtils.GetUserId(principal), time.FahrerId.ToString(), time.InitiativeId,
                new { driverId = time.FahrerId, days = new[] { time.Wochentag }, from = time.Von, to = time.Bis });
            await transaction.CommitAsync();

            return Results.NoContent();
        })
        .RequireAuthorization();

        return app;
    }

    // Whose duty times somebody may see and change. The query filter limits them to the own initiative, except for admins.
    private static IQueryable<Fahrer> DriversFor(ClaimsPrincipal principal, AppDbContext db)
    {
        var canManage = AuthUtils.CanManageRides(principal);
        var userId = AuthUtils.GetUserId(principal);
        return db.Fahrer.Where(item => canManage || item.BenutzerId == userId);
    }

    private static async Task<List<DienstzeitDto>> ReadAsync(AppDbContext db, int driverId)
        => DienstzeitDto.ListOf(await db.Dienstzeiten.AsNoTracking().Where(item => item.FahrerId == driverId).ToListAsync());
}
