using BuergerbusAPI.DTOs;

namespace BuergerbusAPI.Services;

/// <summary>
/// Central, server-side validation of the times of a ride. The departure (Startzeit) begins the ride, every
/// passenger has a pickup, an optional appointment or arrival time and an optional drop-off, and may have a
/// way back with its own pickup. The end of the ride is optional.
/// </summary>
public sealed class RideTimeValidationService
{
    public string? Validate(FahrtMetaDto ride, IEnumerable<CreateFahrtTeilnehmerDto> participants, bool isDraft, bool isRental, int defaultDurationMinutes)
    {
        var participantList = participants.ToList();

        if (ride.Datum == default)
            return "Fahrtdatum ist erforderlich.";

        if (ride.DatumBis.HasValue && ride.DatumBis.Value.Date < ride.Datum.Date)
            return "Das Enddatum darf nicht vor dem Fahrtdatum liegen.";

        // Drafts may be incomplete, but entered values must never contradict each other.
        if (ride.Startzeit == default)
            return isDraft ? null : "Abfahrtszeit ist erforderlich.";

        var skippedTime = new[] { ride.Startzeit, ride.Endzeit }
            .Concat(participantList.SelectMany(p => RideLegTimes.Of(p).SelectMany(leg => new[] { leg.Abholung, leg.Termin, leg.Ausstieg })))
            .FirstOrDefault(time => time.HasValue && RideTimes.IsSkippedByClockChange(time.Value));
        if (skippedTime is { } skipped)
            return SkippedTimeError(skipped);

        if (ride.Endzeit.HasValue && ride.Endzeit.Value <= ride.Startzeit)
            return "Die Endzeit muss nach der Abfahrtszeit liegen.";

        if (!isRental && ride.Startzeit.Date != ride.Datum.Date)
            return "Die Abfahrtszeit muss am Fahrtdatum liegen.";

        // A ride may run past midnight, but not beyond the following day.
        var latestTime = RideTimes.EndOfDay(RideTimes.EndOfDay(ride.Datum));
        if (ride.Endzeit.HasValue && !isRental && ride.Endzeit.Value >= latestTime)
            return "Die Endzeit liegt außerhalb des zulässigen Fahrtdatums.";

        var plannedEnd = isRental
            ? ride.Endzeit
            : RideTimes.PlannedEnd(ride.Startzeit, ride.Endzeit, participantList.SelectMany(RideLegTimes.Of), defaultDurationMinutes);

        foreach (var participant in participantList)
        {
            var error = ValidateParticipant(ride, participant, isDraft, isRental, plannedEnd, latestTime);
            if (error is not null)
                return error;
        }

        return null;
    }

    /// <summary>
    /// For one passenger who is added or changed without the rest of the ride. The ride keeps its times; the
    /// other passengers count only for the planned end of a ride without a stated end.
    /// </summary>
    public string? ValidatePassenger(
        FahrtMetaDto ride, CreateFahrtTeilnehmerDto participant, IEnumerable<RideLegTimes> otherLegs, bool isDraft,
        int defaultDurationMinutes)
    {
        var legs = RideLegTimes.Of(participant).ToList();
        var skippedTime = legs.SelectMany(leg => new[] { leg.Abholung, leg.Termin, leg.Ausstieg })
            .FirstOrDefault(time => time.HasValue && RideTimes.IsSkippedByClockChange(time.Value));
        if (skippedTime is { } skipped)
            return SkippedTimeError(skipped);

        var plannedEnd = RideTimes.PlannedEnd(ride.Startzeit, ride.Endzeit, otherLegs.Concat(legs), defaultDurationMinutes);
        return ValidateParticipant(ride, participant, isDraft, isRental: false, plannedEnd, RideTimes.EndOfDay(RideTimes.EndOfDay(ride.Datum)));
    }

    private static string SkippedTimeError(DateTime skipped)
        => $"Die Uhrzeit {skipped:HH\\:mm} gibt es am {skipped:dd.MM.yyyy} wegen der Umstellung auf Sommerzeit nicht.";

