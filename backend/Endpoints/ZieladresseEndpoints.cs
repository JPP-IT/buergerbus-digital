using System.Security.Claims;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Endpoints;

/// <summary>
/// Wiederverwendbare Zieladressen einer Initiative (F03). Welche Zeilen jemand sieht, regelt der zentrale Filter
/// in <see cref="AppDbContext"/>: Admins alle, die Disposition nur die der eigenen Initiative.
/// </summary>
public static class ZieladresseEndpoints
{
    // In the log only with its number, because the name of a place can tell who lives there.
    private const string LogEntity = "TargetAddress";
    private const string NotFoundMessage = "Diese Zieladresse gibt es nicht mehr.";

    public static IEndpointRouteBuilder MapZieladresseEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/target-addresses", async (HttpContext httpContext, AppDbContext db) =>
        {
            if (!AuthUtils.CanManageTargetAddresses(httpContext.User))
            {
                return Results.Forbid();
            }

            return Results.Ok(await db.Zieladressen
                .AsNoTracking()
                .OrderBy(item => item.Bezeichnung)
                .ThenBy(item => item.Id)
                .Select(item => new ZieladresseDto(
                    item.Id, item.Bezeichnung, item.Adresse, item.Hinweise, item.InitiativeId, item.Initiative!.Name, DataVersion.Of(item)))
                .ToListAsync());
        })
        .RequireAuthorization();

        app.MapPost("/api/v1/target-addresses", async (SaveZieladresseRequest request, HttpContext httpContext, AppDbContext db, AuditService audit) =>
        {
            var (initiative, error) = await CheckAsync(request, httpContext.User, db);
            if (initiative is null)
            {
                return error!;
            }

            var address = new Zieladresse { Bezeichnung = string.Empty, Adresse = string.Empty };
            Apply(request, initiative, address);
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.Zieladressen.Add(address);
            await db.SaveChangesAsync();
            await audit.WriteAsync("Created", LogEntity, "Success", AuthUtils.GetUserId(httpContext.User), address.Id.ToString(), address.InitiativeId);
            await transaction.CommitAsync();

            return Results.Ok(ToDto(address, initiative));
        })
        .RequireAuthorization();

        app.MapPut("/api/v1/target-addresses/{id:int}", async (int id, SaveZieladresseRequest request, HttpContext httpContext, AppDbContext db, AuditService audit) =>
        {
            var (initiative, error) = await CheckAsync(request, httpContext.User, db);
            if (initiative is null)
            {
                return error!;
            }

            await using var transaction = await db.Database.BeginTransactionAsync();
            var address = await LockAsync(db, id);
            if (address is null)
            {
                return Results.NotFound(NotFoundMessage);
            }

            if (DataVersion.RefuseOutdated(request.Version, DataVersion.Of(address), "Diese Zieladresse wurde inzwischen geändert.") is { } outdated)
            {
                return outdated;
            }

            Apply(request, initiative, address);
            if (audit.ChangedFields(address) is { Length: > 0 } changes)
            {
                audit.Add("Updated", LogEntity, "Success", AuthUtils.GetUserId(httpContext.User), id.ToString(), address.InitiativeId, new { changes });
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Results.Ok(ToDto(address, initiative));
        })
        .RequireAuthorization();

        app.MapDelete("/api/v1/target-addresses/{id:int}", async (int id, HttpContext httpContext, AppDbContext db, AuditService audit) =>
        {
            if (!AuthUtils.CanManageTargetAddresses(httpContext.User))
            {
                return Results.Forbid();
            }

            await using var transaction = await db.Database.BeginTransactionAsync();
            var address = await LockAsync(db, id);
            if (address is null)
            {
                return Results.NotFound(NotFoundMessage);
            }

            db.Zieladressen.Remove(address);
            audit.Add("Deleted", LogEntity, "Success", AuthUtils.GetUserId(httpContext.User), id.ToString(), address.InitiativeId);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Results.NoContent();
        })
        .RequireAuthorization();

        return app;
    }

    // Somebody else may be changing or deleting the address at this moment.
    private static async Task<Zieladresse?> LockAsync(AppDbContext db, int id)
    {
        await db.Database.ExecuteSqlAsync($"SELECT Id FROM Zieladressen WHERE Id = {id} FOR UPDATE");
        return await db.Zieladressen.FirstOrDefaultAsync(item => item.Id == id);
    }

    // The initiative the address will belong to, or the reason why it cannot be saved.
    private static async Task<(Initiativen? Initiative, IResult? Error)> CheckAsync(
        SaveZieladresseRequest request, ClaimsPrincipal principal, AppDbContext db)
    {
        if (!AuthUtils.CanManageTargetAddresses(principal))
        {
            return (null, Results.Forbid());
        }

        if (Validate(request) is { } message)
        {
            return (null, Results.BadRequest(message));
        }

        var initiativeId = request.InitiativeId;
        if (!AuthUtils.IsAdmin(principal))
        {
            var ownInitiativeId = AuthUtils.GetInitiativeId(principal);
            if (ownInitiativeId is null || (initiativeId.HasValue && initiativeId != ownInitiativeId))
            {
                return (null, Results.Forbid());
            }

            initiativeId = ownInitiativeId;
        }

        if (initiativeId is null)
        {
            return (null, Results.BadRequest("Bitte wähle eine Initiative aus."));
        }

        var initiative = await db.Initiativen.AsNoTracking().FirstOrDefaultAsync(item => item.Id == initiativeId);
        return initiative is null ? (null, Results.NotFound("Initiative wurde nicht gefunden.")) : (initiative, null);
    }

    private static string? Validate(SaveZieladresseRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Bezeichnung))
        {
            return "Bitte gib eine Bezeichnung an.";
        }

        if (string.IsNullOrWhiteSpace(request.Adresse))
        {
            return "Bitte gib eine Adresse an.";
        }

        // The address must not be longer than in a ride, or nobody could use it there.
        return InputRules.RejectLength("Bezeichnung", request.Bezeichnung.Trim(), InputRules.TextLength)
            ?? InputRules.RejectLength("Adresse", request.Adresse.Trim(), InputRules.TextLength)
            ?? InputRules.RejectLength("Hinweise", request.Hinweise?.Trim(), InputRules.RemarkLength);
    }

    private static void Apply(SaveZieladresseRequest request, Initiativen initiative, Zieladresse address)
    {
        address.Bezeichnung = request.Bezeichnung!.Trim();
        address.Adresse = request.Adresse!.Trim();
        address.Hinweise = string.IsNullOrWhiteSpace(request.Hinweise) ? null : request.Hinweise.Trim();
        address.InitiativeId = initiative.Id;
    }

    private static ZieladresseDto ToDto(Zieladresse address, Initiativen initiative)
        => new(address.Id, address.Bezeichnung, address.Adresse, address.Hinweise, initiative.Id, initiative.Name, DataVersion.Of(address));
}
