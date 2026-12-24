using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Data;
/// <summary>
/// Enthält API-Endpunkte zum Abrufen und Aktualisieren
/// von Initiativen und Benutzer-Initiativen.
/// </summary>
namespace BuergerbusAPI.Endpoints;

public static class InitiativeEndpoints
{
    public static IEndpointRouteBuilder MapInitiativeEndpoints(this IEndpointRouteBuilder app)
    {
        static bool IsDisponentWithoutAdmin(HttpContext httpContext)
            => !AuthUtils.IsAdmin(httpContext.User) && AuthUtils.IsDisponent(httpContext.User);

        static async Task<IResult> GetInitiativenDetails(AppDbContext db)
        {
            var initiatives = await db.Initiativen
                .AsNoTracking()
                .OrderBy(i => i.Id)
                .Select(i => new InitiativeDetailsDto(
                    i.Id,
                    i.Name,
                    i.Beschreibung,
                    i.AngelegtAm,
                    i.GeaendertAm
                ))
                .ToListAsync();

            return Results.Ok(initiatives);
        }

        static async Task<IResult> CreateInitiative(CreateInitiativeRequest request, HttpContext httpContext, AppDbContext db, AuditService audit)
        {
            var name = (request.Name ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                return Results.BadRequest("Name ist erforderlich.");
            }

            var nameExists = await db.Initiativen.AnyAsync(i => i.Name.ToLower() == name.ToLower());
            if (nameExists)
            {
                return Results.BadRequest("Eine Initiative mit diesem Namen existiert bereits.");
            }

            var beschreibung = string.IsNullOrWhiteSpace(request.Beschreibung)
                ? null
                : request.Beschreibung!.Trim();

            var entity = new Initiativen
            {
                Name = name,
                Beschreibung = beschreibung,
                AngelegtAm = DateTime.UtcNow,
                GeaendertAm = null,
            };

            await using var transaction = await db.Database.BeginTransactionAsync();
            db.Initiativen.Add(entity);
            await db.SaveChangesAsync();
            await audit.WriteAsync("Created", "Initiative", "Success", AuthUtils.GetUserId(httpContext.User), entity.Id.ToString(), entity.Id, new { name = entity.Name });
            await transaction.CommitAsync();

            var dto = new InitiativeDetailsDto(
                entity.Id,
                entity.Name,
                entity.Beschreibung,
                entity.AngelegtAm,
                entity.GeaendertAm
            );

            return Results.Created($"/api/v1/admin/initiatives/{entity.Id}", dto);
        }

        static async Task<IResult> UpdateInitiative(int id, UpdateInitiativeDetailsRequest request, HttpContext httpContext, AppDbContext db, AuditService audit)
        {
            // The entry in the log needs both. In this order neither two admins who save the same initiative wait for each
            // other nor somebody who is just changing this account.
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {AuthUtils.GetUserId(httpContext.User)} LOCK IN SHARE MODE");
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM Initiativen WHERE Id = {id} FOR UPDATE");
            var entity = await db.Initiativen.FirstOrDefaultAsync(i => i.Id == id);
            if (entity is null)
            {
                return Results.NotFound("Initiative wurde nicht gefunden.");
            }

            var name = (request.Name ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                return Results.BadRequest("Name ist erforderlich.");
            }

            var nameExists = await db.Initiativen.AnyAsync(i => i.Id != id && i.Name.ToLower() == name.ToLower());
            if (nameExists)
            {
                return Results.BadRequest("Eine Initiative mit diesem Namen existiert bereits.");
            }

            var beschreibung = string.IsNullOrWhiteSpace(request.Beschreibung)
                ? null
                : request.Beschreibung!.Trim();

            entity.Name = name;
            entity.Beschreibung = beschreibung;
            entity.GeaendertAm = DateTime.UtcNow;

            if (audit.ChangedFields(entity) is { Length: > 0 } changes)
            {
                audit.Add("Updated", "Initiative", "Success", AuthUtils.GetUserId(httpContext.User), entity.Id.ToString(), entity.Id, new { name = entity.Name, changes });
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Results.Ok(new InitiativeDetailsDto(
                entity.Id,
                entity.Name,
                entity.Beschreibung,
                entity.AngelegtAm,
                entity.GeaendertAm
            ));
        }

        static async Task<IResult> DeleteInitiative(int id, HttpContext httpContext, AppDbContext db, InitiativeDeletionService initiativeDeletionService)
        {
            var initiative = await db.Initiativen.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id);
            if (initiative is null)
            {
                return Results.NotFound("Initiative wurde nicht gefunden.");
            }
            var (ok, error) = await initiativeDeletionService.DeleteAsync(id, AuthUtils.GetUserId(httpContext.User));
            if (!ok)
            {
                return error is null ? Results.NotFound("Initiative wurde nicht gefunden.") : Results.Conflict(error);
            }

            return Results.NoContent();
        }

        static async Task<IResult> GetDeletePreview(int id, InitiativeDeletionService initiativeDeletionService)
        {
            var preview = await initiativeDeletionService.GetDeletePreviewAsync(id);
            if (preview is null)
            {
                return Results.NotFound("Initiative wurde nicht gefunden.");
            }

            return Results.Ok(preview);
        }

        app.MapGet("/api/v1/admin/initiatives", GetInitiativenDetails).RequireAuthorization("AdminOnly");
        app.MapPost("/api/v1/admin/initiatives", CreateInitiative).RequireAuthorization("AdminOnly");
        app.MapGet("/api/v1/admin/initiatives/{id:int}/delete-preview", GetDeletePreview).RequireAuthorization("AdminOnly");
        app.MapPut("/api/v1/admin/initiatives/{id:int}", UpdateInitiative).RequireAuthorization("AdminOnly");
        app.MapDelete("/api/v1/admin/initiatives/{id:int}", DeleteInitiative).RequireAuthorization("AdminOnly");

        // What an initiative decides for itself. The central filter hides every other initiative from all but admins.
        app.MapGet("/api/v1/initiatives/{id:int}/settings", async (int id, HttpContext httpContext, AppDbContext db) =>
        {
            // Drivers read it as well: the calendar offers them only what they may do.
            if (!AuthUtils.CanManageRides(httpContext.User) && !AuthUtils.IsFahrer(httpContext.User))
            {
                return Results.Forbid();
            }

            var settings = await db.Initiativen
                .AsNoTracking()
                .Where(i => i.Id == id)
                .Select(i => new InitiativeEinstellungenDto(i.FahrerDuerfenUebernehmen))
                .FirstOrDefaultAsync();
            return settings is null ? Results.NotFound("Initiative wurde nicht gefunden.") : Results.Ok(settings);
        })
        .RequireAuthorization();

        app.MapPut("/api/v1/initiatives/{id:int}/settings", async (
            int id, InitiativeEinstellungenDto request, HttpContext httpContext, AppDbContext db, AuditService audit) =>
        {
            if (!AuthUtils.CanManageRides(httpContext.User))
            {
                return Results.Forbid();
            }

            if (request.FahrerDuerfenUebernehmen is not bool driversMayTakeRides)
            {
                return Results.BadRequest("Bitte gib an, ob Fahrer offene Fahrten selbst übernehmen dürfen.");
            }

            // In the same order as when an admin saves the initiative, see UpdateInitiative.
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {AuthUtils.GetUserId(httpContext.User)} LOCK IN SHARE MODE");
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM Initiativen WHERE Id = {id} FOR UPDATE");
            var initiative = await db.Initiativen.FirstOrDefaultAsync(i => i.Id == id);
            if (initiative is null)
            {
                return Results.NotFound("Initiative wurde nicht gefunden.");
            }

            initiative.FahrerDuerfenUebernehmen = driversMayTakeRides;
            if (audit.ChangedFields(initiative) is { Length: > 0 } changes)
            {
                initiative.GeaendertAm = DateTime.UtcNow;
                audit.Add("Updated", "Initiative", "Success", AuthUtils.GetUserId(httpContext.User), initiative.Id.ToString(), initiative.Id, new { name = initiative.Name, changes, driversMayTakeRides });
                await db.SaveChangesAsync();
            }

            await transaction.CommitAsync();
            return Results.Ok(new InitiativeEinstellungenDto(initiative.FahrerDuerfenUebernehmen));
        })
        .RequireAuthorization();

        app.MapGet("/api/v1/users/{id:int}/initiative", async (int id, HttpContext httpContext, AppDbContext db) =>
        {
            var principal = httpContext.User;
            var isAdmin = AuthUtils.IsAdmin(principal);
            var isDisponent = IsDisponentWithoutAdmin(httpContext);
            var requesterInitiativeId = AuthUtils.GetInitiativeId(principal);

            if (!isAdmin && !isDisponent)
            {
                return Results.Forbid();
            }

            var user = await db.Benutzer
                .Include(u => u.Initiative)
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == id);

            if (user is null)
            {
                return Results.NotFound("Benutzer wurde nicht gefunden.");
            }

            if (isDisponent && (!requesterInitiativeId.HasValue || user.InitiativeId != requesterInitiativeId.Value))
            {
                return Results.Forbid();
            }

            if (user.Initiative == null)
            {
                return Results.Ok(null);
            }

            return Results.Ok(new InitiativeDto(user.Initiative.Id, user.Initiative.Name));
        })
        .RequireAuthorization();

