using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace BuergerbusAPI.Services;

/// <summary>
/// Erkennt Werte aus den Konfigurationsvorlagen dieses öffentlichen Repositorys. Als Schlüssel oder
/// Passwort sind sie nicht geheim.
/// </summary>
public static class ExampleValues
{
    // Earlier templates had a JWT_SECRET and a SEED_ADMIN_PASSWORD that do not look like an example.
    // The hashes keep them from being copied again. start.sh knows the same two.
    private static readonly string[] EarlierHashes =
    [
        "014be22e248152f41fd05944a79c01f8f6ea1a0d8f2498973dc247cadf054005",
        "3eb3fe66b31e3b4d10fa70b5cad49c7112294af6ae4e476a1c405155d45aa121"
    ];

    public static bool Contains(string? value)
        => value is not null
            // A generated value may contain angle brackets, so other placeholders have to fill the whole value.
            && (Regex.IsMatch(value, @"CHANGE_ME|<DOMAIN>|^\s*<.*>\s*$", RegexOptions.IgnoreCase)
                || EarlierHashes.Contains(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value.Trim())))));
}
