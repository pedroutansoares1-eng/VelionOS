using System.ComponentModel.DataAnnotations;
using GestPro.Models;
using GestPro.Validation;

namespace GestPro.ViewModels
{
    public class OrderItemViewModel
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Descrição é obrigatória")]
        public string Description { get; set; } = string.Empty;

        [Range(1, ValidationRules.QuantidadeMaximaPorItem, ErrorMessage = ValidationRules.MensagemQuantidadeForaDoLimite)]
        public int Quantity { get; set; } = 1;

        /// <summary>
        /// Preço unitário. O teto existe para a soma dos itens não estourar
        /// <see cref="decimal"/> (o <c>[Range]</c> com <c>typeof(decimal)</c> era
        /// convertido pela cultura corrente e derrubava toda validação de pedido).
        /// </summary>
        [ValorEmDinheiro]
        public decimal UnitPrice { get; set; }
    }

    public class OrderCreateEditViewModel
    {
        public int Id { get; set; }

        /// <summary>
        /// Número do pedido. Vazio vira um número gerado pelo controller, e a
        /// colisão com um número já usado é resolvida no INSERT; o limite aqui é
        /// só para um POST forjado não gravar um texto sem tamanho.
        /// </summary>
        [StringLength(30, ErrorMessage = "O número do pedido deve ter no máximo 30 caracteres")]
        public string OrderNumber { get; set; } = string.Empty;

        [Required(ErrorMessage = "Selecione um cliente")]
        public int CustomerId { get; set; }

        public DateTime OrderDate { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// Status do pedido, validado contra o catálogo (<see cref="OrderStatus.Todos"/>).
        /// </summary>
        /// <remarks>
        /// O <c>[Required]</c> saiu porque o <see cref="OrderStatusAttribute"/> já
        /// recusa vazio e em pt-BR — o <c>[Required]</c> sem mensagem própria caía no
        /// texto padrão do framework, em inglês.
        /// </remarks>
        [OrderStatus]
        public string Status { get; set; } = OrderStatus.Inicial;

        public string? Observations { get; set; }

        public List<OrderItemViewModel> Items { get; set; } = new List<OrderItemViewModel>();
    }
}
