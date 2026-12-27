using BuergerbusAPI.Data;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text;

namespace BuergerbusAPI.Endpoints;

public static partial class UserEndpoints
{
    // Names and admins are counted before saving. Whoever does that takes this lock first and keeps it until the commit.
    // So does everybody who changes an account: the entry in the log needs the own one too, and two admins who change
    // each other would wait for each other.
    internal static Task LockAccountRulesAsync(AppDbContext db)
        => db.Database.ExecuteSqlAsync($"SELECT Id FROM Rollen ORDER BY Id FOR UPDATE");

    // Asked again after waiting for that lock: somebody may just have taken the role away that allows the request, or
    // blocked or deleted the account.
    internal static async Task<bool> IsStillLoggedInAsync(AppDbContext db, ClaimsPrincipal principal)
    {
        var id = AuthUtils.GetUserId(principal);
        var version = await db.Benutzer.AcrossInitiatives().Where(user => user.Id == id && user.Aktiv).Select(user => (int?)user.AuthVersion).FirstOrDefaultAsync();
        return version is not null && principal.FindFirstValue("authVersion") == $"{version}";
    }

    private const string LastAdminMessage = "Es muss immer einen aktiven Admin geben. Eingeladene zählen erst, wenn sie ihr Passwort gesetzt haben.";

    // Without an admin nobody could give the role to anyone again. Whoever is only invited cannot log in yet (see UserMapper.IsInvited).
    private static Task<bool> HasOtherAdminAsync(AppDbContext db, int userId)
        => db.Benutzer.AcrossInitiatives().AnyAsync(other => other.Id != userId && other.Aktiv && (other.AktiviertAm != null || other.PasswortHash != "")
            && other.BenutzerRollen.Any(br => br.Rolle!.Rollenname == AuthUtils.AdminRole));

    // The login accepts e-mail or name, so neither may occur in another account of any initiative.
    private static Task<bool> IsLoginNameInUseAsync(AppDbContext db, string normalizedName, int? exceptUserId = null)
        => db.Benutzer.AcrossInitiatives().AnyAsync(u => u.Id != exceptUserId
            && (u.Email.ToLower() == normalizedName || u.Nutzername.ToLower() == normalizedName));

    private const string NameIsOtherEmailMessage = "Der Name darf kein @ enthalten, außer er ist die E-Mail-Adresse dieses Kontos.";

    // Refused before the search, so that the answer does not tell whether the address has an account.
    // Normalized, because the database treats other forms of the @ sign as the same.
    private static bool IsEmailOfAnotherPerson(string name, string ownEmail)
        => name.Normalize(NormalizationForm.FormKC).Contains('@') && !string.Equals(name, ownEmail, StringComparison.OrdinalIgnoreCase);
}
