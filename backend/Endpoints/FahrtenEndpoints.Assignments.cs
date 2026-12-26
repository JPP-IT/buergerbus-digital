using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Endpoints;

public static partial class FahrtenEndpoints
{
    private static void MapAssignmentEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPatch("/api/v1/rides/{id:int}/driver/{fahrerId:int}", async (int id, int fahrerId, AppDbContext db, HttpContext httpContext,
            RideConflictService conflictService, AuditService audit, string? version, bool? confirmOverlaps) =>
        {
            if (!AuthUtils.CanManageRides(httpContext.User))
            {
                return Results.Forbid();
            }

            var fahrt = await LoadRideAsync(db, id);
            if (fahrt is null)
                return Results.NotFound("Fahrt wurde nicht gefunden.");

            var access = ValidateRideAccess(httpContext.User, fahrt) ?? RefuseOutdated(httpContext, fahrt, version);
            if (access is not null)
            {
                return access;
            }

            // The assignment changes the status and would publish the draft without the checks of a real ride.
            if (IsDraft(fahrt.Status))
            {
                return Results.BadRequest("In einem Entwurf wird der Fahrer beim Bearbeiten der Fahrt eingetragen.");
            }

            await LockTourAsync(db, fahrt);
            await RideOccupancyService.LockDriverAsync(db, fahrerId);
            var fahrer = await db.Fahrer
                .Include(f => f.Benutzer)
                    .ThenInclude(u => u!.BenutzerRollen)
                        .ThenInclude(br => br.Rolle)
                .FirstOrDefaultAsync(f => f.Id == fahrerId);

            if (fahrer is null)
                return Results.BadRequest("Bitte Fahrer aus der Liste auswählen oder das Feld leer lassen.");

            if (fahrer!.Benutzer?.InitiativeId != fahrt.InitiativeId)
                return Results.BadRequest("Bitte Fahrer aus der Liste auswählen oder das Feld leer lassen.");

            var isAvailableDriver = fahrer.Aktiv
                && fahrer.Benutzer?.Aktiv == true
                && fahrer.Benutzer.BenutzerRollen.Any(br =>
                    br.Rolle != null
                    && br.Rolle.Rollenname == AuthUtils.FahrerRole);
            if (!isAvailableDriver)
                return Results.Conflict("Fahrer ist nicht mehr für neue Zuweisungen verfügbar.");

            // A date of a series keeps up with it: a change of the series leaves a driver of its own where it is.
            var previous = fahrt.FahrerId;
            if (previous == fahrerId)
                return Results.Ok("Fahrer wurde zugewiesen.");

            // Other rides (F18) and absences (F04) of the driver at that time are a hint, as when the ride is saved.
            if (!IsRentalRide(fahrt.Fahrttyp) && !IsCancelledRideStatus(fahrt.Status) && confirmOverlaps != true)
            {
                var overlaps = await conflictService.FindForDriverAsync(fahrt, fahrerId);
                var refusal = OverlapRefusal(overlaps, confirmed: false, RideConflictService.SummaryForDriver(overlaps));
                if (refusal is not null)
                    return refusal;
            }

            var before = StateOf(fahrt);
            fahrt.FahrerId = fahrerId;
            ApplyStatus(fahrt);
            await RecordChangesAsync(db, audit, "DriverAssigned", AuthUtils.GetUserId(httpContext.User), [(fahrt, before)], _ => new { previousDriverId = previous, driverId = fahrerId });
            await db.Database.CommitTransactionAsync();

            await TellAboutAsync(httpContext, fahrt, before, alsoIfOver: true);
            return Results.Ok("Fahrer wurde zugewiesen.");
        })
        .RequireAuthorization();

