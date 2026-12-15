using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace BuergerbusAPI.Endpoints;

public static partial class FahrtenEndpoints
{
    private static bool IsRental(string? fahrttyp)
    => string.Equals(fahrttyp, "Vermietung", StringComparison.OrdinalIgnoreCase)
       || string.Equals(fahrttyp, "rental", StringComparison.OrdinalIgnoreCase);

    private static bool IsThemeRide(string? rideType)
        => string.Equals(rideType, "Themenfahrt", StringComparison.OrdinalIgnoreCase)
           || string.Equals(rideType, "theme", StringComparison.OrdinalIgnoreCase);

    private static bool IsRentalRide(string? rideType)
        => string.Equals(rideType, "Vermietung", StringComparison.OrdinalIgnoreCase)
           || string.Equals(rideType, "rental", StringComparison.OrdinalIgnoreCase);

    private static bool IsStandardRide(string? rideType)
        => !string.IsNullOrWhiteSpace(rideType)
           && rideType.Contains("standard", StringComparison.OrdinalIgnoreCase);

    private static bool IsCancelledRideStatus(string? status)
        => !string.IsNullOrWhiteSpace(status)
           && (
               status.Contains("storniert", StringComparison.OrdinalIgnoreCase)
               || status.Contains("cancelled", StringComparison.OrdinalIgnoreCase)
               || status.Contains("canceled", StringComparison.OrdinalIgnoreCase)
               || status.Contains("gelöscht", StringComparison.OrdinalIgnoreCase)
               || status.Contains("deleted", StringComparison.OrdinalIgnoreCase)
           );

    private static bool IsSavedRideStatus(string? status)
        => string.Equals(status, "Gespeichert", StringComparison.OrdinalIgnoreCase)
           || string.Equals(status, "Saved", StringComparison.OrdinalIgnoreCase);

    private static bool IsDraft(string? status)
        => IsSavedRideStatus(status)
           || string.Equals(status, "Entwurf", StringComparison.OrdinalIgnoreCase)
           || string.Equals(status, "Draft", StringComparison.OrdinalIgnoreCase);

