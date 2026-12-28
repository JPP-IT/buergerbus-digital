using System.Data;
using System.Security.Claims;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace BuergerbusAPI.Endpoints;

/// <summary>
/// Abwesenheiten der Fahrer (F04). Fahrer sehen und ändern nur die eigenen, die Disposition die aller Fahrer ihrer
/// Initiative. Die Trennung der Initiativen regelt der zentrale Filter in <see cref="AppDbContext"/>.
/// </summary>
public static class AbwesenheitEndpoints
{
    private const string AbsenceEntity = "DriverAbsence";
    private const string NotFoundMessage = "Diese Abwesenheit gibt es nicht mehr.";

    public static IEndpointRouteBuilder MapAbwesenheitEndpoints(this IEndpointRouteBuilder app)
    {
        // The current and the coming ones. What is over is of no use for planning.
        app.MapGet("/api/v1/absences", async (HttpContext httpContext, AppDbContext db, int? driverId, int? initiativeId) =>
        {
            var principal = httpContext.User;
            if (!MayUse(principal)
                || (!AuthUtils.IsAdmin(principal) && initiativeId.HasValue && initiativeId != AuthUtils.GetInitiativeId(principal)))
            {
                return Results.Forbid();
            }

            var now = RideTimes.LocalNow();
            var absences = await AbsencesFor(principal, db)
                .AsNoTracking()
                .Where(item => item.Bis > now
                    && (driverId == null || item.FahrerId == driverId)
                    && (initiativeId == null || item.InitiativeId == initiativeId))
                .OrderBy(item => item.Von)
                .ThenBy(item => item.Id)
                .ToListAsync();
            return Results.Ok(absences.Select(ToDto).ToList());
        })
        .RequireAuthorization();

        app.MapPost("/api/v1/drivers/{driverId:int}/absences", async (
            int driverId, SaveAbwesenheitRequest request, HttpContext httpContext, AppDbContext db, AuditService audit) =>
        {
            var principal = httpContext.User;
            if (!MayUse(principal))
            {
                return Results.Forbid();
            }

            if (AbsenceRules.Validate(request, RideTimes.LocalNow()) is { } error)
            {
                return Results.BadRequest(error);
            }

            var drivers = DriversFor(principal, db).Where(item => item.Id == driverId);
            await using var transaction = await LockAsync(db, await drivers.Select(item => item.BenutzerId).FirstOrDefaultAsync());
            if (await ReadInitiativeAsync(drivers) is not { } initiative)
            {
                return Results.NotFound("Fahrer wurde nicht gefunden.");
            }

            if (await FindOverlapAsync(db, driverId, request) is { } overlap)
            {
                return overlap;
            }

            var absence = new Abwesenheit { FahrerId = driverId, InitiativeId = initiative };
            Apply(request, absence);
            db.Abwesenheiten.Add(absence);
            await db.SaveChangesAsync();
            await WriteEntryAsync(audit, "Created", AuthUtils.GetUserId(principal), absence);
            await transaction.CommitAsync();

            return Results.Ok(ToDto(absence));
        })
        .RequireAuthorization();

        app.MapPut("/api/v1/absences/{id:int}", async (
            int id, SaveAbwesenheitRequest request, HttpContext httpContext, AppDbContext db, AuditService audit) =>
        {
            var principal = httpContext.User;
            if (!MayUse(principal))
            {
                return Results.Forbid();
            }

            var absences = AbsencesFor(principal, db).Where(item => item.Id == id);
            await using var transaction = await LockAsync(db, await absences.Select(item => item.Fahrer!.BenutzerId).FirstOrDefaultAsync());
            if (await absences.FirstOrDefaultAsync() is not { } absence)
            {
                return Results.NotFound(NotFoundMessage);
            }

            if (DataVersion.RefuseOutdated(request.Version, DataVersion.Of(absence), "Diese Abwesenheit wurde inzwischen geändert.") is { } outdated)
            {
                return outdated;
            }

            if (AbsenceRules.Validate(request, RideTimes.LocalNow(), isChange: true) is { } error)
            {
                return Results.BadRequest(error);
            }

            if (await FindOverlapAsync(db, absence.FahrerId, request, ignoreId: id) is { } overlap)
            {
                return overlap;
            }

            Apply(request, absence);
            var changes = audit.ChangedFields(absence);
            if (changes.Length > 0)
            {
                await WriteEntryAsync(audit, "Updated", AuthUtils.GetUserId(principal), absence, changes);
                await transaction.CommitAsync();
            }

            return Results.Ok(ToDto(absence));
        })
        .RequireAuthorization();

        app.MapDelete("/api/v1/absences/{id:int}", async (int id, HttpContext httpContext, AppDbContext db, AuditService audit) =>
        {
            var principal = httpContext.User;
            if (!MayUse(principal))
            {
                return Results.Forbid();
            }

            var absences = AbsencesFor(principal, db).Where(item => item.Id == id);
            await using var transaction = await LockAsync(db, await absences.Select(item => item.Fahrer!.BenutzerId).FirstOrDefaultAsync());
            if (await absences.FirstOrDefaultAsync() is not { } absence)
            {
                return Results.NotFound(NotFoundMessage);
            }

            db.Abwesenheiten.Remove(absence);
            await WriteEntryAsync(audit, "Deleted", AuthUtils.GetUserId(principal), absence);
            await transaction.CommitAsync();

            return Results.NoContent();
        })
        .RequireAuthorization();

        return app;
    }

