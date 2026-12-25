namespace BuergerbusAPI.Services;

/// <summary>
/// Which mails do not wait (F12.5): they leave before all others. Everything about a ride or a rental that begins soon is
/// urgent, see <see cref="RideEvents.ShortNotice"/>. In addition those in here, however far away the day is.
/// </summary>
public static class MailUrgency
{
    private static readonly string[] Always =
    [
        // Without them nobody gets into the application.
        "UserCreated", "PasswordReset",
        // The ride was about to begin, even if it is on a later day now.
        RideEvents.ChangedAtShortNotice,
        // A guest waits for the answer and plans with it.
        "RentalRequestAccepted", "RentalRequestRejected", "RentalRequestCancelled"
    ];

    /// <param name="mailType">As in <see cref="EmailTemplateService"/>.</param>
    /// <param name="beginsSoon">Whether the ride or the rental it is about begins soon. Of several rides one is enough.</param>
    public static bool IsUrgent(string mailType, bool beginsSoon) => beginsSoon || Always.Contains(mailType);
}
