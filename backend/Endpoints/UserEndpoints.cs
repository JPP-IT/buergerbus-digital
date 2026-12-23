using BuergerbusAPI.Services;
using System.Security.Claims;

namespace BuergerbusAPI.Endpoints;

/// <summary>
/// Registriert die Minimal-API-Endpunkte für Benutzerverwaltung, Profile und Rollenzuweisungen.
/// </summary>
public static partial class UserEndpoints
{
    public static IEndpointRouteBuilder MapUserEndpoints(this IEndpointRouteBuilder app)
    {
        MapCreateUserEndpoint(app);
        MapSendInvitationAgainEndpoint(app);
        MapUserReadEndpoints(app);
        MapMailSettingsEndpoints(app);
        MapUpdateAndDeleteUserEndpoints(app);
        MapUserRoleEndpoints(app);
        return app;
    }

    private static bool IsDisponentWithoutAdmin(ClaimsPrincipal principal)
        => !AuthUtils.IsAdmin(principal) && AuthUtils.IsDisponent(principal);
}
