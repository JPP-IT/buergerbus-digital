using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Endpoints;

public static partial class FahrtenEndpoints
{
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

    private static IEnumerable<RideLegTimes> Times(FahrtTeilnehmer passenger) => RideLegTimes.Of(passenger)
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
