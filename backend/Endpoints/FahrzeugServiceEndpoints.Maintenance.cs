using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Endpoints;

public static partial class FahrzeugServiceEndpoints
{
    // In the log with the vehicle, but without the reason or the place.
    private const string MaintenanceEntity = "Maintenance";

    private static void MapMaintenanceEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/vehicles/{fahrzeugId:int}/maintenance", async (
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

            var wartungen = await db.Wartungen
                .AsNoTracking()
                .Where(w => w.FahrzeugId == fahrzeugId)
                .OrderByDescending(w => w.LetzterTermin)
                .Select(w => new WartungDto(
                    w.Id,
                    w.FahrzeugId,
                    w.InitiativeId,
                    w.LetzterTermin,
                    w.NaechsterTermin,
                    w.Grund,
                    w.Ort,
                    w.Kosten
                ))
                .ToListAsync();

            return Results.Ok(wartungen);
        })
        .RequireAuthorization();

        app.MapPost("/api/v1/vehicles/{fahrzeugId:int}/maintenance", async (
            int fahrzeugId,
            HttpContext httpContext,
            int? userId,
            CreateWartungRequest request,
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

            var validationError = ValidateWartungRequest(request.LetzterTermin, request.NaechsterTermin, request.Grund, request.Ort);
            if (validationError != null)
            {
                return validationError;
            }

            var wartung = new Wartungen
            {
                LetzterTermin = request.LetzterTermin,
                NaechsterTermin = request.NaechsterTermin,
                Grund = string.IsNullOrWhiteSpace(request.Grund) ? null : request.Grund.Trim(),
                Ort = request.Ort.Trim(),
                Kosten = request.Kosten,
                FahrzeugId = fahrzeugId,
                InitiativeId = authResult.Fahrzeug!.InitiativeId,
            };

            db.Wartungen.Add(wartung);
            await db.SaveChangesAsync();
            await audit.WriteAsync("Created", MaintenanceEntity, "Success", AuthUtils.GetUserId(httpContext.User), wartung.Id.ToString(), wartung.InitiativeId, new { vehicleId = wartung.FahrzeugId });
            await transaction.CommitAsync();

            return Results.Created($"/api/v1/maintenance/{wartung.Id}", new WartungDto(
                wartung.Id,
                wartung.FahrzeugId,
                wartung.InitiativeId,
                wartung.LetzterTermin,
                wartung.NaechsterTermin,
                wartung.Grund,
                wartung.Ort,
                wartung.Kosten
            ));
        })
        .Accepts<CreateWartungRequest>("application/json")
        .Produces<WartungDto>(StatusCodes.Status201Created)
        .RequireAuthorization();

        app.MapPut("/api/v1/maintenance/{id:int}", async (
            int id,
            HttpContext httpContext,
            int? userId,
            UpdateWartungRequest request,
            AppDbContext db,
            AuditService audit
        ) =>
        {
            if (!AuthUtils.CanManageVehicles(httpContext.User))
            {
                return Results.Forbid();
            }

            await using var transaction = await LockVehicleAsync(db, await db.Wartungen.Where(w => w.Id == id).Select(w => w.FahrzeugId).FirstOrDefaultAsync());
            var wartung = await db.Wartungen
                .Include(w => w.Fahrzeug)
                .FirstOrDefaultAsync(w => w.Id == id);

            if (wartung == null)
            {
                return Results.NotFound("Wartung wurde nicht gefunden.");
            }

            var authResult = await EnsureUserCanAccessVehicleAsync(httpContext.User, wartung.FahrzeugId, userId, db, wartung.Fahrzeug);
            if (authResult != null)
            {
                return authResult;
            }

            var validationError = ValidateWartungRequest(request.LetzterTermin, request.NaechsterTermin, request.Grund, request.Ort, wartung);
            if (validationError != null)
            {
                return validationError;
            }

            wartung.LetzterTermin = request.LetzterTermin;
            wartung.NaechsterTermin = request.NaechsterTermin;
            wartung.Grund = string.IsNullOrWhiteSpace(request.Grund) ? null : request.Grund.Trim();
            wartung.Ort = request.Ort.Trim();
            wartung.Kosten = request.Kosten;
            if (audit.ChangedFields(wartung) is { Length: > 0 } changes)
            {
                audit.Add("Updated", MaintenanceEntity, "Success", AuthUtils.GetUserId(httpContext.User), id.ToString(), wartung.InitiativeId, new { vehicleId = wartung.FahrzeugId, changes });
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Results.Ok(new WartungDto(
                wartung.Id,
                wartung.FahrzeugId,
                wartung.InitiativeId,
                wartung.LetzterTermin,
                wartung.NaechsterTermin,
                wartung.Grund,
                wartung.Ort,
                wartung.Kosten
            ));
        })
        .Accepts<UpdateWartungRequest>("application/json")
        .Produces<WartungDto>(StatusCodes.Status200OK)
        .RequireAuthorization();

        app.MapDelete("/api/v1/maintenance/{id:int}", async (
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

            await using var transaction = await LockVehicleAsync(db, await db.Wartungen.Where(w => w.Id == id).Select(w => w.FahrzeugId).FirstOrDefaultAsync());
            var wartung = await db.Wartungen
                .Include(w => w.Fahrzeug)
                .FirstOrDefaultAsync(w => w.Id == id);

            if (wartung == null)
            {
                return Results.NotFound("Wartung wurde nicht gefunden.");
            }

            var authResult = await EnsureUserCanAccessVehicleAsync(httpContext.User, wartung.FahrzeugId, userId, db, wartung.Fahrzeug);
            if (authResult != null)
            {
                return authResult;
            }

            db.Wartungen.Remove(wartung);
            audit.Add("Deleted", MaintenanceEntity, "Success", AuthUtils.GetUserId(httpContext.User), id.ToString(), wartung.InitiativeId, new { vehicleId = wartung.FahrzeugId });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Results.NoContent();
        })
        .RequireAuthorization();
    }

    // A date counts until the same maintenance has been done again. Another one leaves it as it is: an oil change says
    // nothing about the inspection. Without a reason nobody knows which one it was, so the date must have come as well.
    // Not part of the query: MariaDB 11.4.14 gives wrong dates for a NOT EXISTS inside a column of the list.
    private static async Task<Dictionary<int, DateTime>> NextMaintenanceAsync(IQueryable<Wartungen> maintenance, DateTime today)
    {
        var entries = await maintenance.Select(w => new { w.FahrzeugId, w.Grund, w.LetzterTermin, w.NaechsterTermin }).ToListAsync();
        return entries
            .GroupBy(w => (w.FahrzeugId, Grund: w.Grund?.ToUpperInvariant()))
            .SelectMany(same =>
            {
                var lastDone = same.Where(w => w.LetzterTermin <= today).Max(w => (DateTime?)w.LetzterTermin);
                return same.Where(w => w.NaechsterTermin != null
                    && (lastDone == null || w.LetzterTermin >= lastDone || w.Grund == null && w.NaechsterTermin > lastDone));
            })
            .GroupBy(w => w.FahrzeugId)
            .ToDictionary(due => due.Key, due => due.Min(w => w.NaechsterTermin!.Value));
    }

    private static IResult? ValidateWartungRequest(DateTime letzterTermin, DateTime? naechsterTermin, string? grund, string ort, Wartungen? stored = null)
    {
        if (letzterTermin == default)
        {
            return Results.BadRequest("LetzterTermin ist erforderlich.");
        }

        if (string.IsNullOrWhiteSpace(ort))
        {
            return Results.BadRequest("Ort ist erforderlich.");
        }

        return Refuse(InputRules.RejectDate("Letzter Termin", letzterTermin, stored?.LetzterTermin)
            ?? InputRules.RejectDate("Nächster Termin", naechsterTermin, stored?.NaechsterTermin)
            ?? InputRules.RejectLength("Ort", ort, InputRules.TextLength, stored?.Ort)
            ?? InputRules.RejectLength("Grund", grund, InputRules.RemarkLength, stored?.Grund));
    }
}
