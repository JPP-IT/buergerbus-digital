using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace BuergerbusAPI.Endpoints;

public static partial class FahrtenEndpoints
{
    private static void MapWriteEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/rides", async (
            CreateFahrtRequest request,
            AppDbContext db,
            HttpContext httpContext,
            AuditService audit,
            TripEmailNotificationService tripEmailService,
            RideTimeValidationService timeValidation,
            RideConflictService conflictService,
            SystemSettingsService settings,
            bool? confirmOverlaps
        ) =>
        {
            if (!AuthUtils.CanManageRides(httpContext.User))
            {
                return Results.Forbid();
            }

            if (RefuseIncomplete(request.Fahrt, request.Teilnehmer) is { } incomplete)
            {
                return incomplete;
            }

            if (request.Teilnehmer.Count > MaxPassengers)
            {
                return Results.BadRequest(TooManyPassengers);
            }

            // Nobody is in the ride yet, so there are no ids to keep.
            request = request with { Teilnehmer = request.Teilnehmer.Select(passenger => passenger with { Id = null }).ToList() };

            await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            await LockRegularPassengersAsync(db, request.Teilnehmer);

            var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
            var overlaps = new List<RideOverlapDto>();
            var validation = await ValidateRideWriteAsync(db, httpContext.User, request.Fahrt, request.Teilnehmer, timeValidation, conflictService, defaultDuration, overlaps)
                ?? OverlapRefusal(overlaps, confirmOverlaps == true);
            if (validation is not null)
            {
                return validation;
            }

            var userId = AuthUtils.GetUserId(httpContext.User)!.Value;
            var ride = new Fahrten
            {
                InitiativeId = AuthUtils.IsAdmin(httpContext.User) && request.Fahrt.InitiativeId.HasValue
                    ? request.Fahrt.InitiativeId.Value
                    : AuthUtils.GetInitiativeId(httpContext.User)!.Value,
                AngelegtVonUserId = userId,
                AngelegtAm = DateTime.UtcNow
            };

            var (saved, refusal) = await SaveRideAsync(db, httpContext, audit, ride, null, "Created", async () =>
            {
                db.Fahrten.Add(ride);
                ApplyRideMetadata(ride, request.Fahrt);
                await ApplyPassengersAsync(db, ride, request.Teilnehmer);
            }, FactsOf);
            if (refusal is not null)
            {
                return refusal;
            }

            // If a driver was assigned during creation, notify them
            if (ride.FahrerId.HasValue && !IsSavedRideStatus(ride.Status))
            {
                try
                {
                    var assignedDriver = await db.Fahrer
                        .Include(f => f.Benutzer)
                        .FirstOrDefaultAsync(f => f.Id == ride.FahrerId.Value);

                    if (assignedDriver is not null)
                    {
                        await tripEmailService.SendTripDriverAssignedEmailAsync(ride, assignedDriver, httpContext.User);
                    }
                }
                catch (Exception exception)
                {
                    LogFailedMail(httpContext, exception, ride.Id);
                }
            }

            return Results.Ok(saved);
        })
        .RequireAuthorization();

        app.MapPut("/api/v1/rides/{id:int}", async (
            int id,
            UpdateFahrtRequest request,
            AppDbContext db,
            HttpContext httpContext,
            AuditService audit,
            TripEmailNotificationService tripEmailService,
            RideTimeValidationService timeValidation,
            RideConflictService conflictService,
            SystemSettingsService settings,
            string? version,
            bool? confirmOverlaps
        ) =>
        {
            if (!AuthUtils.CanManageRides(httpContext.User))
            {
                return Results.Forbid();
            }

            if (RefuseIncomplete(request.Fahrt, request.Teilnehmer) is { } incomplete)
            {
                return incomplete;
            }

            if (await RefuseTooManyPassengersAsync(db, id, request.Teilnehmer.Count) is { } tooMany)
            {
                return tooMany;
            }

            var ride = await LoadRideAsync(db, id, request.Teilnehmer);
            if (ride is null)
            {
                return Results.NotFound("Fahrt wurde nicht gefunden.");
            }

            var access = ValidateRideAccess(httpContext.User, ride, request.Fahrt.InitiativeId) ?? RefuseOutdated(httpContext, ride, version);
            if (access is not null)
            {
                return access;
            }

            // Without a stated initiative the ride stays where it is, also for an admin of another one.
            request = request with { Fahrt = request.Fahrt with { InitiativeId = request.Fahrt.InitiativeId ?? ride.InitiativeId } };

            var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
            var overlaps = new List<RideOverlapDto>();
            var writeValidation = await ValidateRideWriteAsync(db, httpContext.User, request.Fahrt, request.Teilnehmer, timeValidation, conflictService, defaultDuration, overlaps, ride)
                ?? OverlapRefusal(overlaps, confirmOverlaps == true);
            if (writeValidation is not null)
            {
                return writeValidation;
            }

            // Capture old relevant values to decide whether to send change notifications
            var old = new { ride.Fahrttyp, ride.Datum, ride.Startzeit, ride.Endzeit, ride.Zielort, ride.FahrzeugId, ride.Status, ride.FahrerId };

            var (saved, refusal) = await SaveRideAsync(db, httpContext, audit, ride, version, "Updated", async () =>
            {
                ApplyRideMetadata(ride, request.Fahrt);
                await ApplyPassengersAsync(db, ride, request.Teilnehmer);
            }, saved => new { participantCount = saved.Teilnehmer.Count });
            if (refusal is not null)
            {
                return refusal;
            }

            var changedFields = new List<string>();
            if (old.Datum != ride.Datum) changedFields.Add($"Datum: {old.Datum:dd.MM.yyyy} → {ride.Datum:dd.MM.yyyy}");
            // The times have a date too. If only the day changes, they are still the same for the driver.
            if (old.Startzeit - old.Datum.Date != ride.Startzeit - ride.Datum.Date) changedFields.Add($"Startzeit: {old.Startzeit:HH\\:mm} → {ride.Startzeit:HH\\:mm}");
            if (old.Endzeit - old.Datum.Date != ride.Endzeit - ride.Datum.Date) changedFields.Add("Endzeit wurde geändert");
            if (!string.Equals(old.Zielort, ride.Zielort, StringComparison.OrdinalIgnoreCase)) changedFields.Add("Ziel wurde geändert");
            if (!string.Equals(old.Fahrttyp, ride.Fahrttyp, StringComparison.OrdinalIgnoreCase)) changedFields.Add("Fahrtart wurde geändert");
            if (old.FahrzeugId != ride.FahrzeugId) changedFields.Add("Fahrzeug wurde geändert");
            if (!string.Equals(old.Status, ride.Status, StringComparison.OrdinalIgnoreCase)) changedFields.Add($"Status: {old.Status ?? "nicht angegeben"} → {ride.Status ?? "nicht angegeben"}");

            try
            {
                // Drivers do not see drafts, so a ride that was one is new to them.
                var isNewToDriver = old.FahrerId != ride.FahrerId || IsSavedRideStatus(old.Status);
                if (ride.FahrerId.HasValue && (isNewToDriver || changedFields.Count > 0) && !IsSavedRideStatus(ride.Status))
                {
                    // A driver who is blocked or has moved to another initiative stays in the ride, but gets no more data of it.
                    var driver = await db.Fahrer.Include(f => f.Benutzer)
                        .FirstOrDefaultAsync(f => f.Id == ride.FahrerId.Value && f.Aktiv && f.Benutzer!.InitiativeId == ride.InitiativeId);
                    if (driver is not null && isNewToDriver)
                    {
                        await tripEmailService.SendTripDriverAssignedEmailAsync(ride, driver, httpContext.User);
                    }
                    else if (driver is not null)
                    {
                        await tripEmailService.SendTripUpdatedEmailAsync(ride, driver, string.Join("\n", changedFields));
                    }
                }
            }
            catch (Exception exception)
            {
                LogFailedMail(httpContext, exception, ride.Id);
            }

            return Results.Ok(saved);
        })
        .RequireAuthorization();

        app.MapDelete("/api/v1/rides/{id:int}", async (
            int id,
            AppDbContext db,
            HttpContext httpContext,
            AuditService audit,
            string? version
        ) =>
        {
            if (!AuthUtils.CanManageRides(httpContext.User))
            {
                return Results.Forbid();
            }

            var ride = await LoadRideAsync(db, id);
            if (ride is null)
            {
                return Results.NotFound("Fahrt wurde nicht gefunden.");
            }

            var access = ValidateRideAccess(httpContext.User, ride)
                ?? RefuseOutdated(httpContext, ride, version)
                ?? (CheckMarksOf(ride).Count > 0 ? RefuseUnseenCheckMarks(ride, version) : null);
            if (access is not null)
            {
                return access;
            }

            AddRideEntry(audit, "Deleted", AuthUtils.GetUserId(httpContext.User), ride, FactsOf(ride));
            await FollowRentalAsync(db, ride, isDeleted: true);
            db.Fahrten.Remove(ride);
            await db.SaveChangesAsync();
            await RemoveSeriesWithoutRidesAsync(db, ride.SerieId);
            await db.Database.CommitTransactionAsync();

            return Results.Ok("Fahrt wurde gelöscht.");
        })
        .RequireAuthorization();
    }

    // Sets the status and, with it, the moment the ride was completed. The last check mark completes a ride,
    // but so can removing the last passenger who was not checked off yet.
    private static void ApplyStatus(Fahrten ride)
    {
        ride.Status = ResolveStatus(ride);
        if (string.Equals(ride.Status, "Abgeschlossen", StringComparison.OrdinalIgnoreCase))
        {
            ride.AbgeschlossenAm ??= DateTime.UtcNow;
        }
        else
        {
            ride.AbgeschlossenAm = null;
        }
    }

    // The status follows from the ride itself. Only drafts and cancelled rides keep theirs.
    private static string ResolveStatus(Fahrten ride)
    {
        if (IsDraft(ride.Status) || IsCancelledRideStatus(ride.Status))
        {
            return ride.Status;
        }

        if (IsRentalRide(ride.Fahrttyp))
        {
            return "Vermietung";
        }

        if (ride.Teilnehmer.Count > 0 && ride.Teilnehmer.All(passenger => passenger.IstAbgehakt))
        {
            return "Abgeschlossen";
        }

        if (ride.FahrerId.HasValue)
        {
            return "Zugewiesen";
        }

        return IsThemeRide(ride.Fahrttyp) ? "Themenfahrt" : "Offen";
    }

    // The ride is stored, so a mail that fails does not fail the request. Only the id of the ride, no names or addresses.
    private static void LogFailedMail(HttpContext httpContext, Exception exception, int rideId, string recipient = "den Fahrer")
        => httpContext.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger(nameof(FahrtenEndpoints))
            .LogError(exception, "Fahrt {RideId}: Die Mail an {Recipient} konnte nicht vorbereitet werden.", rideId, recipient);

    private static void ApplyRideMetadata(Fahrten ride, FahrtMetaDto meta)
    {
        ride.Titel = meta.Titel;
        ride.Datum = meta.Datum;
        ride.DatumBis = meta.DatumBis;
        // Both can be missing in a draft.
        ride.Zielort = meta.Zielort ?? string.Empty;
        ride.Fahrttyp = meta.Fahrttyp ?? string.Empty;
        // Only a draft gets here without a departure, see RideTimeValidationService. It is kept at midnight of
        // its day, which the dashboard reads as a draft without departure.
        ride.Startzeit = meta.Startzeit == default ? meta.Datum.Date : meta.Startzeit;
        ride.Endzeit = meta.Endzeit;
        ride.Bemerkung = meta.Bemerkung;
        ride.Status = IsSavedRideStatus(meta.Status) ? "Gespeichert" : "Offen";
        ride.FahrerId = meta.FahrerId;
        ride.FahrzeugId = meta.FahrzeugId;
        ride.Tour = IsRentalRide(meta.Fahrttyp) ? null : RideConflictService.NormalizeTour(meta.Tour);
    }
}
