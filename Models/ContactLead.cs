using System.ComponentModel.DataAnnotations;

namespace GestPro.Models
{
    /// <summary>
    /// Lead capturado pelo formulário institucional de contato.
    /// </summary>
    /// <remarks>
    /// Persistido para que a solicitação não se perca quando o transporte de e-mail
    /// não está configurado. O painel interno pode consumir esta tabela; a entrega
    /// por e-mail/CRM é um passo separado e opcional (ver <c>HomeController.Contact</c>).
    /// </remarks>
    public class ContactLead
    {
        public int Id { get; set; }

        [Required, StringLength(120)]
        public string Name { get; set; } = string.Empty;

        [Required, StringLength(160)]
        public string Email { get; set; } = string.Empty;

        [Required, StringLength(30)]
        public string Phone { get; set; } = string.Empty;

        [Required, StringLength(160)]
        public string Company { get; set; } = string.Empty;

        [Required, StringLength(60)]
        public string Area { get; set; } = string.Empty;

        [StringLength(2000)]
        public string? Message { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        /// <summary>IP de origem, para proteção contra abuso e auditoria de contato.</summary>
        [StringLength(64)]
        public string? SourceIp { get; set; }
    }
}
