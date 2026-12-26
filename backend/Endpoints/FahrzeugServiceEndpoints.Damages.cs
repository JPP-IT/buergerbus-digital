using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Endpoints;

public static partial class FahrzeugServiceEndpoints
{
    // In the log with the vehicle, but without the description.
    private const string DamageEntity = "Damage";

    private static readonly HashSet<string> ErlaubteSchadenStatus = new(StringComparer.OrdinalIgnoreCase)
    {
        "Offen",
        "In Bearbeitung",
        "Behoben",
        "Nicht reparierbar",
    };

    private static void MapDamageEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/vehicles/{fahrzeugId:int}/damages", async (
            int fahrzeugId,
            HttpContext httpContext,
            int? userId,
            AppDbContext db
        ) =>
        {
            if (!AuthUtils.CanManageVehicles(httpContext.User))
            {
                return Results.Forbid();
            }

            var authResult = await LoadAuthorizedVehicleAsync(httpContext.User, fahrzeugId, userId, db);
            if (authResult.Error != null)
            {
                return authResult.Error;
            }

            var schaeden = await db.Schaeden
                .AsNoTracking()
                .Where(s => s.FahrzeugId == fahrzeugId)
                .OrderByDescending(s => s.Enstanden_Am)
                .Select(s => new SchadenDto(
                    s.Id,
                    s.FahrzeugId,
                    s.InitiativeId,
                    s.Beschreibung,
                    s.Enstanden_Am,
                    s.Behoben_Am,
                    s.Status
                ))
                .ToListAsync();

            return Results.Ok(schaeden);
        })
        .RequireAuthorization();

        app.MapPost("/api/v1/vehicles/{fahrzeugId:int}/damages", async (
            int fahrzeugId,
            HttpContext httpContext,
            int? userId,
            CreateSchadenRequest request,
            AppDbContext db,
            AuditService audit
        ) =>
        {
            if (!AuthUtils.CanManageVehicles(httpContext.User))
            {
                return Results.Forbid();
            }

            await using var transaction = await LockVehicleAsync(db, fahrzeugId);
            var authResult = await LoadAuthorizedVehicleAsync(httpContext.User, fahrzeugId, userId, db);
            if (authResult.Error != null)
            {
                return authResult.Error;
            }

            var validationError = ValidateSchadenRequest(request.Beschreibung, request.Status, request.EntstandenAm, request.BehobenAm);
            if (validationError != null)
            {
                return validationError;
            }

            var schaden = new Schaden
            {
                Beschreibung = request.Beschreibung.Trim(),
                Enstanden_Am = request.EntstandenAm,
                Behoben_Am = request.BehobenAm,
                Status = request.Status.Trim(),
                FahrzeugId = fahrzeugId,
                InitiativeId = authResult.Fahrzeug!.InitiativeId,
            };

            db.Schaeden.Add(schaden);
            await db.SaveChangesAsync();
            await audit.WriteAsync("Created", DamageEntity, "Success", AuthUtils.GetUserId(httpContext.User), schaden.Id.ToString(), schaden.InitiativeId, new { vehicleId = schaden.FahrzeugId });
            await transaction.CommitAsync();

            return Results.Created($"/api/v1/damages/{schaden.Id}", new SchadenDto(
                schaden.Id,
                schaden.FahrzeugId,
                schaden.InitiativeId,
                schaden.Beschreibung,
                schaden.Enstanden_Am,
                schaden.Behoben_Am,
                schaden.Status
            ));
        })
        .Accepts<CreateSchadenRequest>("application/json")
        .Produces<SchadenDto>(StatusCodes.Status201Created)
        .RequireAuthorization();

        app.MapPut("/api/v1/damages/{id:int}", async (
            int id,
            HttpContext httpContext,
            int? userId,
            UpdateSchadenRequest request,
            AppDbContext db,
            AuditService audit
        ) =>
        {
            if (!AuthUtils.CanManageVehicles(httpContext.User))
            {
                return Results.Forbid();
            }

            await using var transaction = await LockVehicleAsync(db, await db.Schaeden.Where(s => s.Id == id).Select(s => s.FahrzeugId).FirstOrDefaultAsync());
            var schaden = await db.Schaeden
                .Include(s => s.Fahrzeug)
                .FirstOrDefaultAsync(s => s.Id == id);

            if (schaden == null)
            {
                return Results.NotFound("Schaden wurde nicht gefunden.");
            }

            var authResult = await EnsureUserCanAccessVehicleAsync(httpContext.User, schaden.FahrzeugId, userId, db, schaden.Fahrzeug);
            if (authResult != null)
            {
                return authResult;
            }

            var validationError = ValidateSchadenRequest(request.Beschreibung, request.Status, request.EntstandenAm, request.BehobenAm, schaden);
            if (validationError != null)
            {
                return validationError;
            }

            schaden.Beschreibung = request.Beschreibung.Trim();
            schaden.Enstanden_Am = request.EntstandenAm;
            schaden.Behoben_Am = request.BehobenAm;
            schaden.Status = request.Status.Trim();
            if (audit.ChangedFields(schaden) is { Length: > 0 } changes)
            {
                audit.Add("Updated", DamageEntity, "Success", AuthUtils.GetUserId(httpContext.User), id.ToString(), schaden.InitiativeId, new { vehicleId = schaden.FahrzeugId, changes });
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Results.Ok(new SchadenDto(
                schaden.Id,
                schaden.FahrzeugId,
                schaden.InitiativeId,
                schaden.Beschreibung,
                schaden.Enstanden_Am,
                schaden.Behoben_Am,
                schaden.Status
            ));
        })
        .Accepts<UpdateSchadenRequest>("application/json")
        .Produces<SchadenDto>(StatusCodes.Status200OK)
        .RequireAuthorization();

        app.MapDelete("/api/v1/damages/{id:int}", async (
            int id,
            HttpContext httpContext,
            int? userId,
            AppDbContext db,
            AuditService audit
        ) =>
        {
            if (!AuthUtils.CanManageVehicles(httpContext.User))
            {
                return Results.Forbid();
            }

            await using var transaction = await LockVehicleAsync(db, await db.Schaeden.Where(s => s.Id == id).Select(s => s.FahrzeugId).FirstOrDefaultAsync());
            var schaden = await db.Schaeden
                .Include(s => s.Fahrzeug)
                .FirstOrDefaultAsync(s => s.Id == id);

            if (schaden == null)
            {
                return Results.NotFound("Schaden wurde nicht gefunden.");
            }

            var authResult = await EnsureUserCanAccessVehicleAsync(httpContext.User, schaden.FahrzeugId, userId, db, schaden.Fahrzeug);
            if (authResult != null)
            {
                return authResult;
            }

            db.Schaeden.Remove(schaden);
            audit.Add("Deleted", DamageEntity, "Success", AuthUtils.GetUserId(httpContext.User), id.ToString(), schaden.InitiativeId, new { vehicleId = schaden.FahrzeugId });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Results.NoContent();
        })
        .RequireAuthorization();
    }

    private static IResult? ValidateSchadenRequest(string beschreibung, string status, DateTime entstandenAm, DateTime? behobenAm, Schaden? stored = null)
    {
        if (string.IsNullOrWhiteSpace(beschreibung))
        {
            return Results.BadRequest("Beschreibung ist erforderlich.");
        }

        if (entstandenAm == default)
        {
            return Results.BadRequest("EntstandenAm ist erforderlich.");
        }

        if (string.IsNullOrWhiteSpace(status))
        {
            return Results.BadRequest("Status ist erforderlich.");
        }

        if (!ErlaubteSchadenStatus.Contains(status.Trim()))
        {
            return Results.BadRequest("Ungültiger Schadenstatus.");
        }

        return Refuse(InputRules.RejectDate("Entstanden am", entstandenAm, stored?.Enstanden_Am)
            ?? InputRules.RejectDate("Behoben am", behobenAm, stored?.Behoben_Am)
            ?? InputRules.RejectLength("Beschreibung", beschreibung, InputRules.RemarkLength, stored?.Beschreibung));
    }
}
