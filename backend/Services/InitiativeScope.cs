namespace BuergerbusAPI.Services;

/// <summary>
/// Legt fest, ob der laufende Aufruf nur Daten einer Initiative sehen und ändern darf.
/// Der Datenbankkontext wendet die Grenze auf alle Abfragen an.
/// </summary>
public sealed class InitiativeScope(IHttpContextAccessor accessor)
{
    // Start-up and background services run outside a request. Admins work across all initiatives on purpose.
    public bool IsLimited => accessor.HttpContext is { } context
        && !AuthUtils.IsAdmin(context.User)
        && context.GetEndpoint()?.Metadata.GetMetadata<AcrossInitiativesMetadata>() is null;

    // Ids start at 1, so without a login or an initiative nothing matches.
    public int InitiativeId => accessor.HttpContext is { } context
        ? AuthUtils.GetInitiativeId(context.User) ?? 0
        : 0;
}

public sealed record AcrossInitiativesMetadata;

public static class InitiativeScopeExtensions
{
    /// <summary>
    /// Hebt die Grenze für einen ganzen Endpunkt auf. Nur für die Anmeldung und Links aus E-Mails:
    /// Dort steht noch nicht fest, zu welcher Initiative die Person gehört.
    /// </summary>
    public static TBuilder WorksAcrossInitiatives<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new AcrossInitiativesMetadata());
}