        app.MapPost("/api/v1/rides/{fahrtId:int}/self-registration", async (
            int fahrtId,
            AppDbContext db,
            HttpContext httpContext,
            RideConflictService conflictService,
            AuditService audit,
            string? version,
            bool? confirmOverlaps) =>
        {
            var user = httpContext.User;
            var userId = AuthUtils.GetUserId(user);

            if (!userId.HasValue)
            {
                return Results.Unauthorized();
            }

            if (!AuthUtils.IsFahrer(user))
            {
                return Results.Forbid();
            }

            var fahrt = await LoadRideAsync(db, fahrtId);
            if (fahrt is null)
            {
                return Results.NotFound("Fahrt wurde nicht gefunden.");
            }

            var initiativeId = AuthUtils.GetInitiativeId(user);
            if (!initiativeId.HasValue || initiativeId.Value != fahrt.InitiativeId)
            {
                return Results.Forbid();
            }

            // A driver would publish the draft this way, without the checks of a real ride.
            if (IsDraft(fahrt.Status))
            {
                return Results.Forbid();
            }

            await LockTourAsync(db, fahrt);
            if (await ResolveFahrerIdAsync(db, userId) is int ownDriverId)
            {
                await RideOccupancyService.LockDriverAsync(db, ownDriverId, isTaking: true);
            }

            if (!await MayDriversTakeRidesAsync(db, fahrt))
            {
                return DispositionAssigns("In deiner Initiative teilt die Disposition die Fahrten ein. Bitte wende dich an sie, wenn du diese Fahrt übernehmen möchtest.");
            }

            var fahrer = await db.Fahrer
                .Include(f => f.Benutzer)
                    .ThenInclude(u => u!.BenutzerRollen)
                        .ThenInclude(br => br.Rolle)
                .FirstOrDefaultAsync(f => f.BenutzerId == userId.Value);

            var isAvailableDriver = fahrer is not null
                && fahrer.Aktiv
                && fahrer.Benutzer?.Aktiv == true
                && fahrer.Benutzer.BenutzerRollen.Any(br =>
                    br.Rolle != null
                    && br.Rolle.Rollenname == AuthUtils.FahrerRole);
            if (!isAvailableDriver)
            {
                return Results.Forbid();
            }

            if (fahrer!.Benutzer?.InitiativeId != fahrt.InitiativeId)
            {
                return Results.Forbid();
            }

            if (RideVersion.Parse(version) is null)
            {
                return VersionMissing();
            }

            // Tapped twice, or the first answer was lost on the way: the driver already has the ride.
            if (fahrt.FahrerId == fahrer.Id)
            {
                return Results.Ok(new
                {
                    fahrt.Id,
                    fahrt.FahrerId,
                    fahrt.Status
                });
            }

            // Of two drivers the second one waits for the first one and ends here.
            if (fahrt.FahrerId.HasValue)
            {
                return ChangedMeanwhile("Diese Fahrt hat schon jemand anderes übernommen.");
            }

            // Still free, but no longer the ride the driver said yes to.
            var outdated = RefuseOutdated(httpContext, fahrt, version);
            if (outdated is not null)
            {
                return outdated;
            }

            if (!IsDriverSelfAssignableRide(fahrt))
            {
                return Results.BadRequest("Fahrtart erlaubt keine Selbstanmeldung.");
            }

            if (IsCompleted(fahrt.Status) || IsCancelledRideStatus(fahrt.Status))
            {
                return Results.BadRequest("Fahrt ist nicht mehr für Fahrerregistrierungen verfügbar.");
            }

            // The driver is told about another own ride or an absence at that time and decides (F18). Confirmed, the
            // disposition is told as well.
            var overlaps = await conflictService.FindForDriverAsync(fahrt, fahrer.Id, isSelf: true);
            var refusal = OverlapRefusal(overlaps, confirmOverlaps == true, RideConflictService.SummaryForDriver(overlaps, isSelf: true));
            if (refusal is not null)
            {
                return refusal;
            }

            var before = StateOf(fahrt);
            fahrt.FahrerId = fahrer.Id;
            fahrt.Status = "Zugewiesen";
            await RecordChangesAsync(db, audit, "DriverSelfRegistered", userId, [(fahrt, before)], _ => new { driverId = fahrer.Id });
            await db.Database.CommitTransactionAsync();

            await TellAboutAsync(httpContext, fahrt, before, alsoIfOver: true, takenNote: RideConflictService.NoteForDisposition(overlaps));

            return Results.Ok(new
            {
                fahrt.Id,
                fahrt.FahrerId,
                fahrt.Status
            });
        })
        .RequireAuthorization();

