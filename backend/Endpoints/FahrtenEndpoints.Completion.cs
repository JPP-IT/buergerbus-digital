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
            HttpContext httpContext,
            AuditService audit,
            string? version) =>
        {
            var user = httpContext.User;
            var canManage = AuthUtils.CanManageRides(user);

            if (!canManage && !AuthUtils.IsFahrer(user))
            {
                return Results.Forbid();
            }

            var fahrt = await LoadRideOfPassengerAsync(db, id);
            if (fahrt is null)
            {
                return Results.NotFound("Fahrtteilnehmer wurde nicht gefunden.");
            }

            var access = ValidateRideAccess(user, fahrt);
            if (access is not null)
            {
                return access;
            }

            if (!canManage)
            {
                var currentFahrerId = await ResolveFahrerIdAsync(db, AuthUtils.GetUserId(user));
                if (!currentFahrerId.HasValue || fahrt.FahrerId != currentFahrerId.Value)
                {
                    return Results.Forbid();
                }
            }

            // Somebody else may be in the place of the passenger by now.
            var outdated = RefuseOutdated(httpContext, fahrt, version);
            if (outdated is not null)
            {
                return outdated;
            }

            // Checking off changes the status and would publish the draft without the checks of a real ride.
            if (IsDraft(fahrt.Status))
            {
                return Results.BadRequest("In einem Entwurf können Fahrgäste nicht abgehakt werden.");
            }

            var teilnehmer = fahrt.Teilnehmer.Single(tp => tp.Id == id);
            // Tapped twice, the first moment counts.
            if (teilnehmer.IstAbgehakt != dto.IstAbgehakt)
            {
                var before = StateOf(fahrt);
                teilnehmer.IstAbgehakt = dto.IstAbgehakt;
                teilnehmer.AbgehaktAm = dto.IstAbgehakt ? DateTime.UtcNow : null;
                fahrt.HakenStand++;
                ApplyStatus(fahrt);

                // Not every tap of a driver, but that the ride is completed, open again or a check mark is gone.
                var changes = ChangesOf(before, StateOf(fahrt), new Dictionary<int, string>());
                if (changes.Count > 0)
                {
                    AddRideEntry(audit, "CheckMarksChanged", AuthUtils.GetUserId(user), fahrt, null, changes);
                }
            }

            await db.SaveChangesAsync();
            await db.Database.CommitTransactionAsync();

            return Results.Ok(new
            {
                teilnehmer.Id,
                teilnehmer.FahrtId,
                teilnehmer.IstAbgehakt,
                teilnehmer.AbgehaktAm,
                FahrtStatus = fahrt.Status,
                fahrt.Endzeit,
                fahrt.AbgeschlossenAm
            });
        })
        .RequireAuthorization();
    }
}
