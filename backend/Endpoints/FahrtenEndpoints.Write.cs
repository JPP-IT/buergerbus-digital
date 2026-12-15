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

            // Nobody is in the ride yet, so there are no ids to keep.
            request = request with { Teilnehmer = request.Teilnehmer.Select(passenger => passenger with { Id = null }).ToList() };

            await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            await LockRegularPassengersAsync(db, request.Teilnehmer);

            var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
            var overlaps = new List<RideOverlapDto>();
            var validation = await ValidateRideWriteAsync(db, httpContext.User, request.Fahrt, request.Teilnehmer, timeValidation, conflictService, defaultDuration, overlaps)
                ?? OverlapRefusal(overlaps, confirmOverlaps == true, IsRentalRide(request.Fahrt.Fahrttyp));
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

            var saved = await SaveRideAsync(db, httpContext, ride, async () =>
            {
                db.Fahrten.Add(ride);
                ApplyRideMetadata(ride, request.Fahrt);
                await ApplyPassengersAsync(db, ride, request.Teilnehmer);
            }, () => audit.WriteAsync("Created", "Ride", "Success", userId, ride.Id.ToString(), ride.InitiativeId, new
            {
                title = ride.Titel,
                date = ride.Datum.ToString("yyyy-MM-dd"),
                status = ride.Status,
                driverId = ride.FahrerId,
                vehicleId = ride.FahrzeugId,
                participantCount = ride.Teilnehmer.Count
            }));
            if (saved is null)
            {
                return Results.Problem(NotSaved);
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
                catch (Exception)
                {
                    // Swallow to avoid breaking the primary operation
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
            bool? confirmOverlaps
        ) =>
        {
            if (!AuthUtils.CanManageRides(httpContext.User))
            {
                return Results.Forbid();
            }

            var ride = await LoadRideAsync(db, id, request.Teilnehmer);
            if (ride is null)
            {
                return Results.NotFound("Fahrt wurde nicht gefunden.");
            }

            var access = ValidateRideAccess(httpContext.User, ride, request.Fahrt.InitiativeId);
            if (access is not null)
            {
                return access;
            }

            // Without a stated initiative the ride stays where it is, also for an admin of another one.
            request = request with { Fahrt = request.Fahrt with { InitiativeId = request.Fahrt.InitiativeId ?? ride.InitiativeId } };

            var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
            var overlaps = new List<RideOverlapDto>();
            var writeValidation = await ValidateRideWriteAsync(db, httpContext.User, request.Fahrt, request.Teilnehmer, timeValidation, conflictService, defaultDuration, overlaps, ride)
                ?? OverlapRefusal(overlaps, confirmOverlaps == true, IsRentalRide(request.Fahrt.Fahrttyp));
            if (writeValidation is not null)
            {
                return writeValidation;
            }

            // Capture old relevant values to decide whether to send change notifications
            var old = new { ride.Fahrttyp, ride.Datum, ride.Startzeit, ride.Endzeit, ride.Zielort, ride.FahrzeugId, ride.Status, ride.FahrerId };
            var changedFields = new List<string>();

            var saved = await SaveRideAsync(db, httpContext, ride, async () =>
            {
                ApplyRideMetadata(ride, request.Fahrt);
                await ApplyPassengersAsync(db, ride, request.Teilnehmer);
            }, () =>
            {
                if (old.Datum != ride.Datum) changedFields.Add($"Datum: {old.Datum:dd.MM.yyyy} → {ride.Datum:dd.MM.yyyy}");
                // The times have a date too. If only the day changes, they are still the same for the driver.
                if (old.Startzeit - old.Datum.Date != ride.Startzeit - ride.Datum.Date) changedFields.Add($"Startzeit: {old.Startzeit:HH\\:mm} → {ride.Startzeit:HH\\:mm}");
                if (old.Endzeit - old.Datum.Date != ride.Endzeit - ride.Datum.Date) changedFields.Add("Endzeit wurde geändert");
                if (!string.Equals(old.Zielort, ride.Zielort, StringComparison.OrdinalIgnoreCase)) changedFields.Add("Ziel wurde geändert");
                if (!string.Equals(old.Fahrttyp, ride.Fahrttyp, StringComparison.OrdinalIgnoreCase)) changedFields.Add("Fahrtart wurde geändert");
                if (old.FahrzeugId != ride.FahrzeugId) changedFields.Add("Fahrzeug wurde geändert");
                if (!string.Equals(old.Status, ride.Status, StringComparison.OrdinalIgnoreCase)) changedFields.Add($"Status: {old.Status ?? "nicht angegeben"} → {ride.Status ?? "nicht angegeben"}");

                return audit.WriteAsync("Updated", "Ride", "Success", AuthUtils.GetUserId(httpContext.User), ride.Id.ToString(), ride.InitiativeId, new
                {
                    title = ride.Titel,
                    changes = changedFields,
                    driverChanged = old.FahrerId != ride.FahrerId,
                    participantCount = ride.Teilnehmer.Count
                });
            });
            if (saved is null)
            {
                return Results.Problem(NotSaved);
            }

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
            catch (Exception)
            {
                // Do not fail the request if email notification fails
            }

            return Results.Ok(saved);
        })
        .RequireAuthorization();

        app.MapDelete("/api/v1/rides/{id:int}", async (
            int id,
            AppDbContext db,
            HttpContext httpContext,
            AuditService audit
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

            var access = ValidateRideAccess(httpContext.User, ride);
            if (access is not null)
            {
                return access;
            }

            db.Fahrten.Remove(ride);
            await db.SaveChangesAsync();
            await RemoveSeriesWithoutRidesAsync(db, ride.SerieId);

            await audit.WriteAsync("Deleted", "Ride", "Success", AuthUtils.GetUserId(httpContext.User), id.ToString(), ride.InitiativeId, new
            {
                title = ride.Titel,
                date = ride.Datum.ToString("yyyy-MM-dd"),
                status = ride.Status,
                participantCount = ride.Teilnehmer.Count
            });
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

    private static void ApplyRideMetadata(Fahrten ride, FahrtMetaDto meta)
    {
        ride.Titel = meta.Titel;
        ride.Datum = meta.Datum;
        ride.DatumBis = meta.DatumBis;
        ride.Zielort = meta.Zielort;
        ride.Fahrttyp = meta.Fahrttyp;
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
