using System.Security.Cryptography;
using System.Text;

namespace BuergerbusAPI.Services;

/// <summary>
/// Erkennt Werte aus den Konfigurationsvorlagen dieses öffentlichen Repositorys. Als Schlüssel oder
/// Passwort sind sie nicht geheim.
/// </summary>
public static class ExampleValues
{
    // Earlier templates had a key without CHANGE_ME. The hash keeps it from being copied again.
    private const string EarlierKeyHash = "014be22e248152f41fd05944a79c01f8f6ea1a0d8f2498973dc247cadf054005";

    public static bool Contains(string? value)
        => value is not null
            && (value.Contains("CHANGE_ME", StringComparison.OrdinalIgnoreCase)
                || Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value.Trim()))) == EarlierKeyHash);
}