        app.MapDelete("/api/v1/rides/{fahrtId:int}/self-registration", async (
            int fahrtId,
            AppDbContext db,
            HttpContext httpContext,
            AuditService audit,
            string? version) =>
        {
            var user = httpContext.User;
            var userId = AuthUtils.GetUserId(user);

            if (!userId.HasValue)
            {
                return Results.Unauthorized();
            }

            if (!AuthUtils.IsFahrer(user))
            {
                return Results.Forbid();
            }

            var fahrt = await LoadRideAsync(db, fahrtId);
            if (fahrt is null)
            {
                return Results.NotFound("Fahrt wurde nicht gefunden.");
            }

            var initiativeId = AuthUtils.GetInitiativeId(user);
            if (!initiativeId.HasValue || initiativeId.Value != fahrt.InitiativeId)
            {
                return Results.Forbid();
            }

            // Leaving a draft would publish it as an open ride.
            if (IsDraft(fahrt.Status))
            {
                return Results.Forbid();
            }

            if (await ResolveFahrerIdAsync(db, userId) is int ownDriverId)
            {
                await RideOccupancyService.LockDriverAsync(db, ownDriverId);
            }

            if (!await MayDriversTakeRidesAsync(db, fahrt))
            {
                return DispositionAssigns("In deiner Initiative teilt die Disposition die Fahrten ein. Bitte wende dich an sie, wenn du diese Fahrt nicht fahren kannst.");
            }

            // Before the driver is compared: somebody else may have the ride by now.
            var outdated = RefuseOutdated(httpContext, fahrt, version);
            if (outdated is not null)
            {
                return outdated;
            }

            var fahrerId = await db.Fahrer
                .AsNoTracking()
                .Where(f => f.BenutzerId == userId.Value)
                .Select(f => (int?)f.Id)
                .FirstOrDefaultAsync();

            if (!fahrerId.HasValue || fahrt.FahrerId != fahrerId.Value)
            {
                return Results.Forbid();
            }

            // Drivers do not take over rentals themselves, so they could not undo leaving one.
            if (!IsDriverSelfAssignableRide(fahrt) || IsCompleted(fahrt.Status) || IsCancelledRideStatus(fahrt.Status))
            {
                return Results.BadRequest("Fahrt kann nicht mehr abgemeldet werden.");
            }

            var before = StateOf(fahrt);
            fahrt.FahrerId = null;

            fahrt.Status = IsThemeRide(fahrt.Fahrttyp) ? "Themenfahrt" : "Offen";
            await RecordChangesAsync(db, audit, "DriverSelfRegistrationCancelled", userId, [(fahrt, before)], _ => new { driverId = fahrerId.Value });
            await db.Database.CommitTransactionAsync();

            await TellAboutAsync(httpContext, fahrt, before, DriverLeft);
            return Results.Ok(new
            {
                fahrt.Id,
                fahrt.FahrerId,
                fahrt.Status
            });
        })
        .RequireAuthorization();