        app.MapPut("/api/v1/users/{id:int}/initiative", async (
            int id,
            UpdateInitiativeRequest request,
            HttpContext httpContext,
            AppDbContext db,
            AuditService audit,
            SystemSettingsService settings
        ) =>
        {
            var principal = httpContext.User;
            var isAdmin = AuthUtils.IsAdmin(principal);
            var isDisponent = IsDisponentWithoutAdmin(httpContext);
            var requesterInitiativeId = AuthUtils.GetInitiativeId(principal);

            if (!isAdmin && !isDisponent)
            {
                return Results.Forbid();
            }

            // Waits for a ride that is being planned with this driver, see RideOccupancyService.LockDriverAsync.
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            await UserEndpoints.LockAccountRulesAsync(db);
            if (!await UserEndpoints.IsStillLoggedInAsync(db, principal))
            {
                return Results.Unauthorized();
            }

            await db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {id} FOR UPDATE");
            var user = await db.Benutzer.FirstOrDefaultAsync(u => u.Id == id);
            if (user is null)
            {
                return Results.NotFound("Benutzer wurde nicht gefunden.");
            }

            if (isDisponent)
            {
                if (!requesterInitiativeId.HasValue || user.InitiativeId != requesterInitiativeId.Value)
                {
                    return Results.Forbid();
                }

                if (request.InitiativeId != requesterInitiativeId.Value)
                {
                    return Results.Forbid();
                }
            }

            var initiative = await db.Initiativen.FirstOrDefaultAsync(i => i.Id == request.InitiativeId);
            if (initiative is null)
            {
                return Results.NotFound("Initiative wurde nicht gefunden.");
            }

            if (initiative.Id != user.InitiativeId
                && await FahrtenEndpoints.RefuseMoveAsync(db, settings, "Diese Person", user.InitiativeId, ride => ride.Fahrer!.BenutzerId == id) is { } refusal)
            {
                return refusal;
            }

            var previousInitiativeId = user.InitiativeId;
            user.InitiativeId = initiative.Id;
            // An open login still names the former initiative and would keep access to its data.
            // Admins may go on after moving themselves, because they work across all initiatives.
            if (previousInitiativeId != initiative.Id && id != AuthUtils.GetUserId(principal))
            {
                user.AuthVersion++;
            }

            // Absences and duty times belong to the driver and move with the account.
            foreach (var absence in await db.Abwesenheiten.Where(item => item.Fahrer!.BenutzerId == id).ToListAsync())
            {
                absence.InitiativeId = initiative.Id;
            }

            foreach (var time in await db.Dienstzeiten.Where(item => item.Fahrer!.BenutzerId == id).ToListAsync())
            {
                time.InitiativeId = initiative.Id;
            }

            if (previousInitiativeId != initiative.Id)
            {
                audit.Add("InitiativeAssigned", "User", "Success", AuthUtils.GetUserId(httpContext.User), user.Id.ToString(), initiative.Id, new { username = user.Nutzername, previousInitiativeId, initiativeId = initiative.Id, initiativeName = initiative.Name });
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Results.Ok(new InitiativeDto(initiative.Id, initiative.Name));
        })
        .RequireAuthorization();

        app.MapGet("/api/v1/initiatives/options", async (HttpContext httpContext, AppDbContext db) =>
        {
            var principal = httpContext.User;
            var isAdmin = AuthUtils.IsAdmin(principal);
            var isDisponent = IsDisponentWithoutAdmin(httpContext);
            var requesterInitiativeId = AuthUtils.GetInitiativeId(principal);

            if (!isAdmin && !isDisponent)
            {
                return Results.Forbid();
            }

            if (isDisponent && !requesterInitiativeId.HasValue)
            {
                return Results.Forbid();
            }

            var initiativesQuery = db.Initiativen.AsNoTracking();

            if (isDisponent)
            {
                initiativesQuery = initiativesQuery.Where(i => i.Id == requesterInitiativeId!.Value);
            }

            var initiatives = await initiativesQuery
                .AsNoTracking()
                .OrderBy(i => i.Name)
                .Select(i => new InitiativeDto(i.Id, i.Name))
                .ToListAsync();

            return Results.Ok(initiatives);
        })
        .RequireAuthorization();

        return app;
    }
}
