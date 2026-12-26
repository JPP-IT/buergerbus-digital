namespace BuergerbusAPI.Models
{
    public class Notification
    {
        public Guid Id { get; set; }
        public string Type { get; set; } = string.Empty;
        public string Subject { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public int CreatedByUserId { get; set; }
        // Only for a broadcast of the disposition: its initiative, whose disposition sees it among the sent ones (F17). Missing for
        // those of the administration and for all other mails, for example invitations, which only the administration sees.
        public int? InitiativeId { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? SentAt { get; set; }
        public string Status { get; set; } = string.Empty;
        public string RecipientGroup { get; set; } = string.Empty;

        public List<NotificationRecipient> Recipients { get; set; } = new();
    }
}