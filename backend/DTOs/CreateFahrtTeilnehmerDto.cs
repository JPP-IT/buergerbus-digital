namespace BuergerbusAPI.DTOs;

// Startzeit is the pickup, Endzeit the drop-off and Terminzeit the fixed appointment or arrival at the
// destination. All times are wall-clock times in Europe/Berlin.
public record CreateFahrtTeilnehmerDto(
    int? FahrgastId,
    string Vorname,
    string Nachname,
    string? Adresse,
    string? Telefonnummer,
    bool AlsStammgastSpeichern,
    string Abholadresse,
    string Zieladresse,
    DateTime? Startzeit,
    DateTime? Endzeit,
    int? Reihenfolge,
    string? Status,
    bool HatBegleitperson = false,
    string? Hilfsmittel = null,
    DateTime? Terminzeit = null,
    CreateRueckfahrtDto? Rueckfahrt = null,
    int? Id = null,
    string? Festnetznummer = null,
    string? Handynummer = null,
    string? Hinweise = null);

// The way back of one passenger with its own pickup place and time.
public record CreateRueckfahrtDto(
    string Abholadresse,
    string Zieladresse,
    DateTime? Startzeit,
    DateTime? Endzeit);
