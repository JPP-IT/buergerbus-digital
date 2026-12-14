namespace BuergerbusAPI.DTOs;

public sealed record FahrtAbschnittDto(DateTime Startzeit, DateTime Endzeit, int Belegt, int Frei);

public sealed record FahrtBelegungDto(
    int Kapazitaet,
    IReadOnlyList<FahrtAbschnittDto> Abschnitte,
    int MaximaleBelegung);
