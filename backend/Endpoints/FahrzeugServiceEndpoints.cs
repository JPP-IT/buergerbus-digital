using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;
using System.Security.Claims;

namespace BuergerbusAPI.Endpoints;

public static class FahrzeugServiceEndpoints
{
    // In the log with the vehicle, but without the reason, the place or the description.
    private const string MaintenanceEntity = "Maintenance";
    private const string DamageEntity = "Damage";

    private static readonly HashSet<string> ErlaubteSchadenStatus = new(StringComparer.OrdinalIgnoreCase)
    {
        "Offen",
        "In Bearbeitung",
        "Behoben",
        "Nicht reparierbar",
    };

    public static IEndpointRouteBuilder MapFahrzeugServiceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/vehicles", async (
            HttpContext httpContext,
            int? userId,
            AppDbContext db
        ) =>
        {
            var principal = httpContext.User;
            var requestingInitiativeId = AuthUtils.GetInitiativeId(principal);
            var isAdmin = AuthUtils.IsAdmin(principal);

            if (!isAdmin && !requestingInitiativeId.HasValue)
            {
                return Results.Forbid();
            }

            var canManage = AuthUtils.CanManageVehicles(principal);
            if (!canManage && !AuthUtils.IsFahrer(principal))
            {
                // A guest needs no more than this for the calendar.
                return Results.Ok(await db.Fahrzeuge
                    .AsNoTracking()
                    .Where(f => f.InitiativeId == requestingInitiativeId)
                    .OrderBy(f => f.Kennzeichen)
                    .Select(f => new FahrzeugNameDto(f.Id, f.Kennzeichen, f.Bezeichnung, f.Aktiv))
                    .ToListAsync());
            }

            var today = RideTimes.LocalNow().Date;
            var fahrzeuge = await db.Fahrzeuge
                .AsNoTracking()
                .Include(f => f.Initiative)
                .Where(f => isAdmin || f.InitiativeId == requestingInitiativeId)
                .OrderBy(f => f.Kennzeichen)
                .Select(f => new FahrzeugDto(
                    f.Id,
                    f.Kennzeichen,
                    f.Bezeichnung,
                    f.Kapazitaet,
                    f.Kilometerstand,
                    f.Betriebsaufnahme,
                    canManage ? f.Bemerkung : null,
                    f.Status,
                    f.Aktiv,
                    f.InitiativeId,
                    f.Initiative != null ? f.Initiative.Name : null,
                    db.Wartungen
                        .Where(w => w.FahrzeugId == f.Id && w.LetzterTermin <= today)
                        .OrderByDescending(w => w.LetzterTermin)
                        .Select(w => (DateTime?)w.LetzterTermin)
                        .FirstOrDefault(),
                    null,
                    db.Schaeden
                        .Where(s => s.FahrzeugId == f.Id && s.Status == "Offen")
                        .Count(),
                    // Without the remark, a driver must not see either when it changes.
                    canManage ? DataVersion.Of(f) : null
                ))
                .ToListAsync();

            var nextMaintenance = await NextMaintenanceAsync(db.Wartungen, today);
            return Results.Ok(fahrzeuge.Select(f => nextMaintenance.TryGetValue(f.Id, out var next) ? f with { NaechsteWartung = next } : f));
        })
        .RequireAuthorization();

        app.MapPost("/api/v1/vehicles", async (
            HttpContext httpContext,
            int? userId,
            CreateFahrzeugRequest request,
            AppDbContext db,
            AuditService audit
        ) =>
        {
            if (!AuthUtils.CanManageVehicles(httpContext.User))
            {
                return Results.Forbid();
            }

            var userResult = await LoadUserWithInitiativeAsync(httpContext.User, userId, db);
            if (userResult.Error != null)
            {
                return userResult.Error;
            }

            if (!AuthUtils.IsAdmin(httpContext.User) && request.InitiativeId != userResult.User!.InitiativeId)
            {
                return Results.Forbid();
            }

            var validationError = ValidateFahrzeugRequest(
                request.Kennzeichen,
                request.Bezeichnung,
                request.Kapazitaet,
                request.Kilometerstand,
                request.Betriebsaufnahme,
                request.InitiativeId,
                request.Bemerkung,
                request.Status
            );

            if (validationError != null)
            {
                return validationError;
            }

            var initiativeExists = await db.Initiativen.AnyAsync(i => i.Id == request.InitiativeId);
            if (!initiativeExists)
            {
                return Results.BadRequest("Initiative ist ungültig.");
            }

            var status = string.IsNullOrWhiteSpace(request.Status)
                ? "Einsatzbereit"
                : request.Status.Trim();

            var fahrzeug = new Fahrzeug
            {
                Kennzeichen = request.Kennzeichen.Trim(),
                Bezeichnung = request.Bezeichnung.Trim(),
                Kapazitaet = request.Kapazitaet,
                Kilometerstand = request.Kilometerstand,
                Betriebsaufnahme = request.Betriebsaufnahme,
                Bemerkung = string.IsNullOrWhiteSpace(request.Bemerkung) ? null : request.Bemerkung.Trim(),
                Status = status,
                Aktiv = true,
                InitiativeId = request.InitiativeId,
            };

            await using var transaction = await db.Database.BeginTransactionAsync();
            db.Fahrzeuge.Add(fahrzeug);
            await db.SaveChangesAsync();
            await audit.WriteAsync("Created", "Vehicle", "Success", AuthUtils.GetUserId(httpContext.User), fahrzeug.Id.ToString(), fahrzeug.InitiativeId, new { label = fahrzeug.Bezeichnung, licensePlate = fahrzeug.Kennzeichen, status = fahrzeug.Status });
            await transaction.CommitAsync();

            var initiativeName = await db.Initiativen
                .Where(i => i.Id == fahrzeug.InitiativeId)
                .Select(i => i.Name)
                .FirstOrDefaultAsync();

            return Results.Created($"/api/v1/vehicles/{fahrzeug.Id}", new FahrzeugDto(
                fahrzeug.Id,
                fahrzeug.Kennzeichen,
                fahrzeug.Bezeichnung,
                fahrzeug.Kapazitaet,
                fahrzeug.Kilometerstand,
                fahrzeug.Betriebsaufnahme,
                fahrzeug.Bemerkung,
                fahrzeug.Status,
                fahrzeug.Aktiv,
                fahrzeug.InitiativeId,
                initiativeName,
                null,
                null,
                0,
                DataVersion.Of(fahrzeug)
            ));
        })
        .Accepts<CreateFahrzeugRequest>("application/json")
        .Produces<FahrzeugDto>(StatusCodes.Status201Created)
        .RequireAuthorization();

        app.MapPut("/api/v1/vehicles/{id:int}", async (
            int id,
            HttpContext httpContext,
            int? userId,
            UpdateFahrzeugRequest request,
            AppDbContext db,
            AuditService audit,
            SystemSettingsService settings
        ) =>
        {
            if (!AuthUtils.CanManageVehicles(httpContext.User))
            {
                return Results.Forbid();
            }

            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            await RideOccupancyService.LockVehicleAsync(db, id);
            var fahrzeug = await db.Fahrzeuge.FirstOrDefaultAsync(f => f.Id == id);
            if (fahrzeug == null)
            {
                return Results.NotFound("Fahrzeug wurde nicht gefunden.");
            }
            var previousInitiativeId = fahrzeug.InitiativeId;

            var authResult = await EnsureUserCanAccessVehicleAsync(httpContext.User, id, userId, db, fahrzeug);
            if (authResult != null)
            {
                return authResult;
            }

            var userResult = await LoadUserWithInitiativeAsync(httpContext.User, userId, db);
            if (userResult.Error != null)
            {
                return userResult.Error;
            }

            if (!AuthUtils.IsAdmin(httpContext.User) && request.InitiativeId != userResult.User!.InitiativeId)
            {
                return Results.Forbid();
            }

            if (DataVersion.RefuseOutdated(request.Version, DataVersion.Of(fahrzeug), "Dieses Fahrzeug wurde inzwischen geändert.") is { } outdated)
            {
                return outdated;
            }

            var validationError = ValidateFahrzeugRequest(
                request.Kennzeichen,
                request.Bezeichnung,
                request.Kapazitaet,
                request.Kilometerstand,
                request.Betriebsaufnahme,
                request.InitiativeId,
                request.Bemerkung,
                request.Status,
                fahrzeug
            );

            if (validationError != null)
            {
                return validationError;
            }

            var initiativeExists = await db.Initiativen.AnyAsync(i => i.Id == request.InitiativeId);
            if (!initiativeExists)
            {
                return Results.BadRequest("Initiative ist ungültig.");
            }

            if (request.InitiativeId != fahrzeug.InitiativeId
                && (await FahrtenEndpoints.RefuseMoveAsync(db, settings, "Das Fahrzeug", fahrzeug.InitiativeId, ride => ride.FahrzeugId == id)
                    ?? await FahrtenEndpoints.RefuseMoveWithOpenRequestsAsync(db, fahrzeug.InitiativeId, id)) is { } refusal)
            {
                return refusal;
            }

            if (request.Kapazitaet < fahrzeug.Kapazitaet)
            {
                var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
                var occupancyError = await ValidateCapacityReductionAsync(db, fahrzeug, request.Kapazitaet, defaultDuration);
                if (occupancyError is not null)
                    return Results.BadRequest(occupancyError);
            }

            fahrzeug.Kennzeichen = request.Kennzeichen.Trim();
            fahrzeug.Bezeichnung = request.Bezeichnung.Trim();
            fahrzeug.Kapazitaet = request.Kapazitaet;
            fahrzeug.Kilometerstand = request.Kilometerstand;
            fahrzeug.Betriebsaufnahme = request.Betriebsaufnahme;
            fahrzeug.Bemerkung = string.IsNullOrWhiteSpace(request.Bemerkung)
                ? null
                : request.Bemerkung.Trim();
            fahrzeug.Status = string.IsNullOrWhiteSpace(request.Status)
                ? "Einsatzbereit"
                : request.Status.Trim();
            fahrzeug.InitiativeId = request.InitiativeId;

            if (previousInitiativeId != fahrzeug.InitiativeId)
            {
                // Maintenance, damages and the times it is blocked belong to the vehicle and move with it.
                foreach (var wartung in await db.Wartungen.Where(w => w.FahrzeugId == id).ToListAsync())
                    wartung.InitiativeId = fahrzeug.InitiativeId;
                foreach (var schaden in await db.Schaeden.Where(s => s.FahrzeugId == id).ToListAsync())
                    schaden.InitiativeId = fahrzeug.InitiativeId;
                foreach (var sperrzeit in await db.Sperrzeiten.Where(s => s.FahrzeugId == id).ToListAsync())
                    sperrzeit.InitiativeId = fahrzeug.InitiativeId;
            }

            if (audit.ChangedFields(fahrzeug) is { Length: > 0 } changes)
            {
                audit.Add("Updated", "Vehicle", "Success", AuthUtils.GetUserId(httpContext.User), fahrzeug.Id.ToString(), fahrzeug.InitiativeId, new { label = fahrzeug.Bezeichnung, changes });
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            var initiativeName = await db.Initiativen
                .Where(i => i.Id == fahrzeug.InitiativeId)
                .Select(i => i.Name)
                .FirstOrDefaultAsync();

            var today = RideTimes.LocalNow().Date;
            var letzteWartung = await db.Wartungen
                .Where(w => w.FahrzeugId == fahrzeug.Id && w.LetzterTermin <= today)
                .OrderByDescending(w => w.LetzterTermin)
                .Select(w => (DateTime?)w.LetzterTermin)
                .FirstOrDefaultAsync();

            var nextMaintenance = await NextMaintenanceAsync(db.Wartungen.Where(w => w.FahrzeugId == fahrzeug.Id), today);

            var offeneSchaeden = await db.Schaeden
                .Where(s => s.FahrzeugId == fahrzeug.Id && s.Status == "Offen")
                .CountAsync();

            return Results.Ok(new FahrzeugDto(
                fahrzeug.Id,
                fahrzeug.Kennzeichen,
                fahrzeug.Bezeichnung,
                fahrzeug.Kapazitaet,
                fahrzeug.Kilometerstand,
                fahrzeug.Betriebsaufnahme,
                fahrzeug.Bemerkung,
                fahrzeug.Status,
                fahrzeug.Aktiv,
                fahrzeug.InitiativeId,
                initiativeName,
                letzteWartung,
                nextMaintenance.TryGetValue(fahrzeug.Id, out var next) ? next : null,
                offeneSchaeden,
                DataVersion.Of(fahrzeug)
            ));
        })
        .Accepts<UpdateFahrzeugRequest>("application/json")
        .Produces<FahrzeugDto>(StatusCodes.Status200OK)
        .RequireAuthorization();

        app.MapDelete("/api/v1/vehicles/{id:int}", async (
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

            var fahrzeug = await db.Fahrzeuge.FirstOrDefaultAsync(f => f.Id == id);
            if (fahrzeug == null)
            {
                return Results.NotFound("Fahrzeug wurde nicht gefunden.");
            }
            var auditVehicle = new { fahrzeug.Bezeichnung, fahrzeug.Kennzeichen, fahrzeug.InitiativeId };

            var authResult = await EnsureUserCanAccessVehicleAsync(httpContext.User, id, userId, db, fahrzeug);
            if (authResult != null)
            {
                return authResult;
            }

            // The rides stay without a vehicle, which is a change of them like any other.
            await FahrtenEndpoints.LockRidesAsync(db, ride => ride.FahrzeugId == id, () => RideOccupancyService.LockVehicleAsync(db, id));
            if (!await db.Fahrzeuge.AnyAsync(f => f.Id == id))
            {
                return Results.NotFound("Fahrzeug wurde nicht gefunden.");
            }

            var changed = await FahrtenEndpoints.ChangeRidesAsync(db, audit, "VehicleRemoved", AuthUtils.GetUserId(httpContext.User), ride => ride.FahrzeugId == id,
                new FahrtenEndpoints.RideChange("Fahrzeug", Alt: FahrtenEndpoints.VehicleName(fahrzeug)), ride => ride.FahrzeugId = null);

            db.Fahrzeuge.Remove(fahrzeug);
            await db.SaveChangesAsync();
            await audit.WriteAsync("Deleted", "Vehicle", "Success", AuthUtils.GetUserId(httpContext.User), id.ToString(), auditVehicle.InitiativeId, new { label = auditVehicle.Bezeichnung, licensePlate = auditVehicle.Kennzeichen });
            await db.Database.CommitTransactionAsync();

            await FahrtenEndpoints.TellAboutAsync(httpContext, changed);
            return Results.NoContent();
        })
        .RequireAuthorization();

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

        return app;
    }

    /// <summary>
    /// Waits for whoever is changing or deleting the vehicle or one of its entries at this moment. What is read after
    /// that stays as it is, so nothing is saved for a vehicle that is gone or for the initiative it came from.
    /// </summary>
    private static async Task<IDbContextTransaction> LockVehicleAsync(AppDbContext db, int vehicleId)
    {
        var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        await RideOccupancyService.LockVehicleAsync(db, vehicleId);
        return transaction;
    }

    private static async Task<(Fahrzeug? Fahrzeug, IResult? Error)> LoadAuthorizedVehicleAsync(
        ClaimsPrincipal principal,
        int fahrzeugId,
        int? userId,
        AppDbContext db
    )
    {
        var fahrzeug = await db.Fahrzeuge.FirstOrDefaultAsync(f => f.Id == fahrzeugId);
        if (fahrzeug == null)
        {
            return (null, Results.NotFound("Fahrzeug wurde nicht gefunden."));
        }

        var authResult = await EnsureUserCanAccessVehicleAsync(principal, fahrzeugId, userId, db, fahrzeug);
        if (authResult != null)
        {
            return (null, authResult);
        }

        return (fahrzeug, null);
    }

    private static async Task<IResult?> EnsureUserCanAccessVehicleAsync(
        ClaimsPrincipal principal,
        int fahrzeugId,
        int? userId,
        AppDbContext db,
        Fahrzeug? fahrzeug = null
    )
    {
        if (AuthUtils.IsAdmin(principal))
        {
            return null;
        }

        var userResult = await LoadUserWithInitiativeAsync(principal, userId, db);
        if (userResult.Error != null)
        {
            return userResult.Error;
        }

        var resolvedFahrzeug = fahrzeug ?? await db.Fahrzeuge.FirstOrDefaultAsync(f => f.Id == fahrzeugId);
        if (resolvedFahrzeug == null)
        {
            return Results.NotFound("Fahrzeug wurde nicht gefunden.");
        }

        if (resolvedFahrzeug.InitiativeId != userResult.User!.InitiativeId)
        {
            return Results.Forbid();
        }

        return null;
    }

    private static async Task<(Benutzer? User, IResult? Error)> LoadUserWithInitiativeAsync(
        ClaimsPrincipal principal,
        int? userId,
        AppDbContext db
    )
    {
        var tokenUserId = AuthUtils.GetUserId(principal);
        if (!tokenUserId.HasValue)
        {
            return (null, Results.Forbid());
        }

        if (!AuthUtils.IsAdmin(principal))
        {
            if (userId.HasValue && userId.Value != tokenUserId.Value)
            {
                return (null, Results.Forbid());
            }

            userId = tokenUserId.Value;
        }
        else
        {
            userId ??= tokenUserId.Value;
        }

        var user = await db.Benutzer
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId.Value);

        if (user == null)
        {
            return (null, Results.NotFound("Benutzer wurde nicht gefunden."));
        }

        if (AuthUtils.IsAdmin(principal))
        {
            return (user, null);
        }

        if (user.InitiativeId <= 0)
        {
            return (null, Results.BadRequest("Benutzer hat keine gültige Initiative."));
        }

        var initiativeExists = await db.Initiativen.AnyAsync(i => i.Id == user.InitiativeId);
        if (!initiativeExists)
        {
            return (null, Results.BadRequest("Benutzer hat keine gültige Initiative."));
        }

        return (user, null);
    }

    private static IResult? ValidateFahrzeugRequest(
        string kennzeichen,
        string bezeichnung,
        byte kapazitaet,
        int kilometerstand,
        DateTime betriebsaufnahme,
        int initiativeId,
        string? bemerkung,
        string? status,
        Fahrzeug? stored = null
    )
    {
        if (string.IsNullOrWhiteSpace(kennzeichen))
        {
            return Results.BadRequest("Kennzeichen ist erforderlich.");
        }

        if (string.IsNullOrWhiteSpace(bezeichnung))
        {
            return Results.BadRequest("Bezeichnung ist erforderlich.");
        }

        if (kapazitaet < 1 || kapazitaet > 8)
        {
            return Results.BadRequest("Kapazität muss zwischen 1 und 8 liegen.");
        }

        if (kilometerstand < 0)
        {
            return Results.BadRequest("Kilometerstand darf nicht negativ sein.");
        }

        if (betriebsaufnahme == default)
        {
            return Results.BadRequest("Betriebsaufnahme ist erforderlich.");
        }

        if (initiativeId <= 0)
        {
            return Results.BadRequest("Initiative ist erforderlich.");
        }

        return Refuse(InputRules.RejectLength("Kennzeichen", kennzeichen, InputRules.TextLength, stored?.Kennzeichen)
            ?? InputRules.RejectLength("Bezeichnung", bezeichnung, InputRules.TextLength, stored?.Bezeichnung)
            ?? InputRules.RejectLength("Status", status, InputRules.TextLength, stored?.Status)
            ?? InputRules.RejectLength("Bemerkungen", bemerkung, InputRules.RemarkLength, stored?.Bemerkung)
            ?? InputRules.RejectDate("Betriebsaufnahme", betriebsaufnahme, stored?.Betriebsaufnahme, InputRules.FirstYearOfVehicle));
    }

    private static IResult? Refuse(string? error) => error is null ? null : Results.BadRequest(error);

    private static async Task<string?> ValidateCapacityReductionAsync(
        AppDbContext db,
        Fahrzeug vehicle,
        int newCapacity,
        int defaultDurationMinutes)
    {
        // Ride times in the database are local clock times from the planning form.
        var localNow = RideTimes.LocalNow();
        // A ride without an end can last until the day after its date, see RideTimeValidationService.
        var earliestOpenStart = localNow.Date.AddDays(-3);
        var rides = await db.Fahrten.AsNoTracking()
            .Where(ride => ride.FahrzeugId == vehicle.Id && ride.InitiativeId == vehicle.InitiativeId
                && ride.Fahrttyp != "Vermietung" && ride.Fahrttyp != "rental"
                && ride.Status != "Storniert" && ride.Status != "Cancelled" && ride.Status != "Canceled"
                && ride.Status != "Gelöscht" && ride.Status != "Deleted"
                && ride.Status != "Abgeschlossen" && ride.Status != "Completed"
                && ride.Status != "Gespeichert" && ride.Status != "Saved"
                && ride.Status != "Entwurf" && ride.Status != "Draft"
                && ((ride.Endzeit != null && ride.Endzeit > localNow)
                    || (ride.Endzeit == null && ride.Startzeit >= earliestOpenStart)))
            .Include(ride => ride.Teilnehmer)
                .ThenInclude(participant => participant.Teilstrecken)
            .ToListAsync();

        return rides.Any(ride =>
            RideTimes.PlannedEnd(ride, ride.Teilnehmer.SelectMany(participant => participant.Teilstrecken), defaultDurationMinutes) > localNow
            && RideOccupancyService.ForRide(ride, newCapacity, defaultDurationMinutes)?.MaximaleBelegung > newCapacity)
            ? $"Die Kapazität kann nicht auf {newCapacity} Fahrgastplätze gesenkt werden. Eine laufende oder geplante Fahrt benötigt mehr Plätze."
            : null;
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
