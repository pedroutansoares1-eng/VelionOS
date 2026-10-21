namespace GestPro.Services
{
    /// <summary>Transporte usado para enviar e-mail.</summary>
    public enum ProvedorDeEmail
    {
        /// <summary>SMTP clássico (STARTTLS).</summary>
        Smtp,

        /// <summary>API HTTP transacional do Brevo (HTTPS 443).</summary>
        Brevo
    }

    /// <summary>
    /// Escolhe o transporte de e-mail a partir de <c>Email:Provider</c>
    /// (variável de ambiente <c>Email__Provider</c>).
    /// </summary>
    /// <remarks>
    /// Sem escolha explícita, a presença de <c>Brevo__ApiKey</c> decide: quem tem a
    /// chave quer a API HTTP, que é o caminho que funciona onde SMTP de saída é
    /// bloqueado. Valor desconhecido cai na detecção automática — não derruba o
    /// boot por causa de um typo.
    /// </remarks>
    public static class EmailSenderSelector
    {
        /// <summary>Chave de configuração (variável de ambiente: <c>Email__Provider</c>).</summary>
        public const string ChaveDeConfiguracao = "Email:Provider";

        /// <summary>Nome da variável de ambiente equivalente.</summary>
        public const string VariavelDeAmbiente = "Email__Provider";

        public static ProvedorDeEmail Escolher(IConfiguration configuration)
        {
            var texto = configuration[ChaveDeConfiguracao]?.Trim().ToLowerInvariant();
            if (texto is "brevo" or "brevo-api" or "api") return ProvedorDeEmail.Brevo;
            if (texto is "smtp") return ProvedorDeEmail.Smtp;

            var apiKey = configuration["Brevo:ApiKey"];
            return string.IsNullOrWhiteSpace(apiKey) ? ProvedorDeEmail.Smtp : ProvedorDeEmail.Brevo;
        }
    }
}
