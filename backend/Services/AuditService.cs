using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BuergerbusAPI.Services;

public sealed class AuditService(AppDbContext db, IHttpContextAccessor httpContextAccessor)
{
    private const int MaxTextLength = 500;

    // Names and titles come from what people enter. Every change writes them again, so only the beginning is kept.
    private static readonly JsonSerializerOptions MetadataOptions = new() { Converters = { new ShortTextConverter() } };

    // As the fields are called on the pages, first by "Type.Property" and then by the property alone.
    private static readonly Dictionary<string, string> FieldNames = new()
    {
        ["Benutzer.Aktiv"] = "Kontostatus",
        ["Fahrer.Aktiv"] = "Fahrerprofil",
        ["Fahrer.Bemerkung"] = "Bemerkung zum Fahrerprofil",
        ["AbgewaehlteMails"] = "E-Mail-Auswahl",
        ["Aktiv"] = "Aktivstatus",
        ["Behoben_Am"] = "Behoben am",
        ["Content"] = "Inhalt",
        ["Email"] = "E-Mail",
        ["Enstanden_Am"] = "Entstanden am",
        ["ExternalUrl"] = "Externe URL",
        ["FahrerDuerfenUebernehmen"] = "Fahrer übernehmen offene Fahrten",
        ["FooterSortOrder"] = "Reihenfolge",
        ["Fuehrerscheinklasse"] = "Führerscheinklasse",
        ["InitiativeId"] = "Initiative",
        ["IsActive"] = "Aktivstatus",
        ["IsPublished"] = "Veröffentlicht",
        ["Kapazitaet"] = "Kapazität",
        ["LetzteG25"] = "Letzte G25",
        ["LetzterTermin"] = "Letzter Termin",
        ["LinkType"] = "Link-Typ",
        ["NaechsteG25"] = "Nächste G25",
        ["NaechsterTermin"] = "Nächster Termin",
        ["Nutzername"] = "Benutzername",
        ["OpenInNewTab"] = "In neuem Tab",
        ["ShowInFooter"] = "Im Footer",
        ["SitePageId"] = "Seite",
        ["SortOrder"] = "Reihenfolge",
        ["Strasse"] = "Straße",
        ["TagesuebersichtUm"] = "Tagesübersicht",
        ["Title"] = "Titel"
    };

    // They follow from saving. Nobody enters them.
    private static readonly HashSet<string> FollowingFields = ["AuthVersion", "GeaendertAm", "LetzteNutzung", "TagesuebersichtErledigtBis", "UpdatedAt"];

    /// <summary>
    /// The fields that are about to be saved with another value. Only their names, because the values can be personal and the
    /// log keeps its entries longer than the data. To be called before saving. A field without a name in
    /// <see cref="FieldNames"/> appears under its technical one, so none can be forgotten.
    /// </summary>
    public string[] ChangedFields(params object?[] entities)
        => [.. entities.OfType<object>()
            .SelectMany(entity => db.Entry(entity).Properties)
            .Where(field => !FollowingFields.Contains(field.Metadata.Name) && field.IsModified && !IsSame(field))
            .Select(field => FieldNames.GetValueOrDefault($"{field.EntityEntry.Metadata.ClrType.Name}.{field.Metadata.Name}")
                ?? FieldNames.GetValueOrDefault(field.Metadata.Name, field.Metadata.Name))
            .Distinct()
            .Order(StringComparer.Ordinal)];

    // A form sends an empty text for what was never entered.
    private static bool IsSame(PropertyEntry field) => field.OriginalValue is null or "" && field.CurrentValue is null or "";

    public async Task WriteAsync(string action, string entityType, string result, int? userId = null, string? entityId = null, int? initiativeId = null, object? metadata = null)
    {
        Add(action, entityType, result, userId, entityId, initiativeId, metadata);
        await db.SaveChangesAsync();
    }

    /// <summary>For mails: they keep the number of their initiative after it has been deleted, and an entry with it cannot be saved.</summary>
    public Task<int?> ExistingInitiativeAsync(int? id)
        => db.Initiativen.AcrossInitiatives().Where(item => item.Id == id).Select(item => (int?)item.Id).FirstOrDefaultAsync();

    /// <summary>Saved together with the next changes, for example many entries at once.</summary>
    public void Add(string action, string entityType, string result, int? userId = null, string? entityId = null, int? initiativeId = null, object? metadata = null)
    {
        var context = httpContextAccessor.HttpContext;
        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            InitiativeId = initiativeId,
            TimestampUtc = DateTime.UtcNow,
            Result = result,
            CorrelationId = context?.TraceIdentifier,
            MetadataJson = metadata is null ? null : JsonSerializer.Serialize(metadata, MetadataOptions)
        });
    }

    private sealed class ShortTextConverter : JsonConverter<string>
    {
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetString();

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
            => writer.WriteStringValue(InputRules.Shorten(value, MaxTextLength));
    }
}
