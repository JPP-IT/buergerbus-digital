using BuergerbusAPI.Models;

namespace BuergerbusAPI.DTOs;

/// <summary>A guest asks for a vehicle. The answer goes to the e-mail address of the account.</summary>
public record CreateMietanfrageRequest(
    int FahrzeugId,
    DateTime Von,
    DateTime Bis,
    string? Zweck,
    int Personenzahl,
    string? Mieter,
    string? Ansprechperson,
    string? Telefon,
    string? Bemerkung);

/// <summary>The disposition may change the vehicle and the period. What is missing stays as the guest asked for it.</summary>
public record AcceptMietanfrageRequest(int? FahrzeugId, string? Antwort, DateTime? Von = null, DateTime? Bis = null);

public record RejectMietanfrageRequest(string? Antwort);

/// <summary>
/// The guest gets it without BearbeitetVon and FahrtId. Email is the address of the account; it is missing when the
/// account has moved to another initiative. As long as the accepted rental is planned, vehicle and period are those of
/// the calendar. VermietungEntfallen says that it is not planned any more; they are then the last ones of the request.
/// </summary>
public record MietanfrageDto(
    int Id,
    int InitiativeId,
    string? Initiative,
    int? FahrzeugId,
    string? Fahrzeug,
    DateTime Von,
    DateTime Bis,
    string Zweck,
    int Personenzahl,
    string Mieter,
    string? Ansprechperson,
    string Telefon,
    string? Email,
    string? Bemerkung,
    MietanfrageStatus Status,
    string? Antwort,
    DateTime AngelegtAm,
    DateTime? BearbeitetAm,
    string? BearbeitetVon,
    int? FahrtId,
    bool VermietungEntfallen);
