using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace BuergerbusAPI.Services;

public class TemporaryParticipantCleanupService : ITemporaryParticipantCleanupService
{
    private const string FahrtAbgeschlossenStatus = "Abgeschlossen";

    private readonly AppDbContext _context;
    private readonly ILogger<TemporaryParticipantCleanupService> _logger;
    private readonly SystemSettingsService _settingsService;
    private readonly AuditService _audit;

    public TemporaryParticipantCleanupService(
        AppDbContext context,
        ILogger<TemporaryParticipantCleanupService> logger,
        SystemSettingsService settingsService,
        AuditService audit)
    {
        _context = context;
        _logger = logger;
        _settingsService = settingsService;
        _audit = audit;
    }

    /// <param name="userId">Who started it by hand. Nobody for the daily run.</param>
    public async Task<int> CleanupAsync(int? userId = null, CancellationToken cancellationToken = default)
    {
        var settings = await _settingsService.GetAsync(cancellationToken);
        var grenze = DateTime.UtcNow.AddDays(-settings.TemporaryParticipantRetentionDays);

        _logger.LogInformation(
            "Starte Cleanup temporärer Fahrtteilnehmer. Grenze: {Grenze}",
            grenze);

        var fahrtIds = await FindExpired(grenze).Select(t => t.FahrtId).Distinct().Order().ToListAsync(cancellationToken);
        var anonymisiert = 0;
        var gescheitert = 0;

        foreach (var fahrtId in fahrtIds)
        {
            try
            {
                anonymisiert += await AnonymizeAsync(fahrtId, grenze, settings.DefaultRideDurationMinutes, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // The application is stopping. What is gone already still needs its proof.
                await WriteProofAsync(anonymisiert, gescheitert, "cancelled", userId);
                throw;
            }
            catch (Exception ex)
            {
                gescheitert++;
                // The next run tries this ride again.
                _logger.LogError(ex, "Die Fahrgastdaten der Fahrt {FahrtId} konnten nicht anonymisiert werden.", fahrtId);
            }
        }

        await WriteProofAsync(anonymisiert, gescheitert, gescheitert == 0 ? "success" : "failure", userId);

        _logger.LogInformation(
            "Cleanup abgeschlossen. {Anzahl} Fahrtteilnehmer anonymisiert.",
            anonymisiert);

        return anonymisiert;
    }

    // The same entry as for everything else that is deleted after its period, see RetentionCleanupService.
    private async Task WriteProofAsync(int anonymisiert, int gescheitert, string result, int? userId)
    {
        if (anonymisiert == 0 && gescheitert == 0)
        {
            return;
        }

        // What could not be stored must not be tried again together with the entry.
        _context.ChangeTracker.Clear();
        await _audit.WriteAsync("RETENTION_CLEANUP", "Retention", result, userId, metadata: new { temporaryParticipants = anonymisiert, failedRides = gescheitert });
    }

    // Like every other change of a ride: locked first, then looked at. Otherwise the cleanup could overwrite what
    // somebody saves at this moment. An older form is refused because of AnonymisiertAm, so the version stays.
    private async Task<int> AnonymizeAsync(int fahrtId, DateTime grenze, int defaultDurationMinutes, CancellationToken cancellationToken)
    {
        _context.ChangeTracker.Clear();
        await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await RideOccupancyService.LockRideAsync(_context, fahrtId);

        // Without a stated end the passengers decide how long the ride lasts.
        var fahrt = await _context.Fahrten.AsNoTracking()
            .Include(f => f.Teilnehmer).ThenInclude(t => t.Teilstrecken)
            .SingleOrDefaultAsync(f => f.Id == fahrtId, cancellationToken);
        if (fahrt is null || RideTimes.PlannedEnd(fahrt, fahrt.Teilnehmer.SelectMany(t => t.Teilstrecken), defaultDurationMinutes) > RideTimes.ToLocal(grenze))
        {
            return 0;
        }

        var teilnehmer = await FindExpired(grenze)
            .Include(t => t.Teilstrecken)
            .Where(t => t.FahrtId == fahrtId)
            .ToListAsync(cancellationToken);
        var anonymisiertAm = DateTime.UtcNow;

        foreach (var teilnehmerEintrag in teilnehmer)
        {
            teilnehmerEintrag.Vorname = "Gelöschter";
            teilnehmerEintrag.Nachname = "Fahrgast";
            teilnehmerEintrag.Telefonnummer = null;
            teilnehmerEintrag.Adresse = null;
            teilnehmerEintrag.Hilfsmittel = null;
            teilnehmerEintrag.Festnetznummer = null;
            teilnehmerEintrag.Handynummer = null;
            teilnehmerEintrag.Hinweise = null;
            teilnehmerEintrag.AnonymisiertAm = anonymisiertAm;

            foreach (var teilstrecke in teilnehmerEintrag.Teilstrecken)
            {
                teilstrecke.Abholadresse = "Anonymisiert";
                teilstrecke.Zieladresse = "Anonymisiert";
            }
        }

        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return teilnehmer.Count;
    }

    // The data is needed until the ride is over, even if everybody is ticked off long before. The times of a ride are
    // local, the time of its completion is not.
    private IQueryable<FahrtTeilnehmer> FindExpired(DateTime grenze)
    {
        var lokaleGrenze = RideTimes.ToLocal(grenze);
        return _context.FahrtTeilnehmer
            .Where(t =>
                t.IstTemporaer &&
                t.FahrgastId == null &&
                t.AnonymisiertAm == null &&
                t.Fahrt != null &&
                t.Fahrt.Status == FahrtAbgeschlossenStatus &&
                (t.Fahrt.AbgeschlossenAm == null || t.Fahrt.AbgeschlossenAm <= grenze) &&
                (t.Fahrt.Endzeit ?? t.Fahrt.Startzeit) <= lokaleGrenze);
    }
}
