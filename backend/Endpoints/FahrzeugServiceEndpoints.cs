using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace BuergerbusAPI.Endpoints;

public static partial class FahrzeugServiceEndpoints
{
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
            AuditService audit,
            SystemSettingsService settings,
            bool? confirmPlannedRides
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

            if (await FahrtenEndpoints.AskAboutPlannedRidesAsync(db, settings, "Das Fahrzeug", "Dort ist danach kein Fahrzeug mehr eingetragen.",
                ride => ride.FahrzeugId == id, confirmPlannedRides == true) is { } question)
            {
                return question;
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

        MapMaintenanceEndpoints(app);
        MapDamageEndpoints(app);

        return app;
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
}
