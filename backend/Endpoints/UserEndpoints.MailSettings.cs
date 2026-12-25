using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace BuergerbusAPI.Endpoints;

// Everybody chooses for themselves which mails they get (F12.3). Nobody can do it for somebody else, not even an admin.
public static partial class UserEndpoints
{
    private const string TimeFormat = "HH:mm";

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
            if (request is { Arten: null, Tagesuebersicht: null })
                return Results.BadRequest("Es fehlt, welche E-Mails kommen sollen.");

            TimeOnly? time = null;
            if (request.Tagesuebersicht?.Um is { } text)
            {
                if (!TimeOnly.TryParseExact(text, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var chosen))
                    return Results.BadRequest("Bitte gib die Uhrzeit der Tagesübersicht so an: 07:00.");
                time = chosen;
            }

            // Two tabs can save at the same moment. The second one waits here and then sees what the first one has chosen.
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.SqlQuery<int>($"SELECT Id FROM Benutzer WHERE Id = {AuthUtils.GetUserId(httpContext.User)} FOR UPDATE").ToListAsync();
            if (await OwnAccountAsync(httpContext, db) is not { } user)
                return Results.NotFound("Benutzer wurde nicht gefunden.");

            if (MailSelection.Change(user.AbgewaehlteMails, request.Arten ?? []) is not { } deselected)
                return Results.BadRequest("Eine dieser E-Mails gibt es nicht.");
            if (time is not null && !MailSelection.HasDailyOverview(RolesOf(user)))
                return Results.BadRequest("Eine Tagesübersicht gibt es nur für Fahrer, Disposition und Admins.");

            user.AbgewaehlteMails = deselected;
            if (request.Tagesuebersicht is not null && user.TagesuebersichtUm != time)
                // If the new time is already over today, it starts tomorrow.
                (user.TagesuebersichtUm, user.TagesuebersichtErledigtBis) = (time, RideTimes.LocalNow());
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
        => new([.. MailSelection.OfferedTo(RolesOf(user), settings).Select(kind => new MailArtDto(kind.Art.ToString(), !user.AbgewaehlteMails.HasFlag(kind.Art)))],
            MailSelection.HasDailyOverview(RolesOf(user)) ? new TagesuebersichtDto(user.TagesuebersichtUm?.ToString(TimeFormat, CultureInfo.InvariantCulture)) : null);

    private static List<string> RolesOf(Benutzer user) => [.. user.BenutzerRollen.Select(item => item.Rolle?.Rollenname).OfType<string>()];
}
