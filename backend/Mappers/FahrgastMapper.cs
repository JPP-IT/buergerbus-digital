using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;

namespace BuergerbusAPI.Mappers;

public static class FahrgastMapper
{
    public static FahrgastDto CreateFahrgast(Fahrgast f)
    {
        return new FahrgastDto(
            f.Id,
            f.Vorname,
            f.Nachname,
            f.Adresse,
            f.Email,
            f.Telefonnummer,
            f.Bemerkung,
            f.Festnetznummer,
            f.Handynummer,
            f.Hinweise,
            f.AngelegtAm,
            f.GeaendertAm,
            f.LetzteNutzung,
            f.Aktiv,
            f.InitiativeId,
            f.Initiative?.Name,
            DataVersion.Of(f)
        );
    }
}