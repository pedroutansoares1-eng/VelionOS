using System.ComponentModel.DataAnnotations;

namespace GestPro.Models
{
    /// <summary>
    /// Solicitação de diagnóstico enviada pelo formulário institucional.
    /// </summary>
    /// <remarks>
    /// Não é uma entidade persistida: o controlador valida, registra o lead no log
    /// estruturado e devolve o estado de sucesso. Integrações com CRM/e-mail
    /// corporativo devem consumir esse mesmo ponto (ver <c>HomeController.Contact</c>).
    /// </remarks>
    public class ContactRequest
    {
        [Required(ErrorMessage = "Informe seu nome completo")]
        [StringLength(120, MinimumLength = 3, ErrorMessage = "Informe entre 3 e 120 caracteres")]
        [Display(Name = "Seu nome completo")]
        public string Name { get; set; } = string.Empty;

        [Required(ErrorMessage = "Informe seu e-mail corporativo")]
        [EmailAddress(ErrorMessage = "Informe um e-mail válido")]
        [StringLength(160, ErrorMessage = "O e-mail deve ter no máximo 160 caracteres")]
        [Display(Name = "E-mail corporativo")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Informe seu telefone com DDD")]
        [StringLength(30, MinimumLength = 8, ErrorMessage = "Informe um telefone válido com DDD")]
        [Phone(ErrorMessage = "Informe um telefone válido, com DDD (somente números e símbolos)")]
        [Display(Name = "Telefone / WhatsApp com DDD")]
        public string Phone { get; set; } = string.Empty;

        [Required(ErrorMessage = "Informe o nome da sua empresa")]
        [StringLength(160, ErrorMessage = "O nome da empresa deve ter no máximo 160 caracteres")]
        [Display(Name = "Nome da sua empresa")]
        public string Company { get; set; } = string.Empty;

        [Required(ErrorMessage = "Selecione a área onde precisa de apoio")]
        [StringLength(60, ErrorMessage = "Selecione uma das áreas disponíveis")]
        [Display(Name = "Área onde mais precisa de apoio hoje")]
        public string Area { get; set; } = string.Empty;

        [StringLength(2000, ErrorMessage = "A mensagem deve ter no máximo 2.000 caracteres")]
        [Display(Name = "Mensagem ou principal desafio")]
        public string? Message { get; set; }
    }
}
