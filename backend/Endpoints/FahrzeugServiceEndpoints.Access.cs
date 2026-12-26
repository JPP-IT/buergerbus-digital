using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;
using System.Security.Claims;

namespace BuergerbusAPI.Endpoints;

public static partial class FahrzeugServiceEndpoints
{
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
}
