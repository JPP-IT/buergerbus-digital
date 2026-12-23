using System.Linq.Expressions;
using System.Reflection;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Data;

/// <summary>
/// Zentrale Trennung der Initiativen: Abfragen liefern nur Daten der eigenen Initiative.
/// Als zweite Sicherung lehnt das Speichern Änderungen an Zeilen ab, deren Spalte InitiativeId
/// eine andere Initiative nennt. Siehe <see cref="InitiativeScope"/>.
/// </summary>
public partial class AppDbContext
{
    internal const string InitiativeFilter = "Initiative";
    private const string InitiativeColumn = "InitiativeId";

    private bool worksAcrossInitiatives;
    private bool IsLimited => !worksAcrossInitiatives && (initiativeScope?.IsLimited ?? false);
    private int OwnInitiativeId => initiativeScope?.InitiativeId ?? 0;

    private void AddInitiativeFilters(ModelBuilder modelBuilder)
    {
        // Every table with the column gets the filter, new tables included.
        var filterByColumn = typeof(AppDbContext).GetMethod(nameof(FilterByColumn), BindingFlags.NonPublic | BindingFlags.Instance)!;
        foreach (var type in modelBuilder.Model.GetEntityTypes().Where(type => type.FindProperty(InitiativeColumn) is not null).ToList())
            filterByColumn.MakeGenericMethod(type.ClrType).Invoke(this, [modelBuilder]);

        // Tables without the column belong to the initiative of their user or ride.
        Filter<Initiativen>(modelBuilder, item => !IsLimited || item.Id == OwnInitiativeId);
        Filter<BenutzerRolle>(modelBuilder, item => !IsLimited || item.Benutzer!.InitiativeId == OwnInitiativeId);
        Filter<Fahrer>(modelBuilder, item => !IsLimited || item.Benutzer!.InitiativeId == OwnInitiativeId);
        Filter<PasswordResetToken>(modelBuilder, item => !IsLimited || item.Benutzer!.InitiativeId == OwnInitiativeId);
        Filter<RefreshSession>(modelBuilder, item => !IsLimited || item.Benutzer!.InitiativeId == OwnInitiativeId);
        Filter<FahrtTeilnehmer>(modelBuilder, item => !IsLimited || item.Fahrt!.InitiativeId == OwnInitiativeId);
        Filter<Teilstrecke>(modelBuilder, item => !IsLimited || item.Fahrt!.InitiativeId == OwnInitiativeId);

        // A notice without an initiative is for everybody who is logged in.
        Filter<AdminNotification>(modelBuilder, item => !IsLimited || item.InitiativeId == OwnInitiativeId
            || (item.InitiativeId == null && OwnInitiativeId > 0));

        // The log of sent messages has no initiative yet. Only the administration reads it.
        Filter<Notification>(modelBuilder, _ => !IsLimited);
        Filter<NotificationRecipient>(modelBuilder, _ => !IsLimited);
    }

    private void FilterByColumn<TEntity>(ModelBuilder modelBuilder) where TEntity : class
        => Filter<TEntity>(modelBuilder, item => !IsLimited || EF.Property<int?>(item, InitiativeColumn) == OwnInitiativeId);

    private static void Filter<TEntity>(ModelBuilder modelBuilder, Expression<Func<TEntity, bool>> filter) where TEntity : class
        => modelBuilder.Entity<TEntity>().HasQueryFilter(InitiativeFilter, filter);

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        RejectChangesToOtherInitiatives();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        RejectChangesToOtherInitiatives();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void RejectChangesToOtherInitiatives()
    {
        if (!IsLimited)
            return;

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached || entry.Metadata.FindProperty(InitiativeColumn) is null)
                continue;

            var initiative = entry.Property(InitiativeColumn);
            if (IsOtherInitiative(initiative.CurrentValue) || IsOtherInitiative(initiative.OriginalValue))
                throw new InvalidOperationException($"{entry.Metadata.ClrType.Name} gehört zu einer anderen Initiative.");
        }
    }

    /// <summary>
    /// Hebt die Grenze auf, solange die Aktion läuft. Nur für Folgen, die eine Änderung in Fahrten anderer
    /// Initiativen hat, zum Beispiel wenn dort ein gelöschtes Fahrzeug eingeplant war.
    /// </summary>
    internal async Task AcrossInitiativesAsync(Func<Task> action)
    {
        worksAcrossInitiatives = true;
        try
        {
            await action();
        }
        finally
        {
            worksAcrossInitiatives = false;
        }
    }

    private bool IsOtherInitiative(object? id) => id is int value && value != OwnInitiativeId;
}

internal static class InitiativeQueryExtensions
{
    /// <summary>Sucht in allen Initiativen. Nur verwenden, wenn die Antwort keine fremden Daten preisgibt.</summary>
    internal static IQueryable<TEntity> AcrossInitiatives<TEntity>(this IQueryable<TEntity> query) where TEntity : class
        => query.IgnoreQueryFilters([AppDbContext.InitiativeFilter]);
}
