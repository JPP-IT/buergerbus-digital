using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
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
        Fahrten? existing = null)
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

        // What was already accepted in a published ride is checked again only if it changes.
        var published = existing is null || IsDraft(existing.Status) || IsCancelledRideStatus(existing.Status) ? null : existing;
        var isSameVehicle = published is not null && published.FahrzeugId == meta.FahrzeugId;
        var isSameDriver = published is not null && published.FahrerId == meta.FahrerId;

        var timeError = timeValidation.Validate(meta, teilnehmer, isSaved, isRental, defaultDurationMinutes);
        if (timeError is not null)
            return Results.BadRequest(timeError);

        if (isRental && teilnehmer.Count > 0)
            return Results.BadRequest(RentalHasNoPassengers);

        var knownIds = teilnehmer.Where(participant => participant.Id.HasValue).Select(participant => participant.Id!.Value).ToList();
        if (knownIds.Distinct().Count() < knownIds.Count)
            return Results.BadRequest("Ein Fahrgast ist doppelt angegeben.");

        if (knownIds.Any(id => existing?.Teilnehmer.Any(participant => participant.Id == id) != true))
            return Results.Conflict("Die Fahrt wurde inzwischen geändert. Bitte schließe das Formular und öffne die Fahrt neu.");

        var regularIds = teilnehmer.Where(participant => participant.FahrgastId.HasValue).Select(participant => participant.FahrgastId!.Value).ToList();
        if (regularIds.Distinct().Count() < regularIds.Count)
            return Results.BadRequest(RegularPassengerOnlyOnce);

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
                var refusal = await ValidatePassengerAsync(db, participant, existing, isDraft: true, targetInitiativeId.Value);
                if (refusal is not null)
                    return refusal;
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

        // Before the destination, which the form takes from the passengers.
        if (teilnehmer.Count == 0 && !isRental)
            return Results.BadRequest("Mindestens ein Teilnehmer ist erforderlich.");

        if (string.IsNullOrWhiteSpace(meta.Zielort) && !isRental)
            return Results.BadRequest("Zielort ist erforderlich.");

        if (string.IsNullOrWhiteSpace(meta.Fahrttyp) && !isRental)
            return Results.BadRequest("Fahrttyp ist erforderlich.");

        if (!meta.FahrzeugId.HasValue)
            return Results.BadRequest("Ein Fahrzeug muss ausgewählt werden.");

        var vehicle = await db.Fahrzeuge
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == meta.FahrzeugId.Value);

        if (vehicle is null)
            return Results.NotFound("Fahrzeug wurde nicht gefunden.");

        if (vehicle.InitiativeId != targetInitiativeId.Value)
            return Results.Forbid();

        if (!isSameVehicle && !vehicle.Aktiv)
            return Results.BadRequest("Fahrzeug ist inaktiv.");

        if (!isRental && ExceedsCapacity(meta, teilnehmer, vehicle.Kapazitaet, defaultDurationMinutes, isSameVehicle ? published : null))
            return Results.BadRequest(CapacityError(vehicle.Kapazitaet));

        var requestedFahrerId = meta.FahrerId;

        if (requestedFahrerId.HasValue && !isSameDriver)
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

        var isSamePlan = isSameVehicle && isSameDriver && IsRentalRide(published!.Fahrttyp) == isRental
            && published.Startzeit == meta.Startzeit && published.Endzeit == meta.Endzeit && published.DatumBis == meta.DatumBis;
        var conflictError = isSamePlan ? null : await conflictService.ValidateAsync(meta, targetInitiativeId.Value, existing?.Id, isRental);
        if (conflictError is not null)
            return Results.Conflict(conflictError);

        foreach (var participant in teilnehmer)
        {
            var refusal = await ValidatePassengerAsync(db, participant, existing, isDraft: false, targetInitiativeId.Value);
            if (refusal is not null)
                return refusal;
        }

        return null;
    }

    private const string RentalHasNoPassengers = "Eine Vermietung hat keine Fahrgäste.";
    private const string RegularPassengerOnlyOnce = "Derselbe Stammgast kann in einer Fahrt nur einmal mitfahren.";

    // For a passenger who is added or changed without the rest of the ride.
    private static async Task<IResult?> ValidateOnePassengerAsync(
        AppDbContext db,
        Fahrten ride,
        FahrtTeilnehmer? passenger,
        CreateFahrtTeilnehmerDto request,
        RideTimeValidationService timeValidation,
        SystemSettingsService settings)
    {
        if (IsRentalRide(ride.Fahrttyp))
            return Results.BadRequest(RentalHasNoPassengers);

        var timeError = timeValidation.ValidateParticipant(ride.Startzeit, PlannedEnd(ride.Startzeit, ride.Endzeit), request);
        if (timeError is not null)
            return Results.BadRequest(timeError);

        if (request.FahrgastId.HasValue && ride.Teilnehmer.Any(other => other != passenger && other.FahrgastId == request.FahrgastId))
            return Results.BadRequest(RegularPassengerOnlyOnce);

        if (ride.FahrzeugId is int vehicleId)
        {
            await RideOccupancyService.LockVehicleAsync(db, vehicleId);

            // The vehicle may have been moved to another initiative since.
            var seats = await db.Fahrzeuge.AcrossInitiatives().Where(vehicle => vehicle.Id == vehicleId).Select(vehicle => (int)vehicle.Kapazitaet).SingleAsync();
            var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
            var changed = new FahrtTeilnehmer
            {
                HatBegleitperson = request.HatBegleitperson,
                Teilstrecken = [new Teilstrecke { Abholadresse = string.Empty, Zieladresse = string.Empty, Startzeit = request.Startzeit, Endzeit = request.Endzeit }]
            };
            var occupied = MaximumOccupancy([.. ride.Teilnehmer.Where(other => other != passenger), changed]);
            if (occupied > seats && !(occupied <= MaximumOccupancy(ride.Teilnehmer)))
                return Results.BadRequest(CapacityError(seats));

            int? MaximumOccupancy(IEnumerable<FahrtTeilnehmer> passengers) => RideOccupancyService.ForRide(new Fahrten
            {
                Fahrttyp = ride.Fahrttyp, Startzeit = ride.Startzeit, Endzeit = ride.Endzeit, Teilnehmer = [.. passengers]
            }, seats, defaultDuration)?.MaximaleBelegung;
        }

        return await ValidatePassengerAsync(db, request with { Id = passenger?.Id }, ride, IsDraft(ride.Status), ride.InitiativeId);
    }

    private static async Task<IResult?> ValidatePassengerAsync(
        AppDbContext db,
        CreateFahrtTeilnehmerDto request,
        Fahrten? ride,
        bool isDraft,
        int initiativeId)
    {
        var stored = request.Id.HasValue ? ride?.Teilnehmer.SingleOrDefault(passenger => passenger.Id == request.Id) : null;
        var isSamePerson = stored is not null && IsSamePerson(stored, request);

        // An older form still has the name that was deleted in the meantime.
        if (stored?.AnonymisiertAm is not null && !isSamePerson)
            return Results.Conflict("Die Daten dieses Fahrgasts wurden inzwischen gelöscht. Bitte öffne die Fahrt neu. Für eine andere Person entferne die Zeile und füge einen neuen Fahrgast hinzu.");

        if (request.Hilfsmittel?.Trim().Length > 200)
            return Results.BadRequest("Der Hinweis zum Hilfsmittel darf höchstens 200 Zeichen lang sein.");

        if (!isDraft)
        {
            // Deleting a regular passenger empties the addresses in the rides. What was already empty in a
            // published ride may stay so.
            var accepted = isSamePerson && !IsDraft(ride!.Status) ? stored : null;
            var segment = accepted is null ? null : FirstSegment(accepted);
            bool IsMissing(string? sent, string? before)
                => string.IsNullOrWhiteSpace(sent) && (accepted is null || !string.IsNullOrWhiteSpace(before));

            if (IsMissing(request.Vorname, accepted?.Vorname) || IsMissing(request.Nachname, accepted?.Nachname))
                return Results.BadRequest("Teilnehmer benötigen Vorname und Nachname.");

            if (IsMissing(request.Abholadresse, segment?.Abholadresse))
                return Results.BadRequest("Teilnehmer benötigen eine Abholadresse.");

            if (IsMissing(request.Zieladresse, segment?.Zieladresse))
                return Results.BadRequest("Teilnehmer benötigen eine Zieladresse.");
        }

        // The master data of somebody who stays the same is not needed. It may even belong to another initiative by now.
        if (!request.FahrgastId.HasValue || isSamePerson)
            return null;

        var regular = await db.Fahrgaeste
            .AsNoTracking()
            .FirstOrDefaultAsync(passenger => passenger.Id == request.FahrgastId.Value);

        if (regular is null)
            return Results.NotFound("Fahrgast wurde nicht gefunden.");

        if (regular.InitiativeId != initiativeId)
            return Results.BadRequest("Ein oder mehrere Fahrgäste gehören nicht zur Initiative dieser Fahrt.");

        // Also refuses an older form that still has the data of somebody who was deleted in the meantime.
        return regular.Aktiv ? null : Results.Conflict("Dieser Stammgast ist nicht mehr aktiv. Bitte lade die Seite neu.");
    }

    // A ride that has had more passengers than seats before may keep them, but not get more.
    private static bool ExceedsCapacity(FahrtMetaDto ride, List<CreateFahrtTeilnehmerDto> participants,
        int capacity, int defaultDurationMinutes, Fahrten? accepted = null)
    {
        if (ride.Startzeit == default)
            return false;

        var occupied = RideOccupancyService.Calculate(ride.Startzeit,
            RideOccupancyService.EffectiveEnd(ride.Startzeit, ride.Endzeit, defaultDurationMinutes), capacity,
            participants.Select(p => new RideOccupancyInterval(p.Startzeit, p.Endzeit, p.HatBegleitperson))).MaximaleBelegung;
        var before = accepted is null ? null : RideOccupancyService.ForRide(accepted, capacity, defaultDurationMinutes);
        return occupied > capacity && !(occupied <= before?.MaximaleBelegung);
    }

    private static string CapacityError(int capacity) =>
        $"Auf mindestens einem Fahrtabschnitt sind mehr als {capacity} Fahrgastplätze belegt.";
}
