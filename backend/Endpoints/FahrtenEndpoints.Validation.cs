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
        List<RideOverlapDto> overlaps,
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

        // Otherwise the vehicle tells, which a draft can do without.
        if (meta.InitiativeId.HasValue && isAdmin && !await db.Initiativen.AnyAsync(initiative => initiative.Id == targetInitiativeId))
            return Results.NotFound("Initiative wurde nicht gefunden.");

        // What was already accepted in a published ride is checked again only if it changes. A ride that is over and gets
        // a later time is planned anew.
        var localNow = RideTimes.LocalNow();
        var published = existing is null || IsDraft(existing.Status) || IsCancelledRideStatus(existing.Status)
            || (meta.Startzeit > localNow && EndOf(existing, defaultDurationMinutes) <= localNow) ? null : existing;
        var isSameVehicle = published is not null && published.FahrzeugId == meta.FahrzeugId;
        var isSameDriver = published is not null && published.FahrerId == meta.FahrerId;

        var inputError = CheckRideInput(meta, teilnehmer, existing)
            ?? timeValidation.Validate(meta, teilnehmer, isSaved, isRental, defaultDurationMinutes);
        if (inputError is not null)
            return Results.BadRequest(inputError);

        if (meta.Tour?.Trim().Length > MaxTourLength)
            return Results.BadRequest(TourTooLong);

        if (HasTooManyPassengers(teilnehmer.Count, existing?.Teilnehmer.Count ?? 0))
            return Results.BadRequest(TooManyPassengers);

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

        if (meta.FahrerId is int driverId)
            await RideOccupancyService.LockDriverAsync(db, driverId);

        var planned = new Fahrten
        {
            Fahrttyp = meta.Fahrttyp, Startzeit = meta.Startzeit, Endzeit = meta.Endzeit,
            Teilnehmer = [.. teilnehmer.Select(participant => PlannedPassenger(participant, existing?.Teilnehmer.SingleOrDefault(stored => stored.Id == participant.Id)))]
        };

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

                if (!isRental && ExceedsCapacity(planned, existing?.FahrzeugId == meta.FahrzeugId ? existing : null, draftVehicle.Kapazitaet, defaultDurationMinutes))
                    return Results.BadRequest(CapacityError(draftVehicle.Kapazitaet));
            }

            if (meta.FahrerId.HasValue)
            {
                var draftDriver = await db.Fahrer
                    .Include(f => f.Benutzer!.BenutzerRollen).ThenInclude(role => role.Rolle)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(f => f.Id == meta.FahrerId.Value);

                if (draftDriver is null)
                    return Results.BadRequest("Bitte Fahrer aus der Liste auswählen oder das Feld leer lassen.");

                if (draftDriver.Benutzer?.InitiativeId != targetInitiativeId.Value)
                    return Results.BadRequest("Bitte Fahrer aus der Liste auswählen oder das Feld leer lassen.");

                if (!CanDrive(draftDriver))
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

        // Before the seats: a row that is still empty is not one passenger too many.
        foreach (var participant in teilnehmer)
        {
            var refusal = await ValidatePassengerAsync(db, participant, existing, isDraft: false, targetInitiativeId.Value);
            if (refusal is not null)
                return refusal;
        }

        if (!isRental && ExceedsCapacity(planned, isSameVehicle ? published : null, vehicle.Kapazitaet, defaultDurationMinutes))
            return Results.BadRequest(CapacityError(vehicle.Kapazitaet));

        var requestedFahrerId = meta.FahrerId;

        if (requestedFahrerId.HasValue && !isSameDriver)
        {
            var driver = await db.Fahrer
                .Include(f => f.Benutzer!.BenutzerRollen).ThenInclude(role => role.Rolle)
                .AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == requestedFahrerId.Value);

            if (driver is null)
                return Results.BadRequest("Bitte Fahrer aus der Liste auswählen oder das Feld leer lassen.");

            if (driver.Benutzer?.InitiativeId != targetInitiativeId.Value)
                return Results.BadRequest("Bitte Fahrer aus der Liste auswählen oder das Feld leer lassen.");

            if (!CanDrive(driver))
                return Results.BadRequest("Fahrer ist inaktiv.");
        }

        // A published ride that keeps its vehicle, driver, tour and time keeps an overlap it already had.
        var isSamePlan = isSameVehicle && isSameDriver && IsRentalRide(published!.Fahrttyp) == isRental
            && string.Equals(RideConflictService.NormalizeTour(published.Tour), isRental ? null : RideConflictService.NormalizeTour(meta.Tour), StringComparison.OrdinalIgnoreCase)
            && published.Startzeit == meta.Startzeit && published.Endzeit == meta.Endzeit && published.DatumBis == meta.DatumBis
            && PlannedEndOf(published, defaultDurationMinutes) == RideTimes.PlannedEnd(meta.Startzeit, meta.Endzeit, teilnehmer.SelectMany(RideLegTimes.Of), defaultDurationMinutes);
        // Overlaps do not prevent saving, see OverlapRefusal.
        if (!isSamePlan)
            overlaps.AddRange(await conflictService.FindAsync(meta, targetInitiativeId.Value, existing?.Id, isRental,
                teilnehmer.SelectMany(RideLegTimes.Of)));
        // The rides of a tour share the seats of the vehicle. They change with the plan and with the passengers.
        if (!isRental && !(isSamePlan && HasSameSeats(published!, planned)))
            overlaps.AddRange(await conflictService.FindTourSeatsAsync(meta, targetInitiativeId.Value, existing?.Id, planned.Teilnehmer, vehicle.Kapazitaet));

        return null;
    }

    // The profile follows the account. Older data can still hold an active one of somebody who cannot drive anymore.
    private static bool CanDrive(Fahrer driver)
        => driver.Aktiv && driver.Benutzer is { Aktiv: true } account && account.BenutzerRollen.Any(role => role.Rolle?.Rollenname == AuthUtils.FahrerRole);

    private static IResult? RefuseIncomplete(FahrtMetaDto? ride, List<CreateFahrtTeilnehmerDto>? passengers)
        => ride is null || passengers is null || passengers.Any(passenger => passenger is null) ? Results.BadRequest(InputRules.Incomplete) : null;

    private const string DatesOfRide = "Fahrten sind nur zwischen 2020 und 2100 möglich. Bitte prüfe das Datum.";

    // Before anything is calculated with the dates.
    private static string? CheckRideInput(FahrtMetaDto meta, List<CreateFahrtTeilnehmerDto> passengers, Fahrten? existing)
    {
        // A ride from before these limits keeps its dates, also for a time that is added or changed.
        DateTime?[] known = existing is null ? []
            : [existing.Datum.Date, RideTimes.EndOfDay(existing.Datum).Date, existing.DatumBis?.Date, existing.Startzeit.Date, existing.Endzeit?.Date];
        bool IsWrong(DateTime? date) => InputRules.IsFarAway(date) && !known.Contains(date?.Date);

        if (new[] { meta.Datum, meta.DatumBis, meta.Startzeit, meta.Endzeit }.Any(IsWrong)
            || passengers.SelectMany(RideLegTimes.Of).SelectMany(leg => new[] { leg.Abholung, leg.Termin, leg.Ausstieg }).Any(IsWrong))
            return DatesOfRide;

        return InputRules.RejectLength("Titel", meta.Titel, InputRules.TextLength, existing?.Titel)
            ?? InputRules.RejectLength("Ziel", meta.Zielort, InputRules.TextLength, existing?.Zielort)
            ?? InputRules.RejectLength("Fahrttyp", meta.Fahrttyp, InputRules.TextLength, existing?.Fahrttyp)
            ?? InputRules.RejectLength("Bemerkungen", meta.Bemerkung, InputRules.RemarkLength, existing?.Bemerkung);
    }

    private const int MaxPassengers = 50;
    private static readonly string TooManyPassengers = $"Eine Fahrt kann höchstens {MaxPassengers} Fahrgäste haben.";

    // A ride from before the limit can keep its passengers, but not get more.
    private static bool HasTooManyPassengers(int planned, int before) => planned > MaxPassengers && planned > before;

    // The same before anything is locked, because every regular passenger in the request would be locked.
    private static async Task<IResult?> RefuseTooManyPassengersAsync(AppDbContext db, int rideId, int planned)
        => planned > MaxPassengers && HasTooManyPassengers(planned, await db.FahrtTeilnehmer.CountAsync(passenger => passenger.FahrtId == rideId))
            ? Results.BadRequest(TooManyPassengers)
            : null;

    private const string RentalHasNoPassengers = "Eine Vermietung hat keine Fahrgäste.";
    private const int MaxTourLength = 60;
    private const string TourTooLong = "Der Name der Tour darf höchstens 60 Zeichen lang sein.";

    // Overlaps are allowed (F09). Without the confirmation of the planner nothing is saved and the answer lists
    // them, so the form can ask before saving.
    private static IResult? OverlapRefusal(IReadOnlyCollection<RideOverlapDto> overlaps, bool confirmed, string? summary = null)
        => overlaps.Count == 0 || confirmed ? null : Results.Problem(
            detail: summary ?? RideConflictService.Summary(overlaps),
            statusCode: StatusCodes.Status409Conflict,
            title: "Mögliche Überschneidung",
            extensions: new Dictionary<string, object?> { [OverlapsKey] = overlaps });

    private const string OverlapsKey = "ueberschneidungen";
    private const string RegularPassengerOnlyOnce = "Derselbe Stammgast kann in einer Fahrt nur einmal mitfahren.";
}
