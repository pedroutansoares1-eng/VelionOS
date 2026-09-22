using System.ComponentModel.DataAnnotations;
using GestPro.Models;

namespace GestPro.ViewModels
{
    public class OrderItemViewModel
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Descrição é obrigatória")]
        public string Description { get; set; } = string.Empty;

        [Range(1, int.MaxValue, ErrorMessage = "A quantidade deve ser de no mínimo 1")]
        public int Quantity { get; set; } = 1;

        [Range(0, double.MaxValue, ErrorMessage = "O valor deve ser maior ou igual a 0")]
        public decimal UnitPrice { get; set; }
    }

    public class OrderCreateEditViewModel
    {
        public int Id { get; set; }

        public string OrderNumber { get; set; } = string.Empty;

        [Required(ErrorMessage = "Selecione um cliente")]
        public int CustomerId { get; set; }

        public DateTime OrderDate { get; set; } = DateTime.UtcNow;

        [Required]
        public string Status { get; set; } = "Pendente";

        public string? Observations { get; set; }

        public List<OrderItemViewModel> Items { get; set; } = new List<OrderItemViewModel>();
    }
}