    private static string? ValidateParticipant(
        FahrtMetaDto ride, CreateFahrtTeilnehmerDto participant, bool isDraft, bool isRental,
        DateTime? plannedEnd, DateTime latestTime)
    {
        var name = DisplayName(participant);
        var stated = ride.Endzeit;
        var pickup = participant.Startzeit;
        var appointment = participant.Terminzeit;
        var dropOff = participant.Endzeit;

        if (!isRental && RideLegTimes.Of(participant)
                .SelectMany(leg => new[] { leg.Abholung, leg.Termin, leg.Ausstieg })
                .Any(time => time >= latestTime))
            return $"Die Zeiten von {name} liegen außerhalb des zulässigen Fahrtdatums.";

        if (pickup < ride.Startzeit)
            return $"Die Abholzeit von {name} darf nicht vor der Abfahrt liegen.";

        if (pickup > plannedEnd)
            return $"Die Abholzeit von {name} liegt nach dem Ende der Fahrt.";

        if (appointment < ride.Startzeit)
            return $"Die Termin- bzw. Ankunftszeit von {name} darf nicht vor der Abfahrt liegen.";

        if (appointment <= pickup)
            return $"Die Termin- bzw. Ankunftszeit von {name} muss nach der Abholzeit liegen.";

        if (appointment > stated)
            return $"Die Termin- bzw. Ankunftszeit von {name} liegt nach dem Ende der Fahrt.";

        if (dropOff < pickup)
            return $"Die Ausstiegszeit von {name} darf nicht vor der Abholzeit liegen.";

        if (dropOff < ride.Startzeit)
            return $"Die Ausstiegszeit von {name} liegt vor der Abfahrt.";

        if (dropOff > appointment)
            return $"Die Ausstiegszeit von {name} liegt nach der Termin- bzw. Ankunftszeit.";

        if (dropOff > plannedEnd)
            return $"Die Ausstiegszeit von {name} liegt nach dem Ende der Fahrt.";

        if (!isRental && (dropOff ?? appointment) is null && pickup == plannedEnd)
            return $"Die Abholzeit von {name} ist zugleich das Ende der Fahrt. Bitte die Endzeit anpassen oder leer lassen.";

        if (!isRental && (dropOff ?? appointment ?? plannedEnd!.Value) <= (pickup ?? ride.Startzeit))
            return $"Die Ausstiegszeit von {name} muss nach dem Einstieg liegen.";

        return participant.Rueckfahrt is { } back
            ? ValidateWayBack(ride, back, name, isDraft, plannedEnd, pickup, appointment, dropOff)
            : null;
    }

    private static string? ValidateWayBack(
        FahrtMetaDto ride, CreateRueckfahrtDto back, string name, bool isDraft, DateTime? plannedEnd,
        DateTime? pickupThere, DateTime? appointmentThere, DateTime? dropOffThere)
    {
        if (!back.Startzeit.HasValue)
            return isDraft ? null : $"Für die Rückfahrt von {name} fehlt die Abholzeit.";

        var pickup = back.Startzeit.Value;
        if (pickup < ride.Startzeit)
            return $"Die Rückfahrt von {name} darf nicht vor der Abfahrt beginnen.";

        // The way back starts where the way there ended: after the drop-off or the appointment, or at least
        // after the pickup there.
        var arrival = dropOffThere ?? appointmentThere;
        if (pickup < arrival || pickup <= pickupThere)
            return $"Die Rückfahrt von {name} muss nach der Ankunft der Hinfahrt beginnen.";

        if (back.Endzeit <= pickup)
            return $"Die Ankunft der Rückfahrt von {name} muss nach ihrer Abholzeit liegen.";

        // Without a stated end the planned end includes the way back, see RideTimes.PlannedEnd.
        if (pickup >= plannedEnd || back.Endzeit > plannedEnd)
            return $"Die Rückfahrt von {name} liegt nach dem Ende der Fahrt. Bitte die Endzeit anpassen oder leer lassen.";

        return null;
    }

    private static string DisplayName(CreateFahrtTeilnehmerDto participant)
        => string.Join(' ', new[] { participant.Vorname, participant.Nachname }.Where(value => !string.IsNullOrWhiteSpace(value))).Trim() is { Length: > 0 } name
            ? name
            : "einem Fahrgast ohne Namen";
}
