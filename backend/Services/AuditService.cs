using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BuergerbusAPI.Services;

public sealed class AuditService(AppDbContext db, IHttpContextAccessor httpContextAccessor)
{
    private const int MaxTextLength = 500;

    // Names and titles come from what people enter. Every change writes them again, so only the beginning is kept.
    private static readonly JsonSerializerOptions MetadataOptions = new() { Converters = { new ShortTextConverter() } };

    public async Task WriteAsync(string action, string entityType, string result, int? userId = null, string? entityId = null, int? initiativeId = null, object? metadata = null)
    {
        Add(action, entityType, result, userId, entityId, initiativeId, metadata);
        await db.SaveChangesAsync();
    }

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
