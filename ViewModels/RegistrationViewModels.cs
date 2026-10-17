using System.ComponentModel.DataAnnotations;
using GestPro.Validation;

namespace GestPro.ViewModels
{
    public class RegisterViewModel
    {
        [Required(ErrorMessage = "Informe o nome completo")]
        [StringLength(150, MinimumLength = 3, ErrorMessage = "Informe um nome válido")]
        [Display(Name = "Nome completo")]
        public string FullName { get; set; } = string.Empty;
        [Required(ErrorMessage = "Informe o e-mail")]
        [EmailAddress(ErrorMessage = "E-mail inválido")]
        [Display(Name = "E-mail")]
        public string Email { get; set; } = string.Empty;
        [Required(ErrorMessage = "Informe a senha")]
        [StringLength(100, MinimumLength = 8, ErrorMessage = "A senha deve ter no mínimo 8 caracteres")]
        [StrongPassword]
        [DataType(DataType.Password)]
        [Display(Name = "Senha")]
        public string Password { get; set; } = string.Empty;
        [Required(ErrorMessage = "Confirme a senha")]
        [DataType(DataType.Password)]
        [Compare(nameof(Password), ErrorMessage = "As senhas não conferem")]
        [Display(Name = "Confirmar senha")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }

    public class ResendConfirmationViewModel
    {
        [Required(ErrorMessage = "Informe o e-mail")]
        [EmailAddress(ErrorMessage = "E-mail inválido")]
        public string Email { get; set; } = string.Empty;
    }
}
