namespace BuergerbusAPI.DTOs;

/// <param name="Arten">Only the mails the own roles get.</param>
public record MailEinstellungenDto(IReadOnlyList<MailArtDto> Arten);

public record MailArtDto(string Art, bool Ausgewaehlt);

/// <param name="Arten">Only what changes, for example <c>{ "Absagen": false }</c>.</param>
public record UpdateMailEinstellungenRequest(Dictionary<string, bool>? Arten);