    private static async Task<IResult?> ValidateRideWriteAsync(
        AppDbContext db,
        ClaimsPrincipal principal,
        FahrtMetaDto meta,
        List<CreateFahrtTeilnehmerDto> teilnehmer,
        RideTimeValidationService timeValidation,
        RideConflictService conflictService,
        int defaultDurationMinutes,
        int? ignoreRideId = null)
    {
        if (!AuthUtils.GetUserId(principal).HasValue)
            return Results.Unauthorized();

        if (!AuthUtils.CanManageRides(principal))
            return Results.Forbid();

        var isAdmin = AuthUtils.IsAdmin(principal);
        var userInitiativeId = AuthUtils.GetInitiativeId(principal);

        var targetInitiativeId = isAdmin && meta.InitiativeId.HasValue
            ? meta.InitiativeId.Value
            : userInitiativeId;

        if (!targetInitiativeId.HasValue)
            return Results.Forbid();

        var isRental =
            string.Equals(meta.Fahrttyp, "rental", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(meta.Fahrttyp, "Vermietung", StringComparison.OrdinalIgnoreCase);
        var isSaved = IsSavedRideStatus(meta.Status);

        var timeError = timeValidation.Validate(meta, teilnehmer, isSaved, isRental, defaultDurationMinutes);
        if (timeError is not null)
            return Results.BadRequest(timeError);

        if (teilnehmer.Any(p => p.Hilfsmittel?.Trim().Length > 200))
            return Results.BadRequest("Der Hinweis zum Hilfsmittel darf höchstens 200 Zeichen lang sein.");

        if (meta.FahrzeugId is int vehicleId)
            await RideOccupancyService.LockVehicleAsync(db, vehicleId);

        if (isSaved)
        {
            if (string.IsNullOrWhiteSpace(meta.Titel))
                return Results.BadRequest("Titel ist erforderlich.");

            if (!string.IsNullOrWhiteSpace(meta.Fahrttyp) &&
                !IsRentalRide(meta.Fahrttyp) &&
                !IsThemeRide(meta.Fahrttyp) &&
                !IsStandardRide(meta.Fahrttyp))
                return Results.BadRequest("Fahrttyp ist ungültig.");

            if (meta.FahrzeugId.HasValue)
            {
                var draftVehicle = await db.Fahrzeuge
                    .AsNoTracking()
                    .FirstOrDefaultAsync(f => f.Id == meta.FahrzeugId.Value);

                if (draftVehicle is null)
                    return Results.NotFound("Fahrzeug wurde nicht gefunden.");

                if (draftVehicle.InitiativeId != targetInitiativeId.Value)
                    return Results.Forbid();

                if (!draftVehicle.Aktiv)
                    return Results.BadRequest("Fahrzeug ist inaktiv.");

                if (!isRental && ExceedsCapacity(meta, teilnehmer, draftVehicle.Kapazitaet, defaultDurationMinutes))
                    return Results.BadRequest(CapacityError(draftVehicle.Kapazitaet));
            }

            if (meta.FahrerId.HasValue)
            {
                var draftDriver = await db.Fahrer
                    .Include(f => f.Benutzer)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(f => f.Id == meta.FahrerId.Value);

                if (draftDriver is null)
                    return Results.BadRequest("Bitte Fahrer aus der Liste auswählen oder das Feld leer lassen.");

                if (draftDriver.Benutzer?.InitiativeId != targetInitiativeId.Value)
                    return Results.BadRequest("Bitte Fahrer aus der Liste auswählen oder das Feld leer lassen.");

                if (!draftDriver.Aktiv)
                    return Results.BadRequest("Fahrer ist inaktiv.");
            }

            foreach (var participant in teilnehmer)
            {
                if (participant.FahrgastId.HasValue)
                {
                    var guest = await db.Fahrgaeste
                        .Include(f => f.Initiative)
                        .AsNoTracking()
                        .FirstOrDefaultAsync(f => f.Id == participant.FahrgastId.Value);

                    if (guest is null)
                        return Results.NotFound("Fahrgast wurde nicht gefunden.");

                    if (guest.InitiativeId != targetInitiativeId.Value)
                        return Results.BadRequest("Ein oder mehrere Fahrgäste gehören nicht zur Initiative dieser Fahrt.");
                }
            }

            return null;
        }

        // =========================
        // RENTAL EARLY EXIT LOGIC
        // =========================
        if (isRental)
        {
            if (string.IsNullOrWhiteSpace(meta.Titel))
                return Results.BadRequest("Titel ist erforderlich.");

            if (meta.Startzeit == default)
                return Results.BadRequest("Startzeit ist erforderlich.");

            //return null; // kein weiterer Check!
        }

        // =========================
        // NORMAL RIDES ONLY BELOW
        // =========================

        if (string.IsNullOrWhiteSpace(meta.Titel) && !isRental)
            return Results.BadRequest("Titel ist erforderlich.");

        if (string.IsNullOrWhiteSpace(meta.Zielort) && !isRental)
            return Results.BadRequest("Zielort ist erforderlich.");

        if (string.IsNullOrWhiteSpace(meta.Fahrttyp) && !isRental)
            return Results.BadRequest("Fahrttyp ist erforderlich.");

        if (teilnehmer.Count == 0 && !isRental)
            return Results.BadRequest("Mindestens ein Teilnehmer ist erforderlich.");

        if (!meta.FahrzeugId.HasValue)
            return Results.BadRequest("Ein Fahrzeug muss ausgewählt werden.");

        var vehicle = await db.Fahrzeuge
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == meta.FahrzeugId.Value);

        if (vehicle is null)
            return Results.NotFound("Fahrzeug wurde nicht gefunden.");

        if (vehicle.InitiativeId != targetInitiativeId.Value)
            return Results.Forbid();

        if (!vehicle.Aktiv)
            return Results.BadRequest("Fahrzeug ist inaktiv.");

        if (!isRental && ExceedsCapacity(meta, teilnehmer, vehicle.Kapazitaet, defaultDurationMinutes))
            return Results.BadRequest(CapacityError(vehicle.Kapazitaet));

        var requestedFahrerId = meta.FahrerId;

        if (requestedFahrerId.HasValue)
        {
            var driver = await db.Fahrer
                .Include(f => f.Benutzer)
                .AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == requestedFahrerId.Value);

            if (driver is null)
                return Results.BadRequest("Bitte Fahrer aus der Liste auswählen oder das Feld leer lassen.");

            if (driver.Benutzer?.InitiativeId != targetInitiativeId.Value)
                return Results.BadRequest("Bitte Fahrer aus der Liste auswählen oder das Feld leer lassen.");

            if (!driver.Aktiv)
                return Results.BadRequest("Fahrer ist inaktiv.");
        }

