using BuergerbusAPI.Models;

namespace BuergerbusAPI.DTOs;

/// <summary>
/// The rule of a series. It starts on the date of the ride and ends on a day (Ende) or after a number of rides
/// (Anzahl). Wochentage are ISO numbers, 1 = Monday up to 7 = Sunday, and only for a weekly series; without them
/// it repeats on the weekday of its first date.
/// </summary>
public record SerienRegelDto(
    SerienRegel Regel,
    int Intervall = 1,
    List<int>? Wochentage = null,
    DateTime? Ende = null,
    int? Anzahl = null);

/// <summary>A new series: the first ride as the form sends it, and the rule for the further dates.</summary>
public record CreateFahrtSerieRequest(
    FahrtMetaDto Fahrt,
    List<CreateFahrtTeilnehmerDto> Teilnehmer,
    SerienRegelDto Regel);

/// <summary>
/// Changes a series from one of its rides on. Fahrt and Teilnehmer are the form of that ride, on its date. What the
/// form changes in that ride is changed in every later ride of the series too; what it leaves as it was stays as
/// each ride has it. Rides that were changed on their own are left out unless EinzelnGeaenderteEinbeziehen is set.
/// </summary>
public record UpdateFahrtSerieRequest(
    FahrtMetaDto Fahrt,
    List<CreateFahrtTeilnehmerDto> Teilnehmer,
    bool EinzelnGeaenderteEinbeziehen = false);

/// <summary>
/// A series after a change: the rides that were written, how many dates were left as they are because they were
/// changed on their own, are completed or already have a passenger checked off, and how many of the written ones
/// kept a driver of their own instead of the one in the form.
/// </summary>
public record FahrtSerieDto(
    int Id,
    int InitiativeId,
    SerienRegelDto Regel,
    List<FahrtenDto> Fahrten,
    int Unveraendert = 0,
    int FahrerBehalten = 0);

/// <summary>How many rides of a series were deleted, and how many stay because they are completed or checked off.</summary>
public record FahrtSerieGeloeschtDto(int Geloescht, int Behalten);

/// <summary>
/// Another ride that needs the same vehicle or driver at the same time, a time in which the vehicle is blocked (F19) or
/// an absence of the driver (F04). The last two have no FahrtId. Termin is the date of the new ride it concerns, as a
/// series has many.
/// </summary>
public record RideOverlapDto(
    string Art,
    string Hinweis,
    int? FahrtId,
    DateTime Startzeit,
    DateTime Ende,
    DateTime? Termin = null);
