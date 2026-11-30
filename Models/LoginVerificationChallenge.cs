using System.ComponentModel.DataAnnotations;

namespace GestPro.Models
{
    public class LoginVerificationChallenge
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        [Required]
        public string ChallengeTokenHash { get; set; } = string.Empty;

        [Required]
        public string ProtectedCode { get; set; } = string.Empty;

        [Required]
        public string SecurityStamp { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime ExpiresAt { get; set; }
        public DateTime LastSentAt { get; set; }
        public DateTime? UsedAt { get; set; }
        public int Attempts { get; set; }
        public int ResendCount { get; set; }
    }
}
