using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Endpoints;

public static partial class FahrtenEndpoints
{
    private static void MapCompletionEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPatch("/api/v1/participants/{id:int}/completion", async (
            int id,
            FahrtTeilnehmerCheckDto dto,
            AppDbContext db,
            HttpContext httpContext) =>
        {
            var teilnehmer = await db.FahrtTeilnehmer
                .Include(tp => tp.Fahrt)
                .FirstOrDefaultAsync(tp => tp.Id == id);

            if (teilnehmer is null)
            {
                return Results.NotFound("Fahrtteilnehmer wurde nicht gefunden.");
            }

            var user = httpContext.User;
            var userId = AuthUtils.GetUserId(user);
            var isAdmin = AuthUtils.IsAdmin(user);
            var isDisponent = AuthUtils.IsDisponent(user);
            var isDriver = AuthUtils.IsFahrer(user);

            if (!isAdmin && !isDisponent && !isDriver)
            {
                return Results.Forbid();
            }

            if (teilnehmer.Fahrt is null)
                return Results.Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Inkonsistenter Fahrtteilnehmer-Datensatz");

            await db.Entry(teilnehmer.Fahrt).Collection(f => f.Teilnehmer).LoadAsync();

            var access = await ValidateRideAccessAsync(user, db, teilnehmer.Fahrt);
            if (access is not null)
            {
                return access;
            }

            if (isDriver)
            {
                var currentFahrerId = await ResolveFahrerIdAsync(db, userId);
                if (!currentFahrerId.HasValue || teilnehmer.Fahrt.FahrerId != currentFahrerId.Value)
                {
                    return Results.Forbid();
                }
            }

            teilnehmer.IstAbgehakt = dto.IstAbgehakt;
            teilnehmer.AbgehaktAm = dto.IstAbgehakt ? DateTime.UtcNow : null;

            var alleAbgehakt = teilnehmer.Fahrt.Teilnehmer.All(tp =>
                tp.Id == teilnehmer.Id ? dto.IstAbgehakt : tp.IstAbgehakt);

            if (alleAbgehakt)
            {
                teilnehmer.Fahrt.Status = "Abgeschlossen";

                if (teilnehmer.Fahrt.Endzeit is null)
                {
                    teilnehmer.Fahrt.Endzeit = DateTime.UtcNow;
                }
            }
            else
            {
                teilnehmer.Fahrt.Status = teilnehmer.Fahrt.FahrerId.HasValue
                    ? "Zugewiesen"
                    : IsThemeRide(teilnehmer.Fahrt.Fahrttyp)
                        ? "Themenfahrt"
                        : "Offen";
                teilnehmer.Fahrt.Endzeit = null;
            }

            await db.SaveChangesAsync();

            return Results.Ok(new
            {
                teilnehmer.Id,
                teilnehmer.FahrtId,
                teilnehmer.IstAbgehakt,
                teilnehmer.AbgehaktAm,
                FahrtStatus = teilnehmer.Fahrt.Status,
                teilnehmer.Fahrt.Endzeit
            });
        })
        .RequireAuthorization();
    }
}
