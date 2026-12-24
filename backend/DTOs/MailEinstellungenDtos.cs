using System.Text.Json.Serialization;

namespace BuergerbusAPI.DTOs;

/// <param name="Arten">Only the mails the own roles get.</param>
/// <param name="Tagesuebersicht">Missing if none of the own roles gets one.</param>
public record MailEinstellungenDto(IReadOnlyList<MailArtDto> Arten, TagesuebersichtDto? Tagesuebersicht);

public record MailArtDto(string Art, bool Ausgewaehlt);

/// <param name="Um">The time as "07:00", or null if it is switched off. Left out it is a mistake and must not switch anything off.</param>
public record TagesuebersichtDto([property: JsonRequired] string? Um);

/// <summary>Only what changes.</summary>
/// <param name="Arten">For example <c>{ "Absagen": false }</c>.</param>
public record UpdateMailEinstellungenRequest(Dictionary<string, bool>? Arten, TagesuebersichtDto? Tagesuebersicht = null);
