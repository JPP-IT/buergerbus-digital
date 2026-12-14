using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Mappers;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Endpoints;

public static partial class UserEndpoints
{
    private static void MapUserReadEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/users/me", async (
            HttpContext httpContext,
            int? userId,
            string? email,
            AppDbContext db
        ) =>
        {
            var principal = httpContext.User;
            var isAdmin = AuthUtils.IsAdmin(principal);
            var tokenUserId = AuthUtils.GetUserId(principal);

            if (!isAdmin)
            {
                if (!tokenUserId.HasValue)
                {
                    return Results.Forbid();
                }

                if (userId.HasValue && userId.Value != tokenUserId.Value)
                {
                    return Results.Forbid();
                }

                // Non-admins can only load their own profile.
                userId = tokenUserId.Value;
                email = null;
            }
            else
            {
                if (userId is null && string.IsNullOrWhiteSpace(email))
                {
                    // For admins, default to own profile if nothing was provided.
                    userId = tokenUserId;
                }

                if (userId is null && string.IsNullOrWhiteSpace(email))
                {
                    return Results.BadRequest("userId oder email ist erforderlich.");
                }
            }

            var normalizedEmail = email?.Trim().ToLowerInvariant();

            var user = await db.Benutzer
                .Include(u => u.Initiative)
                .Include(u => u.BenutzerRollen)
                    .ThenInclude(br => br.Rolle)
                .Include(u => u.Fahrer)
                .AsNoTracking()
                .FirstOrDefaultAsync(u =>
                    (userId.HasValue && u.Id == userId.Value)
                    || (!string.IsNullOrWhiteSpace(normalizedEmail) && u.Email.ToLower() == normalizedEmail));

            if (user is null)
            {
                return Results.NotFound("Benutzer wurde nicht gefunden.");
            }
            return Results.Ok(UserMapper.CreateUserProfile(user));
        })
        .RequireAuthorization();

// -----------------------------------------------------------------------------
// Paginierte Benutzerliste mit optionaler Suchfunktion
// -----------------------------------------------------------------------------
        app.MapGet("/api/v1/users", async (
            int page,
            int pageSize,
            string? search,
            int? initiativeId,
            HttpContext httpContext,
            AppDbContext db
        ) =>
        {
            var principal = httpContext.User;
            var isAdmin = AuthUtils.IsAdmin(principal);
            var isDisponent = IsDisponentWithoutAdmin(principal);
            var requesterInitiativeId = AuthUtils.GetInitiativeId(principal);

            if (!AuthUtils.CanManageUsers(principal))
            {
                return Results.Forbid();
            }

            if (isDisponent && !requesterInitiativeId.HasValue)
            {
                return Results.Forbid();
            }

            page = Math.Max(1, page == 0 ? 1 : page);
            pageSize = Math.Clamp(pageSize == 0 ? 25 : pageSize, 1, 100);

            var query = db.Benutzer.AsNoTracking();

            if (!isAdmin && initiativeId.HasValue && initiativeId.Value != requesterInitiativeId!.Value)
            {
                return Results.Forbid();
            }

            if (isDisponent)
            {
                query = query.Where(b => b.InitiativeId == requesterInitiativeId!.Value);
            }
            else if (initiativeId.HasValue)
            {
                // Admin is the explicitly global initiative-management role; the
                // selected initiative still constrains this database query.
                query = query.Where(b => b.InitiativeId == initiativeId.Value);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLowerInvariant();
                query = query.Where(b =>
                    b.Nutzername.ToLower().Contains(term)
                    || b.Email.ToLower().Contains(term));
            }

            var totalItems = await query.CountAsync();

            var users = await query
                .OrderBy(b => b.Nutzername)
                .ThenBy(b => b.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Include(u => u.Initiative)
                .Include(u => u.BenutzerRollen)
                    .ThenInclude(br => br.Rolle)
                .Include(u => u.Fahrer)
                .ToListAsync();

            var items = users.Select(u =>
            {
                var roles = u.BenutzerRollen
                    .Select(br => br.Rolle?.Rollenname)
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Select(name => name!.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                return new UserSummaryDto(
                    u.Id,
                    u.Nutzername,
                    u.Email,
                    u.Initiative == null ? null : new InitiativeDto(u.Initiative.Id, u.Initiative.Name),
                    roles,
                    RolePriorityResolver.ResolveHighestRole(roles),
                    u.Fahrer == null ? null : u.Fahrer.Id,
                    u.Fahrer == null || u.Fahrer.Aktiv,
                    UserMapper.GetAccountStatus(u)
                );
            }).ToList();

            var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

            return Results.Ok(new
            {
                items,
                page,
                pageSize,
                totalItems,
                totalPages,
            });
        })
        .RequireAuthorization();

// -----------------------------------------------------------------------------
// Einzelnen Benutzer anhand der ID laden
// -----------------------------------------------------------------------------
        #if false // Superseded by the canonical profile endpoint below.
        app.MapGet("/api/v1/users/{id:int}/summary", async (
            int id,
            HttpContext httpContext,
            AppDbContext db
        ) =>
        {
            var principal = httpContext.User;
            var tokenUserId = AuthUtils.GetUserId(principal);
            if (!AuthUtils.IsAdmin(principal))
            {
                if (!tokenUserId.HasValue || tokenUserId.Value != id)
                {
                    return Results.Forbid();
                }
            }

            var user = await db.Benutzer
                .Include(u => u.Initiative)
                .Include(u => u.BenutzerRollen)
                    .ThenInclude(br => br.Rolle)
                .Include(u => u.Fahrer)
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == id);

            if (user is null)
            {
                return Results.NotFound("Benutzer wurde nicht gefunden.");
            }

            return Results.Ok(UserMapper.CreateUserProfile(user));
        })
        .RequireAuthorization();

// -----------------------------------------------------------------------------
// Vollständiges Benutzerprofil inklusive Rollen, Initiative und Fahrer laden
// -----------------------------------------------------------------------------
        #endif
        app.MapGet("/api/v1/users/{id:int}", async (
            int id,
            HttpContext httpContext,
            AppDbContext db
        ) =>
        {
            var principal = httpContext.User;
            var tokenUserId = AuthUtils.GetUserId(principal);
            var isAdmin = AuthUtils.IsAdmin(principal);
            var isDisponent = AuthUtils.IsDisponent(principal);
            var currentInitiativeId = AuthUtils.GetInitiativeId(principal);

            // Before the query, so that the answer does not tell which accounts exist.
            if (!AuthUtils.CanManageUsers(principal) && tokenUserId != id)
            {
                return Results.Forbid();
            }

            var user = await db.Benutzer
                .Include(u => u.Initiative)
                .Include(u => u.BenutzerRollen)
                    .ThenInclude(br => br.Rolle)
                .Include(u => u.Fahrer)
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == id);

            if (user is null)
            {
                return Results.NotFound("Benutzer wurde nicht gefunden.");
            }

            if (!isAdmin)
            {
                var isOwnProfile = tokenUserId.HasValue && tokenUserId.Value == id;
                var isSameInitiativeDisponent = isDisponent
                    && currentInitiativeId.HasValue
                    && user.InitiativeId == currentInitiativeId.Value;

                if (!isOwnProfile && !isSameInitiativeDisponent)
                {
                    return Results.Forbid();
                }
            }

            return Results.Ok(UserMapper.CreateUserProfile(user));
        })
        .RequireAuthorization();
    }
}
