using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using System.Security.Claims;
namespace BuergerbusAPI.Endpoints;
public static class AdminSettingsEndpoints
{
 public static IEndpointRouteBuilder MapAdminSettingsEndpoints(this IEndpointRouteBuilder app)
 {
  app.MapGet("/api/v1/admin/settings", async (SystemSettingsService service, CancellationToken ct) => Results.Ok(SystemSettingsService.ToDto(await service.GetAsync(ct)))).RequireAuthorization("AdminOnly");
  app.MapPut("/api/v1/admin/settings", async (SystemSettingsDto request, HttpContext context, SystemSettingsService service, AuditService audit, CancellationToken ct) =>
  {
   if (!int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Forbid();
   try
   {
    var before = SystemSettingsService.ToDto(await service.GetAsync(ct));
    var settings = await service.UpdateAsync(request, userId, ct);
    var after = SystemSettingsService.ToDto(settings);
    // Who changed which value, e.g. a retention period, stays traceable with the old and the new value.
    await audit.WriteAsync("SETTINGS_CHANGED", "SystemSettings", "success", userId, settings.Id.ToString(), metadata: new { changes = Changes(before, after) });
    return Results.Ok(after);
   }
   catch (ArgumentOutOfRangeException) { return Results.BadRequest("Die Einstellungen sind ungültig."); }
  }).RequireAuthorization("AdminOnly");
  return app;
 }

 private static object[] Changes(SystemSettingsDto before, SystemSettingsDto after) => typeof(SystemSettingsDto).GetProperties()
  .Where(property => property.Name != nameof(SystemSettingsDto.UpdatedAtUtc))
  .Select(property => (Field: property.Name, Before: property.GetValue(before), After: property.GetValue(after)))
  .Where(change => !Equals(change.Before, change.After))
  .Select(change => (object)new { field = change.Field, before = change.Before, after = change.After })
  .ToArray();
}
