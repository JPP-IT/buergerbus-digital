using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Security.Claims;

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
            SystemSettingsService settings
        ) =>
        {
            if (!AuthUtils.CanManageRides(httpContext.User))
            {
                return Results.Forbid();
            }

            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
            var validation = await ValidateRideWriteAsync(db, httpContext.User, request.Fahrt, request.Teilnehmer, timeValidation, conflictService, defaultDuration);
            if (validation is not null)
            {
                return validation;
            }

            try
            {
                var ride = await MaterializeRideAsync(db, httpContext.User, request);
                await transaction.CommitAsync();

                var loaded = await db.Fahrten
                    .Include(f => f.Fahrzeug)
                    .Include(f => f.Teilnehmer)
                        .ThenInclude(tp => tp.Fahrgast)
                    .Include(f => f.Teilnehmer)
                        .ThenInclude(tp => tp.Teilstrecken)
                            .ThenInclude(t => t.Fahrgast)
                    .Include(f => f.Teilstrecken)
                        .ThenInclude(t => t.Fahrgast)
                    .FirstAsync(f => f.Id == ride.Id);

                await audit.WriteAsync("Created", "Ride", "Success", AuthUtils.GetUserId(httpContext.User), loaded.Id.ToString(), loaded.InitiativeId, new
                {
                    title = loaded.Titel,
                    date = loaded.Datum.ToString("yyyy-MM-dd"),
                    status = loaded.Status,
                    driverId = loaded.FahrerId,
                    vehicleId = loaded.FahrzeugId,
                    participantCount = loaded.Teilnehmer.Count
                });

                // If a driver was assigned during creation, notify them
                if (request.Fahrt.FahrerId.HasValue && !IsSavedRideStatus(loaded.Status))
                {
                    var assignedDriver = await db.Fahrer
                        .Include(f => f.Benutzer)
                        .FirstOrDefaultAsync(f => f.Id == request.Fahrt.FahrerId.Value);

                    if (assignedDriver is not null)
                    {
                        try
                        {
                            await tripEmailService.SendTripDriverAssignedEmailAsync(loaded, assignedDriver, httpContext.User);
                        }
                        catch (Exception)
                        {
                            // Swallow to avoid breaking the primary operation
                        }
                    }
                }

                return Results.Ok((await ToDtosAsync(db, [loaded], defaultDuration)).Single());
            }
            catch (Exception)
            {
                await transaction.RollbackAsync();
                return Results.Problem("Fahrt konnte nicht gespeichert werden.");
            }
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
            SystemSettingsService settings
        ) =>
        {
            if (!AuthUtils.CanManageRides(httpContext.User))
            {
                return Results.Forbid();
            }

            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            await RideOccupancyService.LockRideAsync(db, id);
            var existing = await db.Fahrten
                .Include(f => f.Teilnehmer)
                    .ThenInclude(tp => tp.Teilstrecken)
                .FirstOrDefaultAsync(f => f.Id == id);

            if (existing is null)
            {
                return Results.NotFound("Fahrt wurde nicht gefunden.");
            }

            var access = ValidateRideAccess(httpContext.User, existing, request.Fahrt.InitiativeId);
            if (access is not null)
            {
                return access;
            }

            // Without a stated initiative the ride stays where it is, also for an admin of another one.
            request = request with { Fahrt = request.Fahrt with { InitiativeId = request.Fahrt.InitiativeId ?? existing.InitiativeId } };

            var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
            var writeValidation = await ValidateRideWriteAsync(db, httpContext.User, request.Fahrt, request.Teilnehmer, timeValidation, conflictService, defaultDuration, id);
            if (writeValidation is not null)
            {
                return writeValidation;
            }

            // Capture old relevant values to decide whether to send change notifications
            var oldSnapshot = new
            {
                Fahrttyp = existing.Fahrttyp,
                Datum = existing.Datum,
                Startzeit = existing.Startzeit,
                Endzeit = existing.Endzeit,
                Zielort = existing.Zielort,
                FahrzeugId = existing.FahrzeugId,
                Status = existing.Status,
                FahrerId = existing.FahrerId
            };

            try
            {
                db.Teilstrecken.RemoveRange(existing.Teilstrecken);
                db.FahrtTeilnehmer.RemoveRange(existing.Teilnehmer);
                await db.SaveChangesAsync();

                var updatedRide = await MaterializeRideAsync(db, httpContext.User, new CreateFahrtRequest(request.Fahrt, request.Teilnehmer), existing.Id);
                await transaction.CommitAsync();

                var loaded = await db.Fahrten
                    .Include(f => f.Fahrzeug)
                    .Include(f => f.Teilnehmer)
                        .ThenInclude(tp => tp.Fahrgast)
                    .Include(f => f.Teilnehmer)
                        .ThenInclude(tp => tp.Teilstrecken)
                            .ThenInclude(t => t.Fahrgast)
                    .Include(f => f.Teilstrecken)
                        .ThenInclude(t => t.Fahrgast)
                    .FirstAsync(f => f.Id == updatedRide.Id);

                // Determine relevant changes
                bool relevantChanged = !string.Equals(oldSnapshot.Fahrttyp, loaded.Fahrttyp, StringComparison.OrdinalIgnoreCase)
                    || oldSnapshot.Datum != loaded.Datum
                    || oldSnapshot.Startzeit != loaded.Startzeit
                    || oldSnapshot.Endzeit != loaded.Endzeit
                    || !string.Equals(oldSnapshot.Zielort, loaded.Zielort, StringComparison.OrdinalIgnoreCase)
                    || oldSnapshot.FahrzeugId != loaded.FahrzeugId
                    || !string.Equals(oldSnapshot.Status, loaded.Status, StringComparison.OrdinalIgnoreCase);

                var changedFields = new List<string>();
                if (oldSnapshot.Datum != loaded.Datum) changedFields.Add($"Datum: {oldSnapshot.Datum:dd.MM.yyyy} → {loaded.Datum:dd.MM.yyyy}");
                if (oldSnapshot.Startzeit != loaded.Startzeit) changedFields.Add($"Startzeit: {oldSnapshot.Startzeit:HH\\:mm} → {loaded.Startzeit:HH\\:mm}");
                if (oldSnapshot.Endzeit != loaded.Endzeit) changedFields.Add("Endzeit wurde geändert");
                if (!string.Equals(oldSnapshot.Zielort, loaded.Zielort, StringComparison.OrdinalIgnoreCase)) changedFields.Add("Ziel wurde geändert");
                if (!string.Equals(oldSnapshot.Fahrttyp, loaded.Fahrttyp, StringComparison.OrdinalIgnoreCase)) changedFields.Add("Fahrtart wurde geändert");
                if (oldSnapshot.FahrzeugId != loaded.FahrzeugId) changedFields.Add("Fahrzeug wurde geändert");
                if (!string.Equals(oldSnapshot.Status, loaded.Status, StringComparison.OrdinalIgnoreCase)) changedFields.Add($"Status: {oldSnapshot.Status ?? "nicht angegeben"} → {loaded.Status ?? "nicht angegeben"}");

                await audit.WriteAsync("Updated", "Ride", "Success", AuthUtils.GetUserId(httpContext.User), loaded.Id.ToString(), loaded.InitiativeId, new
                {
                    title = loaded.Titel,
                    changes = changedFields,
                    driverChanged = oldSnapshot.FahrerId != loaded.FahrerId,
                    participantCount = loaded.Teilnehmer.Count
                });

                try
                {
                    // If driver changed and new driver assigned -> send assigned email
                    if (oldSnapshot.FahrerId != loaded.FahrerId && loaded.FahrerId.HasValue && !IsSavedRideStatus(loaded.Status))
                    {
                        var newDriver = await db.Fahrer.Include(f => f.Benutzer).FirstOrDefaultAsync(f => f.Id == loaded.FahrerId.Value);
                        if (newDriver is not null)
                        {
                            await tripEmailService.SendTripDriverAssignedEmailAsync(loaded, newDriver, httpContext.User);
                        }
                    }
                    else if (loaded.FahrerId.HasValue && relevantChanged && !IsSavedRideStatus(loaded.Status))
                    {
                        var driver = await db.Fahrer.Include(f => f.Benutzer).FirstOrDefaultAsync(f => f.Id == loaded.FahrerId.Value);
                        if (driver is not null)
                        {
                            await tripEmailService.SendTripUpdatedEmailAsync(loaded, driver, string.Join("\n", changedFields));
                        }
                    }
                }
                catch (Exception)
                {
                    // Do not fail the request if email notification fails
                }

                return Results.Ok((await ToDtosAsync(db, [loaded], defaultDuration)).Single());
            }
            catch (Exception)
            {
                await transaction.RollbackAsync();
                return Results.Problem("Fahrt konnte nicht gespeichert werden.");
            }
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

            var ride = await db.Fahrten
                .Include(f => f.Teilnehmer)
                    .ThenInclude(tp => tp.Teilstrecken)
                .FirstOrDefaultAsync(f => f.Id == id);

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

            await audit.WriteAsync("Deleted", "Ride", "Success", AuthUtils.GetUserId(httpContext.User), id.ToString(), ride.InitiativeId, new
            {
                title = ride.Titel,
                date = ride.Datum.ToString("yyyy-MM-dd"),
                status = ride.Status,
                participantCount = ride.Teilnehmer.Count
            });

            return Results.Ok("Fahrt wurde gelöscht.");
        })
        .RequireAuthorization();
    }

    private static string ResolveWriteStatus(FahrtMetaDto meta)
    {
        if (IsSavedRideStatus(meta.Status))
        {
            return "Gespeichert";
        }

        if (IsRentalRide(meta.Fahrttyp))
        {
            return "Vermietung";
        }

        if (meta.FahrerId.HasValue)
        {
            return "Zugewiesen";
        }

        return IsThemeRide(meta.Fahrttyp) ? "Themenfahrt" : "Offen";
    }

    private static void ApplyRideMetadata(Fahrten ride, FahrtMetaDto meta, int initiativeId, int userId)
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
        ride.Status = ResolveWriteStatus(meta);
        ride.FahrerId = meta.FahrerId;
        ride.FahrzeugId = meta.FahrzeugId;
        ride.InitiativeId = initiativeId;
        ride.AngelegtVonUserId = userId;
        ride.AngelegtAm = DateTime.UtcNow;
    }

    private static async Task<Fahrten> MaterializeRideAsync(
        AppDbContext db,
        ClaimsPrincipal principal,
        CreateFahrtRequest request,
        int? existingRideId = null)
    {
        var userId = AuthUtils.GetUserId(principal)!.Value;
        var isAdmin = AuthUtils.IsAdmin(principal);
        var targetInitiativeId = isAdmin && request.Fahrt.InitiativeId.HasValue
            ? request.Fahrt.InitiativeId.Value
            : AuthUtils.GetInitiativeId(principal)!.Value;

        var ride = existingRideId.HasValue
            ? await db.Fahrten
                .Include(f => f.Teilnehmer)
                    .ThenInclude(tp => tp.Teilstrecken)
                .FirstAsync(f => f.Id == existingRideId.Value)
            : new Fahrten();

        if (existingRideId.HasValue)
        {
            db.Teilstrecken.RemoveRange(ride.Teilstrecken);
            db.FahrtTeilnehmer.RemoveRange(ride.Teilnehmer);
        }

        ApplyRideMetadata(ride, request.Fahrt, targetInitiativeId, userId);

        ride.Teilnehmer.Clear();
        ride.Teilstrecken.Clear();

        foreach (var (participantRequest, index) in request.Teilnehmer.Select((value, index) => (value, index)))
        {
            FahrtTeilnehmer? savedParticipant = null;
            Fahrgast? savedGuest = null;

            if (participantRequest.FahrgastId.HasValue)
            {
                savedGuest = await db.Fahrgaeste.FirstAsync(f => f.Id == participantRequest.FahrgastId.Value);
                savedGuest.LetzteNutzung = ride.Startzeit;

                savedParticipant = new FahrtTeilnehmer
                {
                    FahrgastId = savedGuest.Id,
                    Vorname = savedGuest.Vorname,
                    Nachname = savedGuest.Nachname,
                    Adresse = savedGuest.Adresse,
                    Telefonnummer = savedGuest.Telefonnummer,
                    IstTemporaer = false,
                    AlsStammgastGespeichert = false,
                };
            }
            else if (participantRequest.AlsStammgastSpeichern)
            {
                var stammgastAdresse = !string.IsNullOrWhiteSpace(participantRequest.Adresse)
                    ? participantRequest.Adresse.Trim()
                    : participantRequest.Abholadresse.Trim();

                savedGuest = new Fahrgast
                {
                    Vorname = participantRequest.Vorname.Trim(),
                    Nachname = participantRequest.Nachname.Trim(),
                    Adresse = stammgastAdresse,
                    Email = null,
                    Telefonnummer = string.IsNullOrWhiteSpace(participantRequest.Telefonnummer) ? null : participantRequest.Telefonnummer.Trim(),
                    Bemerkung = null,
                    AngelegtAm = DateTime.UtcNow,
                    GeaendertAm = null,
                    LetzteNutzung = ride.Startzeit,
                    Aktiv = true,
                    InitiativeId = targetInitiativeId,
                };

                db.Fahrgaeste.Add(savedGuest);

                savedParticipant = new FahrtTeilnehmer
                {
                    Fahrgast = savedGuest,
                    Vorname = savedGuest.Vorname,
                    Nachname = savedGuest.Nachname,
                    Adresse = stammgastAdresse,
                    Telefonnummer = savedGuest.Telefonnummer,
                    IstTemporaer = false,
                    AlsStammgastGespeichert = true,
                };
            }
            else
            {
                savedParticipant = new FahrtTeilnehmer
                {
                    FahrgastId = null,
                    Vorname = participantRequest.Vorname.Trim(),
                    Nachname = participantRequest.Nachname.Trim(),
                    Adresse = string.IsNullOrWhiteSpace(participantRequest.Adresse) ? null : participantRequest.Adresse.Trim(),
                    Telefonnummer = string.IsNullOrWhiteSpace(participantRequest.Telefonnummer) ? null : participantRequest.Telefonnummer.Trim(),
                    IstTemporaer = true,
                    AlsStammgastGespeichert = false,
                };
            }

            savedParticipant.HatBegleitperson = participantRequest.HatBegleitperson;
            savedParticipant.Hilfsmittel = string.IsNullOrWhiteSpace(participantRequest.Hilfsmittel)
                ? null
                : participantRequest.Hilfsmittel.Trim();
            ride.Teilnehmer.Add(savedParticipant);

            savedParticipant.Teilstrecken.AddRange(BuildLegs(ride, savedParticipant, savedGuest, participantRequest, index));
        }

        if (!existingRideId.HasValue)
        {
            db.Fahrten.Add(ride);
        }

        await db.SaveChangesAsync();

        return ride;
    }

    // The way there and, if given, the way back of one passenger. Both legs keep the link to the guest.
    private static IEnumerable<Teilstrecke> BuildLegs(
        Fahrten ride, FahrtTeilnehmer participant, Fahrgast? guest, CreateFahrtTeilnehmerDto request, int index)
    {
        var order = request.Reihenfolge ?? index + 1;
        yield return new Teilstrecke
        {
            Fahrt = ride,
            FahrtTeilnehmer = participant,
            Art = TeilstreckenArt.Hinfahrt,
            Abholadresse = request.Abholadresse.Trim(),
            Zieladresse = request.Zieladresse.Trim(),
            Startzeit = request.Startzeit,
            Terminzeit = request.Terminzeit,
            Endzeit = request.Endzeit,
            Reihenfolge = order,
            Status = request.Status,
            Fahrgast = guest,
            FahrgastId = guest != null && guest.Id > 0 ? guest.Id : null,
        };

        if (request.Rueckfahrt is not { } wayBack)
            yield break;

        yield return new Teilstrecke
        {
            Fahrt = ride,
            FahrtTeilnehmer = participant,
            Art = TeilstreckenArt.Rueckfahrt,
            Abholadresse = wayBack.Abholadresse?.Trim() ?? string.Empty,
            Zieladresse = wayBack.Zieladresse?.Trim() ?? string.Empty,
            Startzeit = wayBack.Startzeit,
            Endzeit = wayBack.Endzeit,
            Reihenfolge = order,
            Status = request.Status,
            Fahrgast = guest,
            FahrgastId = guest != null && guest.Id > 0 ? guest.Id : null,
        };
    }
}
