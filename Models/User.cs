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

        /// <summary>
        /// Chave de unicidade de <see cref="Username"/> e <see cref="Email"/>:
        /// minúsculas e sem espaços nas pontas. É o que o índice único protege.
        /// </summary>
        /// <remarks>
        /// Preenchida automaticamente por <c>AppDbContext.SaveChanges</c>, nunca
        /// pelo formulário. A comparação no banco é feita nesta coluna em vez de
        /// <c>lower(Username)</c> porque só assim o índice é usado — e, o mais
        /// importante, a unicidade passa a ser caso-insensível de verdade: o
        /// índice antigo em <c>Email</c>/<c>Username</c> aceitava
        /// "Admin@x.com" e "admin@x.com" como contas distintas.
        /// </remarks>
        public string UsernameNormalized { get; set; } = string.Empty;

        public string EmailNormalized { get; set; } = string.Empty;

        [Required]
        public string PasswordHash { get; set; } = string.Empty;

        // A tela de edição recebe o nome como parâmetro solto (não model-bound), então
        // quem valida de verdade nesse caminho é a checagem explícita no controller,
        // com a mesma ValidationRules.IsPersonName. A anotação fica aqui pelo mesmo
        // motivo do [Required] acima: descrever a restrição da entidade.
        [Required]
        [PersonName]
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

        /// <summary>
        /// Rotacionado a cada mudança de senha. O cookie de sessão carrega o
        /// stamp como claim e é rejeitado quando o banco tem outro valor,
        /// derrubando imediatamente todas as sessões abertas.
        /// </summary>
        public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");

        public ICollection<Order> Orders { get; set; } = new List<Order>();
        public ICollection<EmailConfirmationToken> EmailConfirmationTokens { get; set; } = new List<EmailConfirmationToken>();
        public ICollection<NotaFiscal> NotasFiscaisCanceladas { get; set; } = new List<NotaFiscal>();
    }
}
