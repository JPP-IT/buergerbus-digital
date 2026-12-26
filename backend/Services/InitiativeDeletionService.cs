using System.Diagnostics;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Endpoints;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Services;

public class InitiativeDeletionService
{
    private const string DefaultInitiativeName = "Default";
    private const string DefaultMissingError =
        $"Es gibt keine Initiative mit dem Namen „{DefaultInitiativeName}“. Bitte lege sie zuerst an, denn die Admin-Konten wechseln dorthin.";
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(10);

    private readonly AppDbContext db;
    private readonly AuditService audit;

    public InitiativeDeletionService(AppDbContext db, AuditService audit)
    {
        this.db = db;
        this.audit = audit;
    }

    public async Task<InitiativeDeletePreviewDto?> GetDeletePreviewAsync(int id, CancellationToken cancellationToken = default)
    {
        var initiative = await db.Initiativen
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

        if (initiative is null)
        {
            return null;
        }

        var isDefault = IsDefaultInitiative(initiative);

        var users = await db.Benutzer.AsNoTracking().CountAsync(item => item.InitiativeId == id, cancellationToken);
        var vehicles = await db.Fahrzeuge.AsNoTracking().CountAsync(item => item.InitiativeId == id, cancellationToken);
        var maintenanceRecords = await db.Wartungen.AsNoTracking().CountAsync(item => item.InitiativeId == id, cancellationToken);
        var damageReports = await db.Schaeden.AsNoTracking().CountAsync(item => item.InitiativeId == id, cancellationToken);
        var rides = await db.Fahrten.AsNoTracking().CountAsync(item => item.InitiativeId == id, cancellationToken);
        var passengers = await db.Fahrgaeste.AsNoTracking().CountAsync(item => item.InitiativeId == id, cancellationToken);
        var rideSegments = await db.Fahrten.AsNoTracking()
            .Where(item => item.InitiativeId == id)
            .SelectMany(item => item.Teilstrecken)
            .CountAsync(cancellationToken);
        var rentalRequests = await db.Mietanfragen.AsNoTracking().CountAsync(item => item.InitiativeId == id, cancellationToken);
        var blockedPeriods = await db.Sperrzeiten.AsNoTracking().CountAsync(item => item.InitiativeId == id, cancellationToken);
        var targetAddresses = await db.Zieladressen.AsNoTracking().CountAsync(item => item.InitiativeId == id, cancellationToken);
        var notices = await db.AdminNotifications.AsNoTracking().CountAsync(item => item.InitiativeId == id, cancellationToken);

        var affected = new InitiativeDeletePreviewAffectedDto(
            users,
            vehicles,
            maintenanceRecords,
            damageReports,
            rides,
            passengers,
            rideSegments,
            notices,
            rentalRequests,
            blockedPeriods,
            targetAddresses
        );

        var reason = isDefault
            ? "Die Standard-Initiative kann nicht gelöscht werden."
            : await db.Initiativen.AnyAsync(item => item.Name == DefaultInitiativeName, cancellationToken)
                ? await FindRemainingAccountsAsync(id, cancellationToken)
                : DefaultMissingError;

        return new InitiativeDeletePreviewDto(
            initiative.Id,
            initiative.Name,
            reason is null,
            isDefault,
            reason,
            affected
        );
    }

    // Refused without an error: the initiative is gone, for example because somebody else was faster.
    public async Task<(bool Ok, string? Error)> DeleteAsync(int id, int? userId, CancellationToken cancellationToken = default)
    {
        var initiative = await db.Initiativen.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (initiative is null)
        {
            return (false, null);
        }

        if (IsDefaultInitiative(initiative))
        {
            return (false, "Die Default-Initiative kann nicht gelöscht werden.");
        }

        var defaultInitiative = await db.Initiativen.FirstOrDefaultAsync(
            item => item.Name == DefaultInitiativeName,
            cancellationToken
        );

        if (defaultInitiative is null)
        {
            return (false, DefaultMissingError);
        }

        var initiativeId = initiative.Id;
        var defaultInitiativeId = defaultInitiative.Id;

        var waiting = Stopwatch.StartNew();
        while (!await TryLockAsync(initiativeId, cancellationToken))
        {
            if (!await db.Initiativen.AnyAsync(item => item.Id == initiativeId, cancellationToken))
            {
                return (false, null);
            }

            if (waiting.Elapsed > LongestWait)
            {
                return (false, "Die Initiative wird gerade bearbeitet. Bitte versuche es gleich noch einmal.");
            }

            await Task.Delay(50, cancellationToken);
        }

        await using var transaction = db.Database.CurrentTransaction!;

        try
        {
            if (await FindRemainingAccountsAsync(initiativeId, cancellationToken) is { } remainingAccounts)
            {
                return (false, remainingAccounts);
            }

            // Only admins are left. Open logins still name the deleted initiative and therefore end here.
            await db.Benutzer
                .Where(item => item.InitiativeId == initiativeId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(item => item.InitiativeId, defaultInitiativeId)
                        .SetProperty(item => item.AuthVersion, item => item.AuthVersion + 1),
                    cancellationToken
                );

            // Absences and duty times belong to the driver and move with the account.
            await db.Abwesenheiten
                .Where(item => item.InitiativeId == initiativeId)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(item => item.InitiativeId, defaultInitiativeId),
                    cancellationToken
                );
            await db.Dienstzeiten
                .Where(item => item.InitiativeId == initiativeId)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(item => item.InitiativeId, defaultInitiativeId),
                    cancellationToken
                );

            // Without its initiative a notice would be shown to everybody.
            await db.AdminNotifications
                .Where(item => item.InitiativeId == initiativeId)
                .ExecuteDeleteAsync(cancellationToken);

