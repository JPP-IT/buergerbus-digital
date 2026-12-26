using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace BuergerbusAPI.Endpoints;

public static class AdminAuditLogEndpoints
{
    // The areas of the application name the same thing differently. Whoever filters means all of them.
    private static readonly Dictionary<string, string[]> OtherNames = new()
    {
        ["Created"] = ["AdminNotificationCreated"],
        ["Updated"] = ["DriverUpdated", "InitiativeAssigned", "SETTINGS_CHANGED", "EMAIL_SETTINGS_CHANGED", "EMAIL_TEMPLATE_UPDATED", "EMAIL_TEMPLATE_RESET",
            "AdminNotificationUpdated", "AdminNotificationActivated", "AdminNotificationDeactivated",
            // Of a ride, whose history calls them changes as well.
            "PassengerAdded", "PassengerUpdated", "PassengerRemoved", "PassengerDataDeleted", "VehicleAssigned", "VehicleRemoved",
            "DriverRemoved", "DriverSelfRegistrationCancelled", "CheckMarksChanged", "InitiativeDeleted"],
        ["User"] = ["Benutzer"],
    };
    private static string[] NamesOf(string filter) => [filter, .. OtherNames.GetValueOrDefault(filter, [])];

    public static IEndpointRouteBuilder MapAdminAuditLogEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/admin/audit-logs", async ([AsParameters] AuditLogQueryDto query, AppDbContext db, CancellationToken ct) =>
        {
            var page = InputRules.PageNumber(query.Page); var pageSize = Math.Clamp(query.PageSize, 1, 100);
            var logs = db.AuditLogs.AsNoTracking();
            if (query.FromUtc.HasValue) logs = logs.Where(x => x.TimestampUtc >= query.FromUtc);
            if (query.ToUtc.HasValue) logs = logs.Where(x => x.TimestampUtc <= query.ToUtc);
            if (query.UserId.HasValue) logs = logs.Where(x => x.UserId == query.UserId);
            if (query.InitiativeId.HasValue) logs = logs.Where(x => x.InitiativeId == query.InitiativeId);
            if (!string.IsNullOrWhiteSpace(query.Action)) { var actions = NamesOf(query.Action); logs = logs.Where(x => actions.Contains(x.Action)); }
            if (!string.IsNullOrWhiteSpace(query.EntityType)) { var types = NamesOf(query.EntityType); logs = logs.Where(x => types.Contains(x.EntityType)); }
            if (!string.IsNullOrWhiteSpace(query.Result)) logs = logs.Where(x => x.Result == query.Result);
            if (query.Search?.Trim() is { Length: > 0 } search)
            {
                logs = logs.Where(x => x.Action.Contains(search) || x.EntityType.Contains(search) || (x.EntityId != null && x.EntityId.Contains(search))
                    || db.Benutzer.Any(user => user.Id == x.UserId && user.Nutzername.Contains(search))
                    || db.Initiativen.Any(initiative => initiative.Id == x.InitiativeId && initiative.Name.Contains(search)));
            }
            var total = await logs.CountAsync(ct);
            var items = await (from log in logs orderby log.TimestampUtc descending, log.Id descending
                join user in db.Benutzer.AsNoTracking() on log.UserId equals user.Id into users from user in users.DefaultIfEmpty()
                join initiative in db.Initiativen.AsNoTracking() on log.InitiativeId equals initiative.Id into initiatives from initiative in initiatives.DefaultIfEmpty()
                select new AuditLogListItemDto(log.Id, log.TimestampUtc, log.UserId, user == null ? null : user.Nutzername, log.Action, log.EntityType, log.EntityId, log.InitiativeId, initiative == null ? null : initiative.Name, log.Result, log.CorrelationId))
                .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
            return Results.Ok(new PagedAuditLogResultDto(items, page, pageSize, total));
        }).RequireAuthorization("AdminOnly");
        app.MapGet("/api/v1/admin/audit-logs/{id:long}", async (long id, AppDbContext db, CancellationToken ct) =>
        {
            var item = await db.AuditLogs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (item is null) return Results.NotFound();
            var user = item.UserId is null ? null : await db.Benutzer.AsNoTracking().FirstOrDefaultAsync(x => x.Id == item.UserId, ct);
            var initiative = item.InitiativeId is null ? null : await db.Initiativen.AsNoTracking().FirstOrDefaultAsync(x => x.Id == item.InitiativeId, ct);
            return Results.Ok(new AuditLogDetailDto(item.Id,item.TimestampUtc,item.UserId,user?.Nutzername,item.Action,item.EntityType,item.EntityId,item.InitiativeId,initiative?.Name,item.Result,item.CorrelationId,SafeMetadata(item.MetadataJson)));
        }).RequireAuthorization("AdminOnly");
        return app;
    }
    private static IReadOnlyDictionary<string,string> SafeMetadata(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new Dictionary<string,string>();
        var blocked = new[] { "password", "token", "secret", "connection", "smtp", "cookie", "authorization" };
        try { using var doc = JsonDocument.Parse(json); return doc.RootElement.ValueKind != JsonValueKind.Object ? new Dictionary<string,string>() : doc.RootElement.EnumerateObject().Where(p => !blocked.Any(x => p.Name.Contains(x, StringComparison.OrdinalIgnoreCase))).ToDictionary(p => p.Name, p => SafeValue(p.Value)); }
        catch (JsonException) { return new Dictionary<string,string>(); }
    }
    private static string SafeValue(JsonElement value)
    {
        if (value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False) return value.ToString();
        if (value.ValueKind == JsonValueKind.Array) return string.Join(", ", value.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.Object ? RideChangeText(item) : SafeValue(item)));
        return value.ValueKind == JsonValueKind.Null ? string.Empty : "[ausgeblendet]";
    }
    // One change of a ride, see FahrtenEndpoints.RideChange. It has no personal data of passengers.
    private static string RideChangeText(JsonElement change)
    {
        string? Read(string name) => change.TryGetProperty(name, out var value) && value.ToString() is { Length: > 0 } text ? text : null;
        if (Read("feld") is not { } field) return "[ausgeblendet]";
        var old = Read("alt") ?? (Read("altFahrerId") is { } oldDriver ? $"Nr. {oldDriver}" : null);
        var current = Read("neu") ?? (Read("neuFahrerId") is { } newDriver ? $"Nr. {newDriver}" : null);
        return old is null && current is null ? field : $"{field}: {old ?? "-"} → {current ?? "-"}";
    }
}
