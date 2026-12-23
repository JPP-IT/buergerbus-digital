using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Endpoints;

// Everybody chooses for themselves which mails they get (F12.3). Nobody can do it for somebody else, not even an admin.
public static partial class UserEndpoints
{
    private static void MapMailSettingsEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/users/me/mail-settings", async (HttpContext httpContext, AppDbContext db, SystemSettingsService settings) =>
            await OwnAccountAsync(httpContext, db) is { } user
                ? Results.Ok(ToMailSettings(user, await settings.GetAsync()))
                : Results.NotFound("Benutzer wurde nicht gefunden."))
        .Produces<MailEinstellungenDto>()
        .RequireAuthorization();

        app.MapPut("/api/v1/users/me/mail-settings", async (
            UpdateMailEinstellungenRequest request, HttpContext httpContext, AppDbContext db, SystemSettingsService settings, AuditService audit) =>
        {
            if (request.Arten is null)
                return Results.BadRequest("Es fehlt, welche E-Mails kommen sollen.");

            // Two tabs can save at the same moment. The second one waits here and then sees what the first one has chosen.
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.SqlQuery<int>($"SELECT Id FROM Benutzer WHERE Id = {AuthUtils.GetUserId(httpContext.User)} FOR UPDATE").ToListAsync();
            if (await OwnAccountAsync(httpContext, db) is not { } user)
                return Results.NotFound("Benutzer wurde nicht gefunden.");

            if (MailSelection.Change(user.AbgewaehlteMails, request.Arten) is not { } deselected)
                return Results.BadRequest("Eine dieser E-Mails gibt es nicht.");

            user.AbgewaehlteMails = deselected;
            if (audit.ChangedFields(user) is { Length: > 0 } changes)
            {
                audit.Add("Updated", "User", "Success", user.Id, user.Id.ToString(), user.InitiativeId, new { username = user.Nutzername, changes });
                await db.SaveChangesAsync();
            }

            await transaction.CommitAsync();
            return Results.Ok(ToMailSettings(user, await settings.GetAsync()));
        })
        .Produces<MailEinstellungenDto>()
        .Produces(StatusCodes.Status400BadRequest)
        .RequireAuthorization();
    }

    private static async Task<Benutzer?> OwnAccountAsync(HttpContext httpContext, AppDbContext db)
        => AuthUtils.GetUserId(httpContext.User) is int id
            ? await db.Benutzer.Include(user => user.BenutzerRollen).ThenInclude(item => item.Rolle).FirstOrDefaultAsync(user => user.Id == id)
            : null;

    private static MailEinstellungenDto ToMailSettings(Benutzer user, SystemSettings settings)
        => new([.. MailSelection.OfferedTo([.. user.BenutzerRollen.Select(item => item.Rolle?.Rollenname).OfType<string>()], settings)
            .Select(kind => new MailArtDto(kind.Art.ToString(), !user.AbgewaehlteMails.HasFlag(kind.Art)))]);
}
