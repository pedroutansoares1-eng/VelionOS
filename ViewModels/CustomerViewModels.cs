using System.ComponentModel.DataAnnotations;
using GestPro.Services;
using GestPro.Validation;

namespace GestPro.ViewModels
{
    /// <summary>
    /// Campos do formulário de criação de cliente. Antes o POST recebia a
    /// entidade <c>Customer</c> diretamente e o binder gravava Id (e
    /// CreatedAt) do formulário no banco — mass assignment. Os atributos são
    /// os mesmos da entidade (e do fluxo de Edit, que mapeia campo a campo).
    /// </summary>
    public class CreateCustomerViewModel
    {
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

        [Display(Name = "Observações Internas")]
        public string? Notes { get; set; }
    }
}