        var conflictError = await conflictService.ValidateAsync(meta, targetInitiativeId.Value, ignoreRideId, isRental,
            teilnehmer.SelectMany(RideLegTimes.Of));
        if (conflictError is not null)
            return Results.Conflict(conflictError);

        foreach (var participant in teilnehmer)
        {
            if (string.IsNullOrWhiteSpace(participant.Vorname) ||
                string.IsNullOrWhiteSpace(participant.Nachname))
                return Results.BadRequest("Teilnehmer benötigen Vorname und Nachname.");

            if (string.IsNullOrWhiteSpace(participant.Abholadresse))
                return Results.BadRequest("Teilnehmer benötigen eine Abholadresse.");

            if (string.IsNullOrWhiteSpace(participant.Zieladresse))
                return Results.BadRequest("Teilnehmer benötigen eine Zieladresse.");

            if (participant.Rueckfahrt is { } wayBack &&
                (string.IsNullOrWhiteSpace(wayBack.Abholadresse) || string.IsNullOrWhiteSpace(wayBack.Zieladresse)))
                return Results.BadRequest("Für eine Rückfahrt werden Abholort und Ziel benötigt.");

            if (participant.AlsStammgastSpeichern &&
                string.IsNullOrWhiteSpace(participant.Adresse) &&
                string.IsNullOrWhiteSpace(participant.Abholadresse))
                return Results.BadRequest("Adresse ist erforderlich, wenn der Teilnehmer als Stammgast gespeichert werden soll.");

            if (participant.FahrgastId.HasValue)
            {
                var guest = await db.Fahrgaeste
                    .Include(f => f.Initiative)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(f => f.Id == participant.FahrgastId.Value);

                if (guest is null)
                    return Results.NotFound("Fahrgast wurde nicht gefunden.");

                if (guest.InitiativeId != targetInitiativeId.Value)
                    return Results.BadRequest("Ein oder mehrere Fahrgäste gehören nicht zur Initiative dieser Fahrt.");
            }
        }

        return null;
    }

    private static bool ExceedsCapacity(FahrtMetaDto ride, List<CreateFahrtTeilnehmerDto> participants,
        int capacity, int defaultDurationMinutes)
    {
        if (ride.Startzeit == default)
            return false;

        var end = RideTimes.PlannedEnd(ride.Startzeit, ride.Endzeit, participants.SelectMany(RideLegTimes.Of), defaultDurationMinutes);
        return end > ride.Startzeit &&
            RideOccupancyService.Calculate(ride.Startzeit, end, capacity, participants.SelectMany(p =>
                RideOccupancyService.SeatIntervals(RideLegTimes.Of(p), p.HatBegleitperson, ride.Startzeit, end)))
                .MaximaleBelegung > capacity;
    }

    private static string CapacityError(int capacity) =>
        $"Auf mindestens einem Fahrtabschnitt sind mehr als {capacity} Fahrgastplätze belegt.";
}
