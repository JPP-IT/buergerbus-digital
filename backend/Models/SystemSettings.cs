namespace BuergerbusAPI.Models;

public class SystemSettings
{
    /// <summary>Start value of the retention periods for the change log and notifications.</summary>
    public const int DefaultRetentionDays = 180;

    public int Id { get; set; }
    public int TemporaryParticipantRetentionDays { get; set; } = 7;
    public int InactivePassengerRetentionDays { get; set; } = 60;
    public bool EnableDriverAssignmentEmails { get; set; } = true;
    public bool EnableSelfRegistrationEmails { get; set; } = true;
    public int DefaultRideDurationMinutes { get; set; } = 60;
    public bool ShowDashboardNotifications { get; set; } = true;
    public int MaxEmailAttempts { get; set; } = 5;
    public int EmailHistoryRetentionDays { get; set; } = 180;
    public int MaxEmailsPerMinute { get; set; } = 100;
    public bool EnableEmailHistoryCleanup { get; set; } = true;
    public int AuditLogRetentionDays { get; set; } = DefaultRetentionDays;
    public int NotificationRetentionDays { get; set; } = DefaultRetentionDays;
    public DateTime UpdatedAtUtc { get; set; }
    public int? UpdatedByUserId { get; set; }
}
