using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace BuergerbusAPI.Data;

/// <summary>
/// The one place that says which stored times are moments in UTC. MariaDB keeps no time zone, so a moment read back
/// would not name it, and the browser would take it for the local time. Everything planned on the clock in Berlin
/// keeps no zone on purpose, see <see cref="Services.RideTimes"/>.
/// </summary>
public partial class AppDbContext
{
    // What people enter as a clock time or a date. Every other column, new ones included, is a moment in UTC.
    private static readonly HashSet<string> OnTheClockInBerlin =
    [
        "Datum", "DatumBis", "Startzeit", "Endzeit", "Terminzeit", "Beginn", "Ende", "Von", "Bis",
        "LetzterTermin", "NaechsterTermin", "Betriebsaufnahme", "Enstanden_Am", "Behoben_Am", "LetzteG25", "NaechsteG25",
        "TagesuebersichtErledigtBis"
    ];

    private static readonly ValueConverter<DateTime, DateTime> MomentInUtc = new(
        value => value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value,
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static void MarkMomentsInUtc(ModelBuilder modelBuilder)
    {
        var times = modelBuilder.Model.GetEntityTypes()
            .SelectMany(type => type.GetProperties())
            .Where(property => property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?));
        foreach (var moment in times.Where(property => !OnTheClockInBerlin.Contains(property.Name)))
            moment.SetValueConverter(MomentInUtc);
    }
}