    internal static bool MayUse(ClaimsPrincipal principal) => AuthUtils.CanManageRides(principal) || AuthUtils.IsFahrer(principal);

    // The absences somebody may see and change. The query filter limits them to the own initiative, except for admins.
    private static IQueryable<Abwesenheit> AbsencesFor(ClaimsPrincipal principal, AppDbContext db)
    {
        if (AuthUtils.CanManageRides(principal))
        {
            return db.Abwesenheiten;
        }

        var userId = AuthUtils.GetUserId(principal);
        return db.Abwesenheiten.Where(item => item.Fahrer!.BenutzerId == userId);
    }

    // For whom somebody may enter absences and duty times. The query filter limits them to the own initiative, except for
    // admins.
    internal static IQueryable<Fahrer> DriversFor(ClaimsPrincipal principal, AppDbContext db)
    {
        var canManage = AuthUtils.CanManageRides(principal);
        var userId = AuthUtils.GetUserId(principal);
        return db.Fahrer.Where(item => canManage || item.BenutzerId == userId);
    }

    // To be read after the lock, because the account may have moved to another initiative until then.
    internal static Task<int?> ReadInitiativeAsync(IQueryable<Fahrer> drivers)
        => drivers.Select(item => (int?)item.Benutzer!.InitiativeId).FirstOrDefaultAsync();

    // The driver and the disposition may enter the same holiday at the same moment. The account is locked, because
    // whoever deletes it locks it before the driver. The rules come first, because the entry in the log needs the own
    // account too, see UserEndpoints.LockAccountRulesAsync.
    internal static async Task<IDbContextTransaction> LockAsync(AppDbContext db, int accountId)
    {
        var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        await UserEndpoints.LockAccountRulesAsync(db);
        await db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {accountId} FOR UPDATE");
        return transaction;
    }

    // Periods are half-open: one may start when the other ends.
    private static async Task<IResult?> FindOverlapAsync(AppDbContext db, int driverId, SaveAbwesenheitRequest request, int? ignoreId = null)
    {
        var overlap = await db.Abwesenheiten.AsNoTracking()
            .Where(item => item.FahrerId == driverId && item.Id != ignoreId && item.Von < request.Bis && item.Bis > request.Von)
            .OrderBy(item => item.Von)
            .Select(item => new { item.Von, item.Bis })
            .FirstOrDefaultAsync();
        return overlap is null ? null : Results.Conflict(AbsenceRules.OverlapError(overlap.Von, overlap.Bis, RideTimes.LocalNow()));
    }

    private static void Apply(SaveAbwesenheitRequest request, Abwesenheit absence)
    {
        absence.Von = request.Von;
        absence.Bis = request.Bis;
        absence.Art = request.Art!.Value;
    }

    // Without the kind: the log is kept for its own time, and an illness has no place there.
    private static Task WriteEntryAsync(AuditService audit, string action, int? userId, Abwesenheit absence, string[]? changes = null)
        => audit.WriteAsync(action, AbsenceEntity, "Success", userId, absence.Id.ToString(), absence.InitiativeId,
            changes is null
                ? new { driverId = absence.FahrerId, from = absence.Von, to = absence.Bis }
                : new { driverId = absence.FahrerId, from = absence.Von, to = absence.Bis, changes });

    private static AbwesenheitDto ToDto(Abwesenheit absence)
        => new(absence.Id, absence.FahrerId, absence.Von, absence.Bis, absence.Art, DataVersion.Of(absence));
}
