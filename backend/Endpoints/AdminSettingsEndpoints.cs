using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
namespace BuergerbusAPI.Endpoints;
public static class AdminSettingsEndpoints
{
 public static IEndpointRouteBuilder MapAdminSettingsEndpoints(this IEndpointRouteBuilder app)
 {
  app.MapGet("/api/v1/admin/settings", async (SystemSettingsService service, CancellationToken ct) => Results.Ok(SystemSettingsService.ToDto(await service.ReadAsync(ct)))).RequireAuthorization("AdminOnly");
  app.MapPut("/api/v1/admin/settings", async (SystemSettingsDto request, HttpContext context, AppDbContext db, SystemSettingsService service, AuditService audit, CancellationToken ct) =>
  {
   if (!int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Forbid();
   try
   {
    // Together or not at all: a shorter period must not delete without a trace of who allowed it.
    await using var transaction = await db.Database.BeginTransactionAsync(ct);
    var (before, settings) = await service.UpdateAsync(request, userId, ct);
    var after = SystemSettingsService.ToDto(settings);
    // Who changed which value, e.g. a retention period, stays traceable with the old and the new value.
    var changes = Changes(before, after);
    if (changes.Count > 0) await audit.WriteAsync("SETTINGS_CHANGED", "SystemSettings", "success", userId, settings.Id.ToString(), metadata: changes);
    await transaction.CommitAsync(ct);
    return Results.Ok(after);
   }
   catch (ArgumentOutOfRangeException) { return Results.BadRequest("Die Einstellungen sind ungültig."); }
   finally { service.Forget(); }
  }).RequireAuthorization("AdminOnly");
  // APP_VERSION is set by start.sh. Only admins see it: nobody else needs to know which version runs.
  app.MapGet("/api/v1/admin/version", (IConfiguration configuration) => Results.Ok(new VersionDto(string.IsNullOrWhiteSpace(configuration["APP_VERSION"]) ? null : configuration["APP_VERSION"]!.Trim()))).RequireAuthorization("AdminOnly");
  return app;
 }

 // One entry per changed field, e.g. "auditLogRetentionDays": "180 → 30", so the details of the log show it as it is.
 private static Dictionary<string, string> Changes(SystemSettingsDto before, SystemSettingsDto after) => typeof(SystemSettingsDto).GetProperties()
  .Where(property => property.Name != nameof(SystemSettingsDto.UpdatedAtUtc))
  .Select(property => (Field: JsonNamingPolicy.CamelCase.ConvertName(property.Name), Before: property.GetValue(before), After: property.GetValue(after)))
  .Where(change => !Equals(change.Before, change.After))
  .ToDictionary(change => change.Field, change => $"{Show(change.Before)} → {Show(change.After)}");

 private static string Show(object? value) => value is bool flag ? (flag ? "an" : "aus") : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
}
