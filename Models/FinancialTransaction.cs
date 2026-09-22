using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace GestPro.Models
{
    public class FinancialTransaction
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Descrição é obrigatória")]
        public string Description { get; set; } = string.Empty;

        [Required]
        public string Type { get; set; } = "Entrada"; // Entrada, Saída

        [Required]
        public string Category { get; set; } = "Vendas"; // Vendas, Suprimentos, Aluguel, Salários, Outros

        [Column(TypeName = "decimal(18,2)")]
        [Range(0.01, double.MaxValue, ErrorMessage = "Valor deve ser maior que zero")]
        public decimal Amount { get; set; }

        public DateTime Date { get; set; } = DateTime.UtcNow;

        public int? OrderId { get; set; }
        public Order? Order { get; set; }

        public int? CustomerId { get; set; }
        public Customer? Customer { get; set; }

        public string? Notes { get; set; }
    }
}
