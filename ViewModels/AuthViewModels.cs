using System.ComponentModel.DataAnnotations;
using GestPro.Validation;

namespace GestPro.ViewModels
{
    public class LoginViewModel
    {
        [Required(ErrorMessage = "Informe o usuário ou e-mail")]
        [Display(Name = "Usuário ou e-mail")]
        public string Username { get; set; } = string.Empty;

        [Required(ErrorMessage = "Informe a senha")]
        [DataType(DataType.Password)]
        [Display(Name = "Senha")]
        public string Password { get; set; } = string.Empty;

        [Display(Name = "Lembrar de mim")]
        public bool RememberMe { get; set; }
    }

    public class LoginVerificationViewModel
    {
        [Required]
        public string ChallengeToken { get; set; } = string.Empty;

        [Required(ErrorMessage = "Informe o código enviado por e-mail")]
        [RegularExpression(@"^\d{6}$", ErrorMessage = "Informe o código de 6 dígitos")]
        [Display(Name = "Código de verificação")]
        public string Code { get; set; } = string.Empty;

        public bool RememberMe { get; set; }
        public string? ReturnUrl { get; set; }
    }

    public class UserCreateViewModel
    {
        [Required(ErrorMessage = "Informe o usuário")]
        [StringLength(20, MinimumLength = 4, ErrorMessage = "O usuário deve ter entre 4 e 20 caracteres")]
        [Username]
        public string Username { get; set; } = string.Empty;

        [Required(ErrorMessage = "Informe o e-mail")]
        [EmailAddress(ErrorMessage = "E-mail inválido")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Informe o nome completo")]
        [StringLength(ValidationRules.ComprimentoMaximoDoNome, ErrorMessage = ValidationRules.MensagemTamanhoDoNome)]
        [PersonName]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Selecione o nível de acesso")]
        public string Role { get; set; } = "Vendedor";

        [Required(ErrorMessage = "Informe a senha")]
        [StringLength(ValidationRules.ComprimentoMaximoDeSenha, ErrorMessage = ValidationRules.MensagemTamanhoDeSenha)]
        [StrongPassword]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Confirme a senha")]
        [DataType(DataType.Password)]
        [Compare("Password", ErrorMessage = "As senhas não conferem")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }

    public class UserEditViewModel
    {
        // Id não vem do formulário: entra pela rota ([FromRoute] no controller),
        // como o Edit de Customers, para evitar o sombreamento de Id no corpo.
        [Required(ErrorMessage = "Informe o nome completo")]
        [StringLength(ValidationRules.ComprimentoMaximoDoNome, ErrorMessage = ValidationRules.MensagemTamanhoDoNome)]
        [PersonName]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Informe o e-mail")]
        [EmailAddress(ErrorMessage = "E-mail inválido")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Selecione o nível de acesso")]
        public string Role { get; set; } = "Vendedor";

        // Opcional por definição: em branco (ou ausente) mantém a senha atual e
        // não rotaciona o SecurityStamp — mesmo comportamento de antes.
        [OptionalStrongPassword]
        [StringLength(ValidationRules.ComprimentoMaximoDeSenha, ErrorMessage = ValidationRules.MensagemTamanhoDeSenha)]
        [DataType(DataType.Password)]
        public string? NewPassword { get; set; }

        // Somente exibição (login imutável); nunca gravado a partir do form.
        public string Username { get; set; } = string.Empty;
    }

    public class ForgotPasswordViewModel
    {
        [Required(ErrorMessage = "Informe o e-mail cadastrado")]
        [EmailAddress(ErrorMessage = "E-mail inválido")]
        public string Email { get; set; } = string.Empty;
    }

    public class ResetPasswordViewModel
    {
        [Required]
        public string Token { get; set; } = string.Empty;

        [Required(ErrorMessage = "Informe o e-mail")]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Informe a nova senha")]
        [StringLength(ValidationRules.ComprimentoMaximoDeSenha, ErrorMessage = ValidationRules.MensagemTamanhoDeSenha)]
        [StrongPassword]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Confirme a nova senha")]
        [DataType(DataType.Password)]
        [Compare("Password", ErrorMessage = "As senhas não conferem")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }

    public class ChangePasswordViewModel
    {
        [Required(ErrorMessage = "Informe a senha atual")]
        [DataType(DataType.Password)]
        [Display(Name = "Senha atual")]
        public string CurrentPassword { get; set; } = string.Empty;

        [Required(ErrorMessage = "Informe a nova senha")]
        [StringLength(ValidationRules.ComprimentoMaximoDeSenha, ErrorMessage = ValidationRules.MensagemTamanhoDeSenha)]
        [StrongPassword]
        [DataType(DataType.Password)]
        [Display(Name = "Nova senha")]
        public string NewPassword { get; set; } = string.Empty;

        [Required(ErrorMessage = "Confirme a nova senha")]
        [DataType(DataType.Password)]
        [Compare(nameof(NewPassword), ErrorMessage = "As senhas não conferem")]
        public string ConfirmNewPassword { get; set; } = string.Empty;
    }
}
