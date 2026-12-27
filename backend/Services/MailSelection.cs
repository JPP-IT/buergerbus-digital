using BuergerbusAPI.Models;

namespace BuergerbusAPI.Services;

/// <param name="Roles">Who gets these mails at all. Nobody else is asked about them.</param>
/// <param name="MailTypes">The types of the mails as in <see cref="EmailTemplateService"/>.</param>
public sealed record MailKind(Mailarten Art, string[] Roles, string[] MailTypes);

/// <summary>Which mails can be chosen in the profile (F12.3). Everything that is not in here always comes.</summary>
public static class MailSelection
{
    private static readonly string[] Drivers = [AuthUtils.FahrerRole];
    // Admins get these mails if an initiative has no disposition.
    private static readonly string[] Planners = [AuthUtils.DisponentRole, AuthUtils.AdminRole];

    /// <summary>In the order of the profile.</summary>
    public static readonly IReadOnlyList<MailKind> Kinds =
    [
        new(Mailarten.NeueFahrten, Drivers, [RideEvents.DriverAssigned]),
        new(Mailarten.EigeneAnmeldungen, Drivers, [RideEvents.SelfRegistered]),
        new(Mailarten.Aenderungen, Drivers, [RideEvents.Updated]),
        new(Mailarten.KurzfristigeAenderungen, Drivers, [RideEvents.ChangedAtShortNotice]),
        new(Mailarten.Absagen, Drivers, [RideEvents.Cancelled, RideEvents.DriverRemoved]),
        new(Mailarten.FahrerGesucht, Planners, [RideEvents.Reopened]),
        new(Mailarten.UebernommeneFahrten, Planners, [RideEvents.Taken]),
        new(Mailarten.Mietanfragen, Planners, ["RentalRequestReceived"])
    ];

    /// <summary>Mails that the administration has switched off for everybody are not offered either.</summary>
    public static IEnumerable<MailKind> OfferedTo(IReadOnlyCollection<string> roles, SystemSettings settings)
        => Kinds.Where(kind => kind.Roles.Any(role => roles.Contains(role, StringComparer.OrdinalIgnoreCase)) && kind.MailTypes.Any(type => IsSwitchedOn(settings, type)));

    /// <summary>Guests have no rides, and their rentals are in their own requests.</summary>
    public static bool HasDailyOverview(IReadOnlyCollection<string> roles)
        => Drivers.Concat(Planners).Any(role => roles.Contains(role, StringComparer.OrdinalIgnoreCase));

    /// <summary>The settings of the administration come before the choice of anybody.</summary>
    public static bool IsSwitchedOn(SystemSettings settings, string mailType) => mailType switch
    {
        RideEvents.DriverAssigned => settings.EnableDriverAssignmentEmails,
        RideEvents.SelfRegistered => settings.EnableSelfRegistrationEmails,
        _ => true
    };

    /// <summary>Whether somebody gets this mail. What cannot be chosen always comes.</summary>
    public static bool IsWanted(Mailarten deselected, string mailType)
        => !Kinds.Any(kind => kind.MailTypes.Contains(mailType) && deselected.HasFlag(kind.Art));

    /// <param name="choices">By the name of the kind, whether the mails shall come. Kinds that are not named stay as they are.</param>
    /// <returns>The new selection, or nothing if a name is unknown.</returns>
    public static Mailarten? Change(Mailarten deselected, IReadOnlyDictionary<string, bool> choices)
    {
        foreach (var (name, isWanted) in choices)
        {
            if (Kinds.FirstOrDefault(kind => kind.Art.ToString() == name) is not { Art: var art })
                return null;
            deselected = isWanted ? deselected & ~art : deselected | art;
        }

        return deselected;
    }
}
