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
            var user = httpContext.User;
            var canManage = AuthUtils.CanManageRides(user);

            if (!canManage && !AuthUtils.IsFahrer(user))
            {
                return Results.Forbid();
            }

            var teilnehmer = await db.FahrtTeilnehmer
                .Include(tp => tp.Fahrt)
                .FirstOrDefaultAsync(tp => tp.Id == id);

            if (teilnehmer is null)
            {
                return Results.NotFound("Fahrtteilnehmer wurde nicht gefunden.");
            }

            if (teilnehmer.Fahrt is null)
                return Results.Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Inkonsistenter Fahrtteilnehmer-Datensatz");

            await db.Entry(teilnehmer.Fahrt).Collection(f => f.Teilnehmer).LoadAsync();

            var access = ValidateRideAccess(user, teilnehmer.Fahrt);
            if (access is not null)
            {
                return access;
            }

            if (!canManage)
            {
                var currentFahrerId = await ResolveFahrerIdAsync(db, AuthUtils.GetUserId(user));
                if (!currentFahrerId.HasValue || teilnehmer.Fahrt.FahrerId != currentFahrerId.Value)
                {
                    return Results.Forbid();
                }
            }

            // Checking off changes the status and would publish the draft without the checks of a real ride.
            if (IsDraft(teilnehmer.Fahrt.Status))
            {
                return Results.BadRequest("In einem Entwurf können Fahrgäste nicht abgehakt werden.");
            }

            teilnehmer.IstAbgehakt = dto.IstAbgehakt;
            teilnehmer.AbgehaktAm = dto.IstAbgehakt ? DateTime.UtcNow : null;

            var alleAbgehakt = teilnehmer.Fahrt.Teilnehmer.All(tp =>
                tp.Id == teilnehmer.Id ? dto.IstAbgehakt : tp.IstAbgehakt);

            if (alleAbgehakt)
            {
                teilnehmer.Fahrt.Status = "Abgeschlossen";
                // The moment of the last check mark is not the end of the ride: the planned end stays for the
                // calendar, the occupancy and the conflict checks.
                teilnehmer.Fahrt.AbgeschlossenAm ??= DateTime.UtcNow;
            }
            else
            {
                teilnehmer.Fahrt.Status = teilnehmer.Fahrt.FahrerId.HasValue
                    ? "Zugewiesen"
                    : IsThemeRide(teilnehmer.Fahrt.Fahrttyp)
                        ? "Themenfahrt"
                        : "Offen";
                teilnehmer.Fahrt.AbgeschlossenAm = null;
            }

            await db.SaveChangesAsync();

            return Results.Ok(new
            {
                teilnehmer.Id,
                teilnehmer.FahrtId,
                teilnehmer.IstAbgehakt,
                teilnehmer.AbgehaktAm,
                FahrtStatus = teilnehmer.Fahrt.Status,
                teilnehmer.Fahrt.Endzeit,
                teilnehmer.Fahrt.AbgeschlossenAm
            });
        })
        .RequireAuthorization();
    }
}
