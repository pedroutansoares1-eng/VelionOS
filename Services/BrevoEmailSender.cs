using System.Net.Http.Json;

namespace GestPro.Services
{
    /// <summary>
    /// Envia e-mail pela API HTTP transacional do Brevo
    /// (<c>POST https://api.brevo.com/v3/smtp/email</c>).
    /// </summary>
    /// <remarks>
    /// Existe porque SMTP de saída é bloqueado em planos gratuitos de hospedagem
    /// (Render Free bloqueia 25/465/587) e, quando liberado, costuma exigir
    /// allowlist de IP — inviável com IP de saída dinâmico. A API usa HTTPS na 443
    /// e autentica por chave, então funciona em qualquer host.
    ///
    /// A chave nunca é logada. Em caso de falha, o log traz o status e o corpo da
    /// resposta do Brevo, que é o que permite diagnosticar remetente não validado
    /// (400) ou chave revogada (401).
    /// </remarks>
    public sealed class BrevoEmailSender : EmailSenderBase
    {
        /// <summary>Endpoint da API transacional do Brevo.</summary>
        public const string Endpoint = "https://api.brevo.com/v3/smtp/email";

        private readonly HttpClient _http;
        private readonly ILogger<BrevoEmailSender> _logger;
        private readonly string? _apiKey;
        private readonly string? _from;
        private readonly string _fromName;

        public BrevoEmailSender(
            HttpClient http,
            IConfiguration configuration,
            IWebHostEnvironment environment,
            ILogger<BrevoEmailSender> logger)
            : base(environment, logger)
        {
            _http = http;
            _logger = logger;
            _apiKey = configuration["Brevo:ApiKey"] ?? Environment.GetEnvironmentVariable("Brevo__ApiKey");
            // O remetente pode ser o mesmo do SMTP: quem já configurou um endereço
            // verificado no Brevo não precisa repetir a informação.
            _from = configuration["Brevo:From"] ?? Environment.GetEnvironmentVariable("Brevo__From")
                ?? configuration["Smtp:From"] ?? Environment.GetEnvironmentVariable("Smtp__From");
            _fromName = configuration["Brevo:FromName"] ?? Environment.GetEnvironmentVariable("Brevo__FromName")
                ?? "Vélion OS";
        }

        protected override bool Configurado =>
            !string.IsNullOrWhiteSpace(_apiKey) && !string.IsNullOrWhiteSpace(_from);

        protected override async Task EnviarPeloTransporteAsync(
            string recipient, string subject, string body, CancellationToken cancellationToken)
        {
            // Propriedades em minúsculas porque são os nomes que a API espera.
            var mensagem = new
            {
                sender = new { name = _fromName, email = _from },
                to = new[] { new { email = recipient } },
                subject,
                textContent = body
            };

            for (var tentativa = 1; ; tentativa++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
                request.Headers.Add("api-key", _apiKey);
                request.Content = JsonContent.Create(mensagem);

                using var response = await _http.SendAsync(request, cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation(
                        "E-mail aceito pela API do Brevo para {Recipient} (status {Status})",
                        recipient, (int)response.StatusCode);
                    return;
                }

                var detalhe = await response.Content.ReadAsStringAsync(cancellationToken);

                // 429 é o único caso seguro para repetir: a requisição foi recusada
                // antes do envio. Repetir um 5xx poderia duplicar o e-mail, porque
                // não há chave de idempotência na API.
                if ((int)response.StatusCode == 429 && tentativa == 1)
                {
                    _logger.LogWarning("Brevo limitou a taxa de envio; repetindo uma vez.");
                    await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
                    continue;
                }

                throw new HttpRequestException(
                    $"Brevo recusou o envio ({(int)response.StatusCode} {response.StatusCode}): {Truncar(detalhe)}");
            }
        }

        private static string Truncar(string texto) =>
            texto.Length <= 300 ? texto : string.Concat(texto.AsSpan(0, 300), "...");
    }
}
