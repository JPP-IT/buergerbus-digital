using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BuergerbusAPI.Models;

namespace BuergerbusAPI.Services;

public static class PasswordResetTokenHelper
{
    public const int InvitationLifetimeDays = 7;
    public const int ResetLifetimeMinutes = 60;
    public const string InvalidLinkMessage = "Der Link ist ungültig. Bitte öffne ihn vollständig aus der neuesten E-Mail oder nutze „Passwort vergessen“.";

    private const string AlreadySetMessage = "Das Passwort wurde schon gesetzt, der Link gilt nicht mehr. Bitte melde dich an oder nutze „Passwort vergessen“.";

    public static string GenerateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    public static string HashToken(string token)
    {
        var tokenBytes = Encoding.UTF8.GetBytes(token);
        var hashBytes = SHA256.HashData(tokenBytes);
        return Convert.ToHexString(hashBytes);
    }

    public static string BuildInvitationLink(string frontendUrl, string token) => BuildLink(frontendUrl, "konto-aktivieren", token);

    public static string BuildResetLink(string frontendUrl, string token) => BuildLink(frontendUrl, "reset-password", token);

    /// <summary>The token of the link in the text of a mail, or null if there is none.</summary>
    public static string? FindToken(string text)
        => Regex.Match(text, "#token=([A-Za-z0-9_-]+)") is { Success: true } link ? link.Groups[1].Value : null;

    /// <summary>Nennt den Grund, warum ein Link nicht mehr gilt, oder null für einen gültigen Link.</summary>
    public static string? GetRejection(PasswordResetToken? link, DateTime now) => link switch
    {
        null => InvalidLinkMessage,
        { UsedAt: not null } => AlreadySetMessage,
        _ when link.ExpiresAt > now => null,
        // An older invitation that had expired before the account became active through a newer one.
        { Purpose: PasswordResetTokenPurpose.Invitation, Benutzer.AktiviertAm: not null } => AlreadySetMessage,
        { Purpose: PasswordResetTokenPurpose.Invitation } => "Die Einladung ist abgelaufen. Bitte lass dir eine neue schicken oder nutze „Passwort vergessen“.",
        _ => "Der Link ist abgelaufen. Bitte fordere über „Passwort vergessen“ einen neuen an."
    };

    // Browsers keep everything after "#" to themselves, so the token appears in no server log.
    private static string BuildLink(string frontendUrl, string page, string token)
        => $"{frontendUrl.TrimEnd('/')}/{page}#token={Uri.EscapeDataString(token)}";
}
