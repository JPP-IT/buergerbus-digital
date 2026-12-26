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

        foreach (var participant in teilnehmer)
        {
            var refusal = await ValidatePassengerAsync(db, participant, existing, isDraft: false, targetInitiativeId.Value);
            if (refusal is not null)
                return refusal;
        }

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

    // For a passenger who is added or changed without the rest of the ride.
    private static async Task<IResult?> ValidateOnePassengerAsync(
        AppDbContext db,
        Fahrten ride,
        FahrtTeilnehmer? passenger,
        CreateFahrtTeilnehmerDto request,
        RideTimeValidationService timeValidation,
        RideConflictService conflictService,
        SystemSettingsService settings,
        bool confirmOverlaps)
    {
        if (IsRentalRide(ride.Fahrttyp))
            return Results.BadRequest(RentalHasNoPassengers);

        if (passenger is null && ride.Teilnehmer.Count >= MaxPassengers)
            return Results.BadRequest(TooManyPassengers);

        var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
        var isDraft = IsDraft(ride.Status);
        // The same rules as for the whole ride, with the times the ride has. Older rides can have an end before the start.
        var meta = new FahrtMetaDto(ride.Titel, ride.Datum, ride.DatumBis, ride.Zielort, ride.Fahrttyp, ride.Startzeit,
            ride.Endzeit > ride.Startzeit ? ride.Endzeit : null, ride.Bemerkung, ride.Status, ride.FahrerId, ride.FahrzeugId, ride.InitiativeId, ride.Tour);
        var others = ride.Teilnehmer.Where(other => other != passenger).ToList();
        var otherLegs = others.SelectMany(other => other.Teilstrecken).Select(RideLegTimes.Of).ToList();
        var inputError = CheckRideInput(meta, [request], ride)
            ?? timeValidation.ValidatePassenger(meta, request, otherLegs, isDraft, defaultDuration);
        if (inputError is not null)
            return Results.BadRequest(inputError);

        if (request.FahrgastId.HasValue && others.Any(other => other.FahrgastId == request.FahrgastId))
            return Results.BadRequest(RegularPassengerOnlyOnce);

        var overlaps = new List<RideOverlapDto>();
        // A new phone number needs no seat.
        var planned = PlannedPassenger(request, passenger);
        if (!(passenger is not null && HasSameSeats(passenger, planned)) && ride.FahrzeugId is int vehicleId)
        {
            await RideOccupancyService.LockVehicleAsync(db, vehicleId);

            // The vehicle may have been moved to another initiative since.
            var seats = await db.Fahrzeuge.AcrossInitiatives().Where(vehicle => vehicle.Id == vehicleId).Select(vehicle => (int)vehicle.Kapazitaet).SingleAsync();
            if (ExceedsCapacity(With([.. others, planned]), With(ride.Teilnehmer), seats, defaultDuration))
                return Results.BadRequest(CapacityError(seats));

            if (!isDraft && !IsCancelledRideStatus(ride.Status))
            {
                // Without a stated end the passengers decide how long the vehicle and the driver are needed.
                var legs = otherLegs.Concat(planned.Teilstrecken.Select(RideLegTimes.Of)).ToList();
                if (meta.Endzeit is null && RideTimes.PlannedEnd(meta.Startzeit, null, legs, defaultDuration) > PlannedEndOf(ride, defaultDuration))
                {
                    if (ride.FahrerId is int driverId)
                        await RideOccupancyService.LockDriverAsync(db, driverId);

                    overlaps.AddRange(await conflictService.FindAsync(meta, ride.InitiativeId, ride.Id, isRental: false, legs));
                }

                overlaps.AddRange(await conflictService.FindTourSeatsAsync(meta, ride.InitiativeId, ride.Id, [.. others, planned], seats));
            }

            Fahrten With(IEnumerable<FahrtTeilnehmer> passengers) => new()
            {
                Fahrttyp = ride.Fahrttyp, Startzeit = ride.Startzeit, Endzeit = meta.Endzeit, Teilnehmer = [.. passengers]
            };
        }

        return await ValidatePassengerAsync(db, request with { Id = passenger?.Id }, ride, isDraft, ride.InitiativeId)
            ?? OverlapRefusal(overlaps, confirmOverlaps);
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

        if (request.Hinweise?.Trim().Length > Fahrgast.MaxHinweiseLength)
            return Results.BadRequest($"Die Hinweise dürfen höchstens {Fahrgast.MaxHinweiseLength} Zeichen lang sein.");

        var way = stored is null ? null : FirstSegment(stored);
        var back = stored is null ? null : WayBack(stored);
        var tooLong = InputRules.RejectLength("Vorname", request.Vorname, InputRules.TextLength, stored?.Vorname)
            ?? InputRules.RejectLength("Nachname", request.Nachname, InputRules.TextLength, stored?.Nachname)
            ?? InputRules.RejectLength("Adresse", request.Adresse, InputRules.TextLength, stored?.Adresse)
            ?? InputRules.RejectLength("Telefonnummer", request.Telefonnummer, InputRules.TextLength, stored?.Telefonnummer)
            ?? InputRules.RejectLength("Festnetznummer", request.Festnetznummer, InputRules.TextLength, stored?.Festnetznummer)
            ?? InputRules.RejectLength("Handynummer", request.Handynummer, InputRules.TextLength, stored?.Handynummer)
            ?? InputRules.RejectLength("Abholadresse", request.Abholadresse, InputRules.TextLength, way?.Abholadresse)
            ?? InputRules.RejectLength("Zieladresse", request.Zieladresse, InputRules.TextLength, way?.Zieladresse)
            ?? InputRules.RejectLength("Status", request.Status, InputRules.TextLength, way?.Status)
            ?? InputRules.RejectLength("Abholadresse der Rückfahrt", request.Rueckfahrt?.Abholadresse, InputRules.TextLength, back?.Abholadresse)
            ?? InputRules.RejectLength("Zieladresse der Rückfahrt", request.Rueckfahrt?.Zieladresse, InputRules.TextLength, back?.Zieladresse);
        if (tooLong is not null)
            return Results.BadRequest(tooLong);

        if (!isDraft)
        {
            // Deleting a regular passenger empties the addresses in the rides. What was already empty in a
            // published ride may stay so.
            var accepted = isSamePerson && !IsDraft(ride!.Status) ? stored : null;
            var segment = accepted is null ? null : way;
            var wayBack = accepted is null ? null : back;
            bool IsMissing(string? sent, string? before)
                => string.IsNullOrWhiteSpace(sent) && (accepted is null || !string.IsNullOrWhiteSpace(before));
            // A way back that is new needs both places.
            bool IsMissingOnWayBack(string? sent, string? before)
                => string.IsNullOrWhiteSpace(sent) && (wayBack is null || !string.IsNullOrWhiteSpace(before));

            if (IsMissing(request.Vorname, accepted?.Vorname) || IsMissing(request.Nachname, accepted?.Nachname))
                return Results.BadRequest("Teilnehmer benötigen Vorname und Nachname.");

            if (IsMissing(request.Abholadresse, segment?.Abholadresse))
                return Results.BadRequest("Teilnehmer benötigen eine Abholadresse.");

            if (IsMissing(request.Zieladresse, segment?.Zieladresse))
                return Results.BadRequest("Teilnehmer benötigen eine Zieladresse.");

            if (request.Rueckfahrt is { } requested
                && (IsMissingOnWayBack(requested.Abholadresse, wayBack?.Abholadresse) || IsMissingOnWayBack(requested.Zieladresse, wayBack?.Zieladresse)))
                return Results.BadRequest("Für eine Rückfahrt werden Abholort und Ziel benötigt.");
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

    // Only for counting seats. The request has the way there and back; further route segments of older rides
    // stay as they are stored.
    private static FahrtTeilnehmer PlannedPassenger(CreateFahrtTeilnehmerDto request, FahrtTeilnehmer? stored)
    {
        var further = stored is null ? [] : FurtherSegments(stored).Select(RideLegTimes.Of);
        return new()
        {
            HatBegleitperson = request.HatBegleitperson,
            Teilstrecken = [.. RideLegTimes.Of(request).Concat(further).Select(times => new Teilstrecke
            {
                Abholadresse = string.Empty, Zieladresse = string.Empty,
                Startzeit = times.Abholung, Terminzeit = times.Termin, Endzeit = times.Ausstieg
            })]
        };
    }

    // Whether a changed passenger still takes the same seats at the same times.
    private static bool HasSameSeats(FahrtTeilnehmer stored, FahrtTeilnehmer planned)
        => stored.HatBegleitperson == planned.HatBegleitperson
            && Times(stored).SequenceEqual(Times(planned));

    // The same for all passengers of a ride, in any order.
    private static bool HasSameSeats(Fahrten stored, Fahrten planned)
    {
        static IEnumerable<string> Seats(Fahrten ride)
            => ride.Teilnehmer.Select(passenger => $"{passenger.HatBegleitperson}|{string.Join(';', Times(passenger))}").Order(StringComparer.Ordinal);

        return Seats(stored).SequenceEqual(Seats(planned));
    }

    private static IEnumerable<RideLegTimes> Times(FahrtTeilnehmer passenger) => passenger.Teilstrecken.Select(RideLegTimes.Of)
        .OrderBy(times => times.Abholung).ThenBy(times => times.Termin).ThenBy(times => times.Ausstieg);

    private static DateTime PlannedEndOf(Fahrten ride, int defaultDurationMinutes)
        => RideTimes.PlannedEnd(ride, ride.Teilnehmer.SelectMany(passenger => passenger.Teilstrecken), defaultDurationMinutes);

    // A ride that has had more passengers than seats before may keep them, but not get more at any time.
    private static bool ExceedsCapacity(Fahrten planned, Fahrten? accepted, int capacity, int defaultDurationMinutes)
    {
        var before = accepted is null ? null : RideOccupancyService.ForRide(accepted, capacity, defaultDurationMinutes)?.Abschnitte;
        return RideOccupancyService.ForRide(planned, capacity, defaultDurationMinutes)?.Abschnitte
            .Any(section => section.Belegt > capacity && !WasTaken(section)) == true;

        bool WasTaken(FahrtAbschnittDto section) => before is not null
            && before[0].Startzeit <= section.Startzeit && before[^1].Endzeit >= section.Endzeit
            && before.Where(earlier => earlier.Startzeit < section.Endzeit && earlier.Endzeit > section.Startzeit).All(earlier => earlier.Belegt >= section.Belegt);
    }

    private static string CapacityError(int capacity) =>
        $"Auf mindestens einem Fahrtabschnitt sind mehr als {capacity} Fahrgastplätze belegt.";
}
