using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Endpoints;

public static partial class UserEndpoints
{
    private static void MapUserRoleEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/users/{id:int}/roles", async (int id, AppDbContext db) =>
        {
            var user = await db.Benutzer
                .Include(u => u.BenutzerRollen)
                    .ThenInclude(br => br.Rolle)
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == id);

            if (user is null)
            {
                return Results.NotFound("Benutzer wurde nicht gefunden.");
            }

            var roles = user.BenutzerRollen
                .Where(br => br.Rolle is not null)
                .Select(br => br.Rolle!.Rollenname)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct()
                .ToList();

            return Results.Ok(new UserRolesDto(
                id,
                roles,
                RolePriorityResolver.ResolveHighestRole(roles)));
        })
        .RequireAuthorization("AdminOnly");

// -----------------------------------------------------------------------------
// Rollen eines Benutzers aktualisieren
// - Neue Rollen automatisch anlegen
// - Nicht mehr vorhandene Rollen entfernen
// - Fahrer-Datensatz automatisch aktivieren/deaktivieren
// -----------------------------------------------------------------------------
        app.MapPut("/api/v1/users/{id:int}/roles", async (
            int id,
            UpdateRolesRequest request,
            HttpContext httpContext,
            AppDbContext db,
            JwtService jwtService,
            RefreshSessionService refreshSessions,
            AuditService audit
        ) =>
        {
            var principal = httpContext.User;
            var isDisponent = IsDisponentWithoutAdmin(principal);
            var requesterInitiativeId = AuthUtils.GetInitiativeId(principal);

            if (!AuthUtils.CanManageUsers(principal))
            {
                return Results.Forbid();
            }

            await using var transaction = await db.Database.BeginTransactionAsync();
            await LockAccountRulesAsync(db);
            if (!await IsStillLoggedInAsync(db, principal))
            {
                return Results.Unauthorized();
            }

            // Benutzer inklusive aktueller Rollen und optionalem Fahrer-Datensatz laden
            var user = await db.Benutzer
                .Include(u => u.BenutzerRollen)
                .ThenInclude(br => br.Rolle)
                .Include(u => u.Fahrer)
                .FirstOrDefaultAsync(u => u.Id == id);

            if (user is null)
            {
                return Results.NotFound("Benutzer wurde nicht gefunden.");
            }

            // Prüfen, ob überhaupt eine Rollenliste übergeben wurde
            if (request.Roles == null)
            {
                return Results.BadRequest("Rollenliste fehlt.");
            }

            // Rollen bereinigen: Leerzeichen entfernen, leere Einträge ignorieren
            var requestedRoles = request.Roles
                .Select(role => role?.Trim())
                .Where(role => !string.IsNullOrWhiteSpace(role))
                .Select(AuthUtils.NormalizeRole)
                .ToList();

            if (requestedRoles.Any(role => role is null))
            {
                return Results.BadRequest("Unbekannte Rolle.");
            }

            // Rollen für Vergleiche normalisieren und Duplikate entfernen
            var normalizedRoles = requestedRoles
                .Select(role => role!.ToLowerInvariant())
                .Distinct()
                .ToList();
            var previousRoles = user.BenutzerRollen
                .Select(br => br.Rolle?.Rollenname?.ToLowerInvariant())
                .Where(role => !string.IsNullOrWhiteSpace(role))
                .Select(role => role!)
                .ToHashSet();
            var hadFahrerRole = user.BenutzerRollen.Any(br =>
                string.Equals(br.Rolle?.Rollenname, AuthUtils.FahrerRole, StringComparison.OrdinalIgnoreCase));

            if (isDisponent)
            {
                if (!requesterInitiativeId.HasValue || user.InitiativeId != requesterInitiativeId.Value)
                {
                    return Results.Forbid();
                }

                var userHasAdminRole = user.BenutzerRollen.Any(br =>
                    string.Equals(br.Rolle?.Rollenname, "Admin", StringComparison.OrdinalIgnoreCase));

                if (userHasAdminRole || normalizedRoles.Contains("admin"))
                {
                    return Results.Forbid();
                }
            }

            if (normalizedRoles.Count > 2)
            {
                return Results.BadRequest("Ein Benutzer kann maximal zwei Rollen haben.");
            }

            if (normalizedRoles.Count < 1)
            {
                return Results.BadRequest("Ein Benutzer muss mindestens eine Rolle haben.");
            }

            // Bereits vorhandene Rollen aus der Datenbank laden
            var rolesByName = await db.Rollen
                .Where(r => normalizedRoles.Contains(r.Rollenname.ToLower()))
                .ToDictionaryAsync(r => r.Rollenname.ToLower(), r => r);

            // Alle angeforderten Rollen müssen als erlaubte Rollen vorhanden sein
            foreach (var roleName in normalizedRoles)
            {
                if (!rolesByName.ContainsKey(roleName))
                {
                    return Results.BadRequest("Rolle ist ungültig.");
                }
            }

            var losesAdminRole = previousRoles.Contains("admin") && !normalizedRoles.Contains("admin");
            if (losesAdminRole && !await HasOtherAdminAsync(db, id))
            {
                return Results.BadRequest(LastAdminMessage);
            }

            // Rollen entfernen, die nicht mehr in der neuen Rollenliste enthalten sind
            user.BenutzerRollen.RemoveAll(br =>
                br.Rolle is null || !normalizedRoles.Contains(br.Rolle.Rollenname.ToLowerInvariant()));

            // Neue Rollen dem Benutzer zuweisen
            foreach (var roleName in normalizedRoles)
            {
                var role = rolesByName[roleName];
                if (user.BenutzerRollen.Any(br => br.RolleId == role.Id))
                {
                    continue;
                }

                user.BenutzerRollen.Add(new BenutzerRolle
                {
                    BenutzerId = user.Id,
                    RolleId = role.Id,
                    // Needed below for the active role, before the entry is saved.
                    Rolle = role,
                });
            }

            // Prüfen, ob Rolle "Fahrer" vorhanden ist
            var hasFahrerRole = normalizedRoles.Contains("fahrer");

            // Wenn die Rolle "Fahrer" neu vergeben wurde, Fahrer-Datensatz anlegen
            if (hasFahrerRole && user.Fahrer == null)
            {
                db.Fahrer.Add(new Fahrer
                {
                    BenutzerId = user.Id,
                    Aktiv = user.Aktiv,
                    AngelegtAm = DateTime.UtcNow
                });
            }

            if (hasFahrerRole && !hadFahrerRole && user.Fahrer != null)
            {
                user.Fahrer.Aktiv = user.Aktiv;
                user.Fahrer.GeaendertAm = DateTime.UtcNow;
            }

            // Wenn die Rolle "Fahrer" entfernt wurde, Fahrer-Datensatz deaktivieren
            var stopsDriving = !hasFahrerRole && user.Fahrer?.Aktiv == true;
            if (!hasFahrerRole && user.Fahrer != null)
            {
                user.Fahrer.Aktiv = false;
                user.Fahrer.GeaendertAm = DateTime.UtcNow;
            }

            var rolesChanged = !previousRoles.SetEquals(normalizedRoles);
            if (rolesChanged)
            {
                user.AuthVersion++;
            }

            user.AktiveRolle = RolePriorityResolver.ResolveHighestRole(
                user.BenutzerRollen.Select(br => br.Rolle?.Rollenname));
            // Rollenänderungen und Fahrerstatus dauerhaft speichern, nur zusammen mit dem Protokolleintrag
            await db.SaveChangesAsync();

            if (rolesChanged)
            {
                await audit.WriteAsync("RolesChanged", "User", "Success", AuthUtils.GetUserId(principal), user.Id.ToString(), user.InitiativeId, new { username = user.Nutzername, previousRoles = previousRoles.Order(), roles = normalizedRoles.Order(), driverRoleActive = hasFahrerRole });
            }

            await transaction.CommitAsync();

            string? refreshedToken = null;
            if (rolesChanged)
            {
                const string reason = "roles_changed";
                if (AuthUtils.GetUserId(principal) != user.Id || !Guid.TryParse(principal.FindFirst(JwtService.SessionClaim)?.Value, out var login))
                {
                    await refreshSessions.RevokeAllAsync(user.Id, reason);
                }
                // The own login goes on with the new roles, but no longer than before and not after a logout meanwhile.
                else if (await refreshSessions.ContinueAsync(user, login, reason) is { } renewed)
                {
                    refreshSessions.WriteCookie(httpContext.Response, renewed.Token, renewed.Session.ExpiresAtUtc);
                    refreshedToken = jwtService.CreateToken(user, renewed.Session);
                }
            }

            if (stopsDriving)
            {
                await FahrtenEndpoints.TellDriverIsBlockedAsync(httpContext, user.Fahrer!.Id);
            }

            return Results.Ok(new UserRolesDto(
                user.Id,
                user.BenutzerRollen
                    .Select(br => br.Rolle?.Rollenname)
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Select(name => name!)
                    .Distinct()
                    .ToList(),
                user.AktiveRolle,
                refreshedToken));
        })
            .RequireAuthorization();
    }
}