        app.MapPatch("/api/v1/rides/{id:int}/vehicle/{fahrzeugId:int}", async (
            int id, int fahrzeugId, AppDbContext db, HttpContext httpContext,
            SystemSettingsService settings, RideConflictService conflictService, AuditService audit, string? version, bool? confirmOverlaps) =>
        {
            if (!AuthUtils.CanManageRides(httpContext.User))
            {
                return Results.Forbid();
            }

            var fahrt = await LoadRideAsync(db, id);
            if (fahrt is null)
                return Results.NotFound("Fahrt wurde nicht gefunden.");

            var access = ValidateRideAccess(httpContext.User, fahrt) ?? RefuseOutdated(httpContext, fahrt, version);
            if (access is not null)
            {
                return access;
            }

            await RideOccupancyService.LockVehicleAsync(db, fahrzeugId);
            var fahrzeug = await db.Fahrzeuge.AsNoTracking().FirstOrDefaultAsync(f => f.Id == fahrzeugId);
            if (fahrzeug is null)
                return Results.NotFound("Fahrzeug wurde nicht gefunden.");

            if (fahrzeug.InitiativeId != fahrt.InitiativeId)
                return Results.Forbid();

            if (!fahrzeug.Aktiv)
                return Results.BadRequest("Fahrzeug ist inaktiv.");

            var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
            if (RideOccupancyService.ForRide(fahrt, fahrzeug.Kapazitaet, defaultDuration)?.MaximaleBelegung > fahrzeug.Kapazitaet)
                return Results.BadRequest(CapacityError(fahrzeug.Kapazitaet));

            if (!IsDraft(fahrt.Status) && !IsCancelledRideStatus(fahrt.Status))
            {
                // With the driver, so that another driver in the same tour is noticed. That the driver is planned
                // elsewhere or absent at the same time does not change with the vehicle and is not asked again.
                var meta = new FahrtMetaDto(fahrt.Titel, fahrt.Datum, fahrt.DatumBis, fahrt.Zielort, fahrt.Fahrttyp,
                    fahrt.Startzeit, fahrt.Endzeit, fahrt.Bemerkung, fahrt.Status, fahrt.FahrerId, fahrzeugId, fahrt.InitiativeId, fahrt.Tour);
                var overlaps = (await conflictService.FindAsync(meta, fahrt.InitiativeId, id, IsRental(fahrt.Fahrttyp),
                        fahrt.Teilnehmer.SelectMany(p => p.Teilstrecken).Select(RideLegTimes.Of)))
                    .Where(overlap => overlap.Art is not (RideConflictService.Driver or RideConflictService.Absence)).ToList();
                overlaps.AddRange(await conflictService.FindTourSeatsAsync(meta, fahrt.InitiativeId, id, fahrt.Teilnehmer, fahrzeug.Kapazitaet));
                var refusal = OverlapRefusal(overlaps, confirmOverlaps == true);
                if (refusal is not null)
                    return refusal;
            }

            var before = StateOf(fahrt);
            fahrt.SerieEinzelnGeaendert |= fahrt.SerieId.HasValue && fahrt.FahrzeugId != fahrzeugId;
            fahrt.FahrzeugId = fahrzeugId;
            var rentalRequest = await FollowRentalAsync(db, fahrt);
            await RecordChangesAsync(db, audit, "VehicleAssigned", AuthUtils.GetUserId(httpContext.User), [(fahrt, before)]);
            await db.Database.CommitTransactionAsync();

            await TellAboutAsync(httpContext, fahrt, before);
            await TellGuestAsync(httpContext, rentalRequest);
            return Results.Ok("Fahrzeug wurde zugewiesen.");
        })
        .RequireAuthorization();
    }

    // Each initiative decides whether its drivers take open rides themselves and give them back (F18). Until the ride is
    // stored nobody can switch it, so no driver gets in after the disposition has been told that it is off.
    private static async Task<bool> MayDriversTakeRidesAsync(AppDbContext db, Fahrten ride)
    {
        // The initiative comes last: whoever assigns another date of the series has the series first and needs the
        // initiative for the entry in the log, and whoever saves the setting has the own account first.
        if (ride.SerieId is int seriesId)
        {
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM FahrtSerien WHERE Id = {seriesId} FOR UPDATE");
        }

        return await db.Database.SqlQuery<bool>($"SELECT FahrerDuerfenUebernehmen FROM Initiativen WHERE Id = {ride.InitiativeId} LOCK IN SHARE MODE").ToListAsync() is [true];
    }

    // The rides of a tour share the vehicle. Two drivers who get rides of one tour at the same moment wait for each other
    // here, so that the second one is asked. Before the driver, as when a ride is saved.
    private static async Task LockTourAsync(AppDbContext db, Fahrten ride)
    {
        if (RideConflictService.NormalizeTour(ride.Tour) is not null && ride.FahrzeugId is int vehicleId)
            await RideOccupancyService.LockVehicleAsync(db, vehicleId);
    }

    private static IResult DispositionAssigns(string message) => Results.Json(message, statusCode: StatusCodes.Status403Forbidden);

    private static bool IsDriverSelfAssignableRide(Fahrten ride)
        => IsThemeRide(ride.Fahrttyp) || IsStandardRide(ride.Fahrttyp);
}
