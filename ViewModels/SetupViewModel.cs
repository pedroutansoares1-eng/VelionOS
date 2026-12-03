using System.ComponentModel.DataAnnotations;
using GestPro.Validation;

namespace GestPro.ViewModels;

public class SetupViewModel
{
    [Required(ErrorMessage = "Informe o nome completo")]
    [StringLength(ValidationRules.ComprimentoMaximoDoNome, ErrorMessage = ValidationRules.MensagemTamanhoDoNome)]
    [PersonName]
    [Display(Name = "Nome completo")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Informe o usuário")]
    [StringLength(20, MinimumLength = 4, ErrorMessage = "O usuário deve ter entre 4 e 20 caracteres")]
    [Username]
    [Display(Name = "Usuário")]
    public string Username { get; set; } = "admin";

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

    [Display(Name = "Carregar dados de demonstração")]
    public bool LoadDemoData { get; set; } = true;
}
