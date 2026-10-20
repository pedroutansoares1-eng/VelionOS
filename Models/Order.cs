using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using GestPro.Validation;

namespace GestPro.Models
{
    public class Order
    {
        public int Id { get; set; }

        public string OrderNumber { get; set; } = string.Empty;

        [Required(ErrorMessage = "Cliente é obrigatório")]
        public int CustomerId { get; set; }
        public Customer? Customer { get; set; }

        public int UserId { get; set; }
        public User? User { get; set; }

        public DateTime OrderDate { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// Status do pedido, do catálogo em <see cref="OrderStatus"/>.
        /// </summary>
        /// <remarks>
        /// A anotação documenta a invariante na entidade, mas quem valida de verdade
        /// são os dois caminhos que aceitam o campo: o formulário de criar/editar
        /// (pela anotação no view model) e a troca de status, que valida contra
        /// <see cref="OrderStatus.Todos"/> no controller. Semeadura e testes gravam
        /// direto no banco e não passam por aqui.
        /// </remarks>
        [OrderStatus]
        public string Status { get; set; } = OrderStatus.Inicial;

        [Column(TypeName = "decimal(18,2)")]
        public decimal TotalAmount { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal AmountPaid { get; set; }

        public decimal BalanceDue => TotalAmount - AmountPaid;

        public string? Observations { get; set; }

        public ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();
        public ICollection<Payment> Payments { get; set; } = new List<Payment>();
        public ICollection<FinancialTransaction> FinancialTransactions { get; set; } = new List<FinancialTransaction>();
        public NotaFiscal? NotaFiscal { get; set; }
    }
}
