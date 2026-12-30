using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Endpoints;

/// <summary>
/// Enthält API-Endpunkte für Fahrer-spezifische Daten.
/// </summary>
public static class FahrerEndpoints
{
    public static IEndpointRouteBuilder MapFahrerEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/drivers", async (
            HttpContext httpContext,
            AppDbContext db,
            int? initiativeId,
            bool? includeInactive
        ) =>
        {
            var principal = httpContext.User;
            var canManage = AuthUtils.CanManageRides(principal);
            if (!canManage && !AuthUtils.IsFahrer(principal))
            {
                return Results.Forbid();
            }

            var isAdmin = AuthUtils.IsAdmin(principal);
            var claimInitiativeId = AuthUtils.GetInitiativeId(principal);
            if (!isAdmin && !claimInitiativeId.HasValue)
            {
                return Results.Forbid();
            }

            // Admin is the documented global initiative-management role. All other
            // roles are limited to the initiative embedded in their signed token.
            if (!isAdmin && initiativeId.HasValue && initiativeId.Value != claimInitiativeId!.Value)
            {
                return Results.Forbid();
            }

            var targetInitiativeId = initiativeId ?? claimInitiativeId;
            if (!targetInitiativeId.HasValue)
            {
                return Results.BadRequest("Initiative ist erforderlich.");
            }

            // Names, phone numbers and remarks of the others are personal data, so drivers see only themselves.
            var onlyUserId = canManage ? null : AuthUtils.GetUserId(principal);

            // The disposition can also ask for those who do not drive at the moment or any more (F04). Without it the
            // list stays the one of the drivers who can be assigned.
            var active = ActiveDrivers(db);
            var withInactive = canManage && includeInactive == true;
            var fahrerList = await db.Fahrer
                .Include(f => f.Benutzer)
                .Include(f => f.Dienstzeiten)
                .AsNoTracking()
                .Where(f => (canManage || f.BenutzerId == onlyUserId)
                    && f.Benutzer!.InitiativeId == targetInitiativeId.Value)
                .Select(f => new { Driver = f, IsActive = active.Any(item => item.Id == f.Id) })
                .Where(item => withInactive || item.IsActive)
                .OrderBy(item => item.Driver.Id)
                .ToListAsync();

            return Results.Ok(fahrerList.Select(item => ToListItem(item.Driver, item.IsActive)).ToList());
        })
        .RequireAuthorization();

        // The disposition keeps the contact data and the remark of the drivers up to date (F04). Name, account, licence
        // and roles are not part of the request. The query filter limits it to the own initiative, except for admins.
        app.MapPut("/api/v1/drivers/{driverId:int}", async (
            int driverId, UpdateFahrerRequest request, HttpContext httpContext, AppDbContext db, AuditService audit) =>
        {
            var principal = httpContext.User;
            if (!AuthUtils.CanManageUsers(principal))
            {
                return Results.Forbid();
            }

            // The account before the entry in the log, which needs the initiative: in the same order as whoever saves the
            // settings of the initiative (F18). Otherwise the two can wait for each other.
            var accountId = await db.Fahrer.Where(f => f.Id == driverId).Select(f => f.BenutzerId).FirstOrDefaultAsync();
            await using var transaction = await AbwesenheitEndpoints.LockAsync(db, accountId);
            if (!await UserEndpoints.IsStillLoggedInAsync(db, principal))
            {
                return Results.Unauthorized();
            }

            var driver = await ActiveDrivers(db).FirstOrDefaultAsync(f => f.Id == driverId);
            if (driver is null)
            {
                return Results.NotFound("Fahrer wurde nicht gefunden.");
            }

            var user = driver.Benutzer!;
            if (DataVersion.RefuseOutdated(request.Version, DataVersion.Of(driver, user), "Diese Angaben wurden inzwischen geändert.") is { } outdated)
            {
                return outdated;
            }

            if (DriverProfileRules.Validate(request, driver) is { } error)
            {
                return Results.BadRequest(error);
            }

            user.Telefonnummer = DriverProfileRules.Clean(request.Telefonnummer);
            user.Strasse = DriverProfileRules.Clean(request.Strasse);
            user.Postleitzahl = DriverProfileRules.Clean(request.Postleitzahl);
            user.Ort = DriverProfileRules.Clean(request.Ort);

            // The own profile shows the remark of the account and writes it to both when saved. So a new remark goes to
            // both here as well, and an unchanged one leaves the account alone. One from before the person became a driver
            // is only in the account, and the dialog shows it, so it can be cleared too.
            var remark = DriverProfileRules.Clean(request.Bemerkung);
            if (remark != driver.Bemerkung || (driver.Bemerkung is null && remark != user.Bemerkung))
            {
                driver.Bemerkung = remark;
                driver.GeaendertAm = DateTime.UtcNow;
                user.Bemerkung = remark;
            }

            var changes = audit.ChangedFields(user, driver);
            if (changes.Length > 0)
            {
                user.GeaendertAm = DateTime.UtcNow;
                audit.Add("DriverUpdated", "Driver", "Success", AuthUtils.GetUserId(principal), user.Id.ToString(), user.InitiativeId,
                    new { username = user.Nutzername, changes });
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
            }

            return Results.Ok(ToListItem(driver, isActive: true));
        })
        .RequireAuthorization();

        return app;
    }

    // Who may be assigned to rides, see docs/driver-role-coupling.md.
    internal static IQueryable<Fahrer> ActiveDrivers(AppDbContext db)
        => db.Fahrer
            .Include(f => f.Benutzer)
            .Include(f => f.Dienstzeiten)
            .Where(f => f.Aktiv
                && f.Benutzer != null
                && f.Benutzer.Aktiv
                && f.Benutzer.BenutzerRollen.Any(br =>
                    br.Rolle != null
                    && br.Rolle.Rollenname == AuthUtils.FahrerRole));

    private static FahrerListItemDto ToListItem(Fahrer f, bool isActive)
    {
        var nameParts = new[] { f.Benutzer?.Vorname, f.Benutzer?.Nachname }
            .Where(part => !string.IsNullOrWhiteSpace(part))
            .Select(part => part!.Trim());

        var displayName = string.Join(" ", nameParts);
        if (string.IsNullOrWhiteSpace(displayName))
        {
            displayName = f.Benutzer?.Nutzername
                ?? f.Benutzer?.Email
                ?? "(Unbekannt)";
        }

        return new FahrerListItemDto(
            f.Id,
            f.BenutzerId,
            displayName,
            f.Benutzer?.Telefonnummer,
            isActive ? "Aktiv" : "Inaktiv",
            isActive,
            f.Bemerkung,
            f.Benutzer?.Nachname?.Trim(),
            DateOnly.FromDateTime(RideTimes.ToLocal(f.AngelegtAm)),
            DienstzeitDto.ListOf(f.Dienstzeiten)
        );
    }
}
