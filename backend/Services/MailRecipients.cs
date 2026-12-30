using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Services;

/// <summary>
/// Who may get a mail about a ride or a rental request. The rides can belong to another initiative than the one who changes
/// them, as after deleting a vehicle that has moved: every search therefore names the initiative of the ride.
/// </summary>
public sealed class MailRecipients(AppDbContext db, ILogger<MailRecipients> logger)
{
    /// <summary>A driver who is blocked or has moved to another initiative stays in the ride, but gets no more data of it.</summary>
    public Task<List<Benutzer>> ActiveDriverAsync(int driverId, int initiativeId)
        => db.Benutzer.AsNoTracking()
            .Where(user => user.Aktiv && user.InitiativeId == initiativeId && user.Fahrer!.Id == driverId && user.Fahrer.Aktiv)
            .ToListAsync();

    /// <summary>Who of these drivers can drive, each with the initiative they do it for.</summary>
    public async Task<HashSet<(int DriverId, int InitiativeId)>> ActiveDriversAsync(IReadOnlyCollection<int> driverIds, CancellationToken ct)
        => [.. (await db.Benutzer.AcrossInitiatives().Where(user => user.Aktiv && user.Fahrer!.Aktiv && driverIds.Contains(user.Fahrer.Id)
                && user.BenutzerRollen.Any(role => role.Rolle!.Rollenname == AuthUtils.FahrerRole))
            .Select(user => new { user.Fahrer!.Id, user.InitiativeId }).ToListAsync(ct)).Select(driver => (driver.Id, driver.InitiativeId))];

    /// <summary>
    /// The disposition of an initiative or, if it has none, the administration, which works for all initiatives. Without
    /// the one who has just done it: they know, and nobody else is told instead. The same goes for those who have deselected
    /// the mail: they are still responsible, so it does not go to the administration in their place.
    /// </summary>
    public async Task<List<Benutzer>> PlannersAsync(int initiativeId, int? exceptUserId = null)
    {
        var active = db.Benutzer.AsNoTracking().Where(user => user.Aktiv && user.AktiviertAm != null);
        var planners = await active
            .Where(user => user.InitiativeId == initiativeId && user.BenutzerRollen.Any(role => role.Rolle!.Rollenname == AuthUtils.DisponentRole))
            .OrderBy(user => user.Id).ToListAsync();
        if (planners.Count == 0)
        {
            logger.LogWarning("Für Initiative {InitiativeId} gibt es keine aktive Disposition. Die Mail geht an die Administration.", initiativeId);
            planners = await active.AcrossInitiatives()
                .Where(user => user.BenutzerRollen.Any(role => role.Rolle!.Rollenname == AuthUtils.AdminRole))
                .OrderBy(user => user.Id).ToListAsync();
        }

        return [.. planners.Where(user => user.Id != exceptUserId)];
    }

    /// <summary>Whether somebody <see cref="PlannersAsync"/> has found earlier is still responsible. Needs their roles.</summary>
    public static bool PlansFor(Benutzer user, int initiativeId)
        => user is { Aktiv: true, AktiviertAm: not null } && (Has(user, AuthUtils.AdminRole) || user.InitiativeId == initiativeId && Has(user, AuthUtils.DisponentRole));

    public static bool Has(Benutzer user, string role) => user.BenutzerRollen.Any(item => item.Rolle!.Rollenname == role);

    /// <summary>An account that is blocked or has moved to another initiative gets no more data of this one.</summary>
    public Task<Benutzer?> GuestAsync(Mietanfrage request)
        => db.Benutzer.AsNoTracking().FirstOrDefaultAsync(user => user.Id == request.GastId && user.Aktiv && user.InitiativeId == request.InitiativeId);
}
