using System.ComponentModel.DataAnnotations;
using GestPro.Validation;

namespace GestPro.Models
{
    public class User
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Informe o nome de usuário")]
        [StringLength(20, MinimumLength = 4, ErrorMessage = "O usuário deve ter entre 4 e 20 caracteres")]
        [Username]
        public string Username { get; set; } = string.Empty;

        [Required]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;

        [Required]
        public string PasswordHash { get; set; } = string.Empty;

        [Required]
        public string FullName { get; set; } = string.Empty;

        [Required]
        public string Role { get; set; } = "Vendedor"; // "Admin" or "Vendedor"

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public int AccessFailedCount { get; set; }
        public DateTime? LockoutEnd { get; set; }
        public bool LockoutEnabled { get; set; } = true;

        public string? PasswordResetToken { get; set; }
        public DateTime? ResetTokenExpires { get; set; }
        public bool EmailConfirmado { get; set; }

        public ICollection<Order> Orders { get; set; } = new List<Order>();
        public ICollection<EmailConfirmationToken> EmailConfirmationTokens { get; set; } = new List<EmailConfirmationToken>();
        public ICollection<NotaFiscal> NotasFiscaisCanceladas { get; set; } = new List<NotaFiscal>();
    }
}
