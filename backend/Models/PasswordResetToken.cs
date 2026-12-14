namespace BuergerbusAPI.Models
{
    public enum PasswordResetTokenPurpose
    {
        PasswordReset = 0,
        Invitation = 1
    }

    public class PasswordResetToken
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public string TokenHash { get; set; } = string.Empty;
        public PasswordResetTokenPurpose Purpose { get; set; }
        public DateTime ExpiresAt { get; set; }
        public DateTime? UsedAt { get; set; }
        public DateTime CreatedAt { get; set; }

        public Benutzer? Benutzer { get; set; }
    }
}