            await db.Wartungen
                .Where(item => item.InitiativeId == initiativeId)
                .ExecuteDeleteAsync(cancellationToken);

            await db.Schaeden
                .Where(item => item.InitiativeId == initiativeId)
                .ExecuteDeleteAsync(cancellationToken);

            await db.Sperrzeiten
                .Where(item => item.InitiativeId == initiativeId)
                .ExecuteDeleteAsync(cancellationToken);

            await db.Mietanfragen
                .Where(item => item.InitiativeId == initiativeId)
                .ExecuteDeleteAsync(cancellationToken);

            await FahrtenEndpoints.ReleaseFromInitiativeAsync(db, audit, userId, initiativeId);

            await db.Fahrten
                .Where(item => item.InitiativeId == initiativeId)
                .ExecuteDeleteAsync(cancellationToken);

            await db.FahrtSerien
                .Where(item => item.InitiativeId == initiativeId)
                .ExecuteDeleteAsync(cancellationToken);

            await db.Fahrgaeste
                .Where(item => item.InitiativeId == initiativeId)
                .ExecuteDeleteAsync(cancellationToken);

            await db.Zieladressen
                .Where(item => item.InitiativeId == initiativeId)
                .ExecuteDeleteAsync(cancellationToken);

            await db.Fahrzeuge
                .Where(item => item.InitiativeId == initiativeId)
                .ExecuteDeleteAsync(cancellationToken);

            db.Initiativen.Remove(initiative);
            audit.Add("Deleted", "Initiative", "Success", userId, initiativeId.ToString(), metadata: new { name = initiative.Name });
            await db.SaveChangesAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return (true, null);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    // Begins the transaction and locks everything that belongs to the initiative, the initiative itself last. Whoever
    // changes something of it needs the own account and the initiative for the entry in the log, some of them the
    // initiative first. So the deletion does not wait for it while it holds the accounts, but lets everything go.
    private async Task<bool> TryLockAsync(int initiativeId, CancellationToken cancellationToken)
    {
        var isLocked = false;
        await FahrtenEndpoints.LockRidesAsync(db,
            ride => ride.InitiativeId == initiativeId || ride.Fahrzeug!.InitiativeId == initiativeId
                || ride.Teilnehmer.Any(passenger => passenger.Fahrgast!.InitiativeId == initiativeId),
            async () =>
            {
                await LockEachAsync(db.Fahrgaeste.Where(item => item.InitiativeId == initiativeId).Select(item => item.Id), id => $"SELECT Id FROM Fahrgaeste WHERE Id = {id} FOR UPDATE");
                await LockEachAsync(db.Fahrzeuge.Where(item => item.InitiativeId == initiativeId).Select(item => item.Id), id => $"SELECT Id FROM Fahrzeuge WHERE Id = {id} FOR UPDATE");
                await LockEachAsync(db.Zieladressen.Where(item => item.InitiativeId == initiativeId).Select(item => item.Id), id => $"SELECT Id FROM Zieladressen WHERE Id = {id} FOR UPDATE");
                // As when deleting an account, which takes its requests with it. Accounts are not assigned meanwhile either.
                await UserEndpoints.LockAccountRulesAsync(db);
                if (await FindRemainingAccountsAsync(initiativeId, cancellationToken) is not null)
                {
                    // Nothing will be deleted, so nobody else has to wait.
                    isLocked = true;
                    return;
                }

                await LockEachAsync(db.Mietanfragen.Where(item => item.InitiativeId == initiativeId).Select(item => item.Id), id => $"SELECT Id FROM Mietanfragen WHERE Id = {id} FOR UPDATE");
                await LockEachAsync(db.Benutzer.Where(item => item.InitiativeId == initiativeId).Select(item => item.Id), id => $"SELECT Id FROM Benutzer WHERE Id = {id} FOR UPDATE");
                isLocked = (await db.Database.SqlQuery<int>($"SELECT Id FROM Initiativen WHERE Id = {initiativeId} FOR UPDATE SKIP LOCKED").ToListAsync(cancellationToken)).Count > 0;
            });
        if (!isLocked)
        {
            await db.Database.RollbackTransactionAsync(cancellationToken);
        }

        return isLocked;

        // One by one: whoever deletes or moves one of them holds it first and then its place in the index of the initiative.
        async Task LockEachAsync(IQueryable<int> ids, Func<int, FormattableString> query)
        {
            foreach (var id in await ids.Order().ToListAsync(cancellationToken))
            {
                await db.Database.ExecuteSqlAsync(query(id), cancellationToken);
            }
        }
    }

    // Admins see all initiatives anyway. Everybody else would get to see the data of the default initiative,
    // so somebody has to decide where these accounts belong.
    private async Task<string?> FindRemainingAccountsAsync(int id, CancellationToken cancellationToken)
    {
        var accounts = await db.Benutzer.CountAsync(
            item => item.InitiativeId == id && !item.BenutzerRollen.Any(role => role.Rolle!.Rollenname == AuthUtils.AdminRole),
            cancellationToken);
        return accounts switch
        {
            0 => null,
            1 => "Dieser Initiative ist noch 1 Konto ohne Admin-Rolle zugeordnet. Bitte ordne es vorher einer anderen Initiative zu oder lösche es.",
            _ => $"Dieser Initiative sind noch {accounts} Konten ohne Admin-Rolle zugeordnet. Bitte ordne sie vorher einer anderen Initiative zu oder lösche sie."
        };
    }

    private static bool IsDefaultInitiative(Initiativen initiative)
        => string.Equals(initiative.Name?.Trim(), DefaultInitiativeName, StringComparison.OrdinalIgnoreCase);
}