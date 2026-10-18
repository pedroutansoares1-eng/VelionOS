using System.ComponentModel.DataAnnotations;
using GestPro.Services;
using GestPro.Validation;

namespace GestPro.Models
{
    public class Customer
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Nome é obrigatório")]
        [StringLength(100)]
        [CustomerName]
        public string Name { get; set; } = string.Empty;

        [Required(ErrorMessage = "Telefone é obrigatório")]
        [BrazilianPhone]
        public string? Phone { get; set; }

        [EmailAddress]
        public string? Email { get; set; }

        public string? Address { get; set; }

        [Display(Name = "CPF / CNPJ")]
        [ValidarCpfCnpj]
        public string? CpfCnpj { get; set; }

        /// <summary>
        /// Chave de unicidade de <see cref="CpfCnpj"/> (só dígitos) e de
        /// <see cref="Email"/> (minúsculo). Preenchida por
        /// <c>AppDbContext.SaveChanges</c>; ver <see cref="GestPro.Data.Normalization"/>.
        /// </summary>
        public string? CpfCnpjNormalized { get; set; }

        public string? EmailNormalized { get; set; }

        [Display(Name = "Observações Internas")]
        public string? Notes { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public ICollection<Order> Orders { get; set; } = new List<Order>();
        public ICollection<FinancialTransaction> FinancialTransactions { get; set; } = new List<FinancialTransaction>();
        public ICollection<NotaFiscal> NotasFiscais { get; set; } = new List<NotaFiscal>();
    }
}
