using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace GestPro.Models
{
    public class NotaFiscal
    {
        public int Id { get; set; }
        public int Numero { get; set; }
        [Required, StringLength(10)]
        public string Serie { get; set; } = "1";
        public DateTime DataEmissao { get; set; } = DateTime.UtcNow;
        public int ClienteId { get; set; }
        public Customer Cliente { get; set; } = null!;
        public int PedidoId { get; set; }
        public Order Pedido { get; set; } = null!;
        [Column(TypeName = "decimal(18,2)")]
        public decimal ValorTotal { get; set; }
        [Column(TypeName = "decimal(18,2)")]
        public decimal ValorICMS { get; set; }
        [Column(TypeName = "decimal(18,2)")]
        public decimal ValorIPI { get; set; }
        [Column(TypeName = "decimal(18,2)")]
        public decimal ValorPIS { get; set; }
        [Column(TypeName = "decimal(18,2)")]
        public decimal ValorCOFINS { get; set; }
        [Required, StringLength(20)]
        public string Status { get; set; } = "Emitida";
        [Required, StringLength(44)]
        public string ChaveAcesso { get; set; } = string.Empty;
        public DateTime? DataCancelamento { get; set; }
        public int? CanceladoPorId { get; set; }
        public User? CanceladoPor { get; set; }
        public string? JustificativaCancelamento { get; set; }
    }
}
