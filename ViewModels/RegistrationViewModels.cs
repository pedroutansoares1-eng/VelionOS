using System.ComponentModel.DataAnnotations;
using GestPro.Validation;

namespace GestPro.ViewModels
{
    public class RegisterViewModel
    {
        [Required(ErrorMessage = "Informe o nome completo")]
        // O mínimo de caracteres saiu daqui: quem decide o conteúdo do nome é
        // [PersonName], para a mensagem do campo ser uma só e dizer o que está errado.
        [StringLength(ValidationRules.ComprimentoMaximoDoNome, ErrorMessage = ValidationRules.MensagemTamanhoDoNome)]
        [PersonName]
        [Display(Name = "Nome completo")]
        public string FullName { get; set; } = string.Empty;
        [Required(ErrorMessage = "Informe o e-mail")]
        [EmailAddress(ErrorMessage = "E-mail inválido")]
        [Display(Name = "E-mail")]
        public string Email { get; set; } = string.Empty;
        [Required(ErrorMessage = "Informe a senha")]
        [StringLength(ValidationRules.ComprimentoMaximoDeSenha, ErrorMessage = ValidationRules.MensagemTamanhoDeSenha)]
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
