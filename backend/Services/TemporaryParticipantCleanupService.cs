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

    public TemporaryParticipantCleanupService(
        AppDbContext context,
        ILogger<TemporaryParticipantCleanupService> logger,
        SystemSettingsService settingsService)
    {
        _context = context;
        _logger = logger;
        _settingsService = settingsService;
    }

    public async Task<int> CleanupAsync(CancellationToken cancellationToken = default)
    {
        var settings = await _settingsService.GetAsync(cancellationToken);
        var grenze = DateTime.UtcNow.AddDays(-settings.TemporaryParticipantRetentionDays);

        _logger.LogInformation(
            "Starte Cleanup temporärer Fahrtteilnehmer. Grenze: {Grenze}",
            grenze);

        var fahrtIds = await FindExpired(grenze).Select(t => t.FahrtId).Distinct().Order().ToListAsync(cancellationToken);
        var anonymisiert = 0;

        foreach (var fahrtId in fahrtIds)
        {
            try
            {
                anonymisiert += await AnonymizeAsync(fahrtId, grenze, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The next run tries this ride again.
                _logger.LogError(ex, "Die Fahrgastdaten der Fahrt {FahrtId} konnten nicht anonymisiert werden.", fahrtId);
            }
        }

        _logger.LogInformation(
            "Cleanup abgeschlossen. {Anzahl} Fahrtteilnehmer anonymisiert.",
            anonymisiert);

        return anonymisiert;
    }

    // Like every other change of a ride: locked first, then looked at. Otherwise the cleanup could overwrite what
    // somebody saves at this moment. An older form is refused because of AnonymisiertAm, so the version stays.
    private async Task<int> AnonymizeAsync(int fahrtId, DateTime grenze, CancellationToken cancellationToken)
    {
        _context.ChangeTracker.Clear();
        await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await RideOccupancyService.LockRideAsync(_context, fahrtId);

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

    private IQueryable<FahrtTeilnehmer> FindExpired(DateTime grenze) => _context.FahrtTeilnehmer
        .Where(t =>
            t.IstTemporaer &&
            t.FahrgastId == null &&
            t.AnonymisiertAm == null &&
            t.Fahrt != null &&
            t.Fahrt.Status == FahrtAbgeschlossenStatus &&
            (t.Fahrt.AbgeschlossenAm ?? t.Fahrt.Endzeit ?? t.Fahrt.Startzeit) <= grenze);
}
