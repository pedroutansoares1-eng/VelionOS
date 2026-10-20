using System.Net;
using System.Net.Mail;

namespace GestPro.Services
{
    public interface IEmailSender
    {
        Task SendConfirmationAsync(string recipient, string confirmationLink, CancellationToken cancellationToken = default);
        Task SendPasswordResetAsync(string recipient, string resetLink, CancellationToken cancellationToken = default);
    }

    public sealed class SmtpEmailSender : IEmailSender
    {
        private readonly IConfiguration _configuration;
        private readonly IWebHostEnvironment _environment;
        private readonly ILogger<SmtpEmailSender> _logger;

        public SmtpEmailSender(IConfiguration configuration, IWebHostEnvironment environment, ILogger<SmtpEmailSender> logger)
        {
            _configuration = configuration;
            _environment = environment;
            _logger = logger;
        }

        public Task SendConfirmationAsync(string recipient, string confirmationLink, CancellationToken cancellationToken = default)
            => SendAsync(
                recipient,
                "Confirme seu e-mail - Vélion OS",
                $"Olá!\n\nConfirme seu e-mail acessando:\n{confirmationLink}\n\nO link expira em 24 horas.",
                "Link de confirmação",
                cancellationToken);

        public Task SendPasswordResetAsync(string recipient, string resetLink, CancellationToken cancellationToken = default)
            => SendAsync(
                recipient,
                "Recuperação de senha - Vélion OS",
                $"Olá!\n\nRedefina sua senha acessando:\n{resetLink}\n\nO link expira em 2 horas e só pode ser usado uma vez.\n" +
                "Se você não solicitou esta alteração, ignore este e-mail — sua senha permanece inalterada.",
                "Link de recuperação",
                cancellationToken);

        private async Task SendAsync(string recipient, string subject, string body, string linkLabel, CancellationToken cancellationToken)
        {
            var host = _configuration["Smtp:Host"] ?? Environment.GetEnvironmentVariable("Smtp__Host");
            var portText = _configuration["Smtp:Port"] ?? Environment.GetEnvironmentVariable("Smtp__Port");
            var user = _configuration["Smtp:User"] ?? Environment.GetEnvironmentVariable("Smtp__User");
            var password = _configuration["Smtp:Password"] ?? Environment.GetEnvironmentVariable("Smtp__Password");
            var from = _configuration["Smtp:From"] ?? Environment.GetEnvironmentVariable("Smtp__From") ?? user;

            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(from) || !int.TryParse(portText, out var port))
            {
                if (_environment.IsDevelopment())
                {
                    _logger.LogInformation("{Label} para {Recipient}: {Link}", linkLabel, recipient, body);
                    return;
                }
                throw new InvalidOperationException("O serviço de e-mail não está configurado.");
            }

            using var client = new SmtpClient(host, port)
            {
                EnableSsl = true,
                Credentials = string.IsNullOrWhiteSpace(user) ? CredentialCache.DefaultNetworkCredentials : new NetworkCredential(user, password)
            };
            using var message = new MailMessage(from, recipient)
            {
                Subject = subject,
                Body = body,
                IsBodyHtml = false
            };
            await client.SendMailAsync(message, cancellationToken);
        }
    }
}
