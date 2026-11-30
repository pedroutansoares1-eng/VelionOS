using System.Net;
using System.Net.Mail;

namespace GestPro.Services
{
    public interface IEmailSender
    {
        Task SendConfirmationAsync(string recipient, string confirmationLink, CancellationToken cancellationToken = default);
        Task SendPasswordResetAsync(string recipient, string resetLink, CancellationToken cancellationToken = default);
        Task SendLoginVerificationCodeAsync(string recipient, string code, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Base dos transportes de e-mail: assuntos, corpos e o comportamento quando o
    /// transporte não está configurado.
    /// </summary>
    /// <remarks>
    /// Existe para que SMTP e API HTTP compartilhem o texto das mensagens e a
    /// decisão de falhar fechado em produção — sem duplicar o corpo dos e-mails em
    /// dois arquivos que podem divergir com o tempo.
    /// </remarks>
    public abstract class EmailSenderBase : IEmailSender
    {
        private readonly IWebHostEnvironment _environment;
        private readonly ILogger _logger;

        protected EmailSenderBase(IWebHostEnvironment environment, ILogger logger)
        {
            _environment = environment;
            _logger = logger;
        }

        /// <summary>Indica se o transporte tem o mínimo necessário para enviar.</summary>
        protected abstract bool Configurado { get; }

        /// <summary>Envia pelo transporte concreto. Deve lançar quando o envio falha.</summary>
        protected abstract Task EnviarPeloTransporteAsync(
            string recipient, string subject, string body, CancellationToken cancellationToken);

        public Task SendConfirmationAsync(string recipient, string confirmationLink, CancellationToken cancellationToken = default)
            => EnviarAsync(
                recipient,
                "Confirme seu e-mail - Vélion OS",
                $"Olá!\n\nConfirme seu e-mail acessando:\n{confirmationLink}\n\nO link expira em 24 horas.",
                "Link de confirmação",
                cancellationToken);

        public Task SendPasswordResetAsync(string recipient, string resetLink, CancellationToken cancellationToken = default)
            => EnviarAsync(
                recipient,
                "Recuperação de senha - Vélion OS",
                $"Olá!\n\nRedefina sua senha acessando:\n{resetLink}\n\nO link expira em 2 horas e só pode ser usado uma vez.\n" +
                "Se você não solicitou esta alteração, ignore este e-mail — sua senha permanece inalterada.",
                "Link de recuperação",
                cancellationToken);

        public async Task SendLoginVerificationCodeAsync(
            string recipient, string code, CancellationToken cancellationToken = default)
        {
            if (!Configurado)
            {
                // Nunca registrar o código: ao contrário de links de teste, ele é
                // uma credencial de uso único e curta.
                _logger.LogWarning("Código de verificação de login não enviado: serviço de e-mail não configurado.");
                throw new InvalidOperationException("O serviço de e-mail não está configurado.");
            }

            await EnviarPeloTransporteAsync(
                recipient,
                "Código de verificação de login - Vélion OS",
                $"Seu código de verificação é: {code}\n\nEle expira em 10 minutos e só pode ser usado uma vez. " +
                "Se você não tentou entrar, ignore esta mensagem.",
                cancellationToken);
        }

        private async Task EnviarAsync(
            string recipient, string subject, string body, string linkLabel, CancellationToken cancellationToken)
        {
            if (!Configurado)
            {
                if (_environment.IsDevelopment())
                {
                    // Em Development o link vai para o log: dá para testar o fluxo
                    // inteiro sem provedor e sem rede.
                    _logger.LogInformation("{Label} para {Recipient}: {Link}", linkLabel, recipient, body);
                    return;
                }

                throw new InvalidOperationException("O serviço de e-mail não está configurado.");
            }

            await EnviarPeloTransporteAsync(recipient, subject, body, cancellationToken);
        }
    }

    /// <summary>
    /// Transporte SMTP clássico (STARTTLS). Porta 465 (TLS implícito) não funciona
    /// com <see cref="SmtpClient"/>.
    /// </summary>
    public sealed class SmtpEmailSender : EmailSenderBase
    {
        private readonly string? _host;
        private readonly int _port;
        private readonly string? _user;
        private readonly string? _password;
        private readonly string? _from;

        public SmtpEmailSender(IConfiguration configuration, IWebHostEnvironment environment, ILogger<SmtpEmailSender> logger)
            : base(environment, logger)
        {
            _host = configuration["Smtp:Host"] ?? Environment.GetEnvironmentVariable("Smtp__Host");
            var portText = configuration["Smtp:Port"] ?? Environment.GetEnvironmentVariable("Smtp__Port");
            _user = configuration["Smtp:User"] ?? Environment.GetEnvironmentVariable("Smtp__User");
            _password = configuration["Smtp:Password"] ?? Environment.GetEnvironmentVariable("Smtp__Password");
            _from = configuration["Smtp:From"] ?? Environment.GetEnvironmentVariable("Smtp__From") ?? _user;
            _port = int.TryParse(portText, out var port) ? port : 0;
        }

        protected override bool Configurado =>
            !string.IsNullOrWhiteSpace(_host) && !string.IsNullOrWhiteSpace(_from) && _port > 0;

        protected override async Task EnviarPeloTransporteAsync(
            string recipient, string subject, string body, CancellationToken cancellationToken)
        {
            using var client = new SmtpClient(_host!, _port)
            {
                EnableSsl = true,
                Credentials = string.IsNullOrWhiteSpace(_user)
                    ? CredentialCache.DefaultNetworkCredentials
                    : new NetworkCredential(_user, _password)
            };
            using var message = new MailMessage(_from!, recipient)
            {
                Subject = subject,
                Body = body,
                IsBodyHtml = false
            };
            await client.SendMailAsync(message, cancellationToken);
        }
    }
}
