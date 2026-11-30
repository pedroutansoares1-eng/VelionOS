using System.Net;
using GestPro.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace GestPro.Tests.Integration;

/// <summary>
/// Dá a cada cliente HTTP de teste o seu próprio IP, para que as requisições não
/// disputem a mesma partição do rate limiter.
/// </summary>
/// <remarks>
/// O limiter é chaveado por <c>Connection.RemoteIpAddress</c> — e no TestServer
/// esse valor é sempre nulo, então todos os clientes caíam na partição
/// "unknown". O efeito prático era que o número de logins de <b>todas</b> as
/// classes de teste somava contra o mesmo limite de 10/min: bastava adicionar um
/// teste que autenticasse para uma classe distante começar a receber 429 de forma
/// intermitente. Não era o teste que estava errado, e sim o compartilhamento.
///
/// O filtro roda na entrada do pipeline (antes do <c>UseRateLimiter</c>), então
/// cada cliente passa a ter a sua cota. Quem quiser testar o limite de propósito
/// usa <see cref="GestProWebAppFactory.CreateClientWithIp"/> com um IP fixo.
/// </remarks>
public sealed class TestClientIpStartupFilter : IStartupFilter
{
    /// <summary>Header usado para transportar o IP simulado do cliente.</summary>
    public const string HeaderName = "X-Test-Client";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, nextMiddleware) =>
        {
            if (context.Request.Headers.TryGetValue(HeaderName, out var value)
                && IPAddress.TryParse(value.ToString(), out var ip))
            {
                context.Connection.RemoteIpAddress = ip;
            }

            await nextMiddleware();
        });

        next(app);
    };
}

/// <summary>E-mail capturado em memória, no lugar do envio SMTP real.</summary>
public sealed record CapturedEmail(string Recipient, string Link);

/// <summary>
/// Substitui o <see cref="SmtpEmailSender"/> nos testes: guarda o que teria sido
/// enviado.
/// </summary>
/// <remarks>
/// Sem isso o fluxo de recuperação de senha não teria como ser verificado de
/// ponta a ponta — o token só existe no link enviado, e o banco guarda apenas o
/// hash dele.
/// </remarks>
public sealed class CapturingEmailSender : IEmailSender
{
    private readonly List<CapturedEmail> _confirmations = new();
    private readonly List<CapturedEmail> _passwordResets = new();
    private readonly List<CapturedEmail> _loginVerificationCodes = new();

    /// <summary>
    /// Faz os próximos envios falharem, como um servidor SMTP fora do ar.
    /// </summary>
    /// <remarks>
    /// O envio real lança quando o SMTP está indisponível ou sem configuração em
    /// produção. Sem esta chave o caminho "o e-mail falhou" não teria como ser
    /// exercitado, e era justamente ele que derrubava o cadastro com 500.
    /// </remarks>
    public bool FalharNoEnvio { get; set; }

    public IReadOnlyList<CapturedEmail> Confirmations
    {
        get { lock (_confirmations) return _confirmations.ToList(); }
    }

    public IReadOnlyList<CapturedEmail> PasswordResets
    {
        get { lock (_passwordResets) return _passwordResets.ToList(); }
    }

    public IReadOnlyList<CapturedEmail> LoginVerificationCodes
    {
        get { lock (_loginVerificationCodes) return _loginVerificationCodes.ToList(); }
    }

    public Task SendConfirmationAsync(string recipient, string confirmationLink, CancellationToken cancellationToken = default)
    {
        if (FalharNoEnvio) throw new InvalidOperationException("SMTP indisponível (dublê).");

        lock (_confirmations) _confirmations.Add(new CapturedEmail(recipient, confirmationLink));
        return Task.CompletedTask;
    }

    public Task SendPasswordResetAsync(string recipient, string resetLink, CancellationToken cancellationToken = default)
    {
        if (FalharNoEnvio) throw new InvalidOperationException("SMTP indisponível (dublê).");

        lock (_passwordResets) _passwordResets.Add(new CapturedEmail(recipient, resetLink));
        return Task.CompletedTask;
    }

    public Task SendLoginVerificationCodeAsync(string recipient, string code, CancellationToken cancellationToken = default)
    {
        if (FalharNoEnvio) throw new InvalidOperationException("SMTP indisponível (dublê).");

        lock (_loginVerificationCodes) _loginVerificationCodes.Add(new CapturedEmail(recipient, code));
        return Task.CompletedTask;
    }

    /// <summary>Último link de confirmação enviado para o destinatário.</summary>
    public string? LastConfirmationFor(string recipient)
    {
        lock (_confirmations)
        {
            return _confirmations.LastOrDefault(e => e.Recipient.Equals(recipient, StringComparison.OrdinalIgnoreCase))?.Link;
        }
    }

    /// <summary>Último link de recuperação enviado para o destinatário.</summary>
    public string? LastPasswordResetFor(string recipient)
    {
        lock (_passwordResets)
        {
            return _passwordResets.LastOrDefault(e => e.Recipient.Equals(recipient, StringComparison.OrdinalIgnoreCase))?.Link;
        }
    }

    public string? LastLoginVerificationCodeFor(string recipient)
    {
        lock (_loginVerificationCodes)
        {
            return _loginVerificationCodes.LastOrDefault(e => e.Recipient.Equals(recipient, StringComparison.OrdinalIgnoreCase))?.Link;
        }
    }
}

/// <summary>
/// Substitui a API pública da Receita nos testes.
/// </summary>
/// <remarks>
/// Sem isto, cadastrar um cliente com documento no teste faria uma chamada HTTP
/// real a receitaws.com.br: dependência de rede, de terceiro e de disponibilidade
/// alheia dentro da suíte. O dublê registra as consultas, e nem toda consulta
/// precisa do documento preenchido para o comportamento sob teste.
/// </remarks>
public sealed class FakeReceitaService : IReceitaService
{
    private readonly List<string> _consultas = new();

    /// <summary>Resultado devolvido nas próximas consultas (padrão: empresa regular).</summary>
    public ResultadoConsulta? ProximoResultado { get; set; } = new()
    {
        Status = "OK",
        Situacao = "REGULAR",
        Nome = "Cliente Retornado pela Receita",
        RazaoSocial = "Empresa Retornada pela Receita Ltda"
    };

    public IReadOnlyList<string> Consultas
    {
        get { lock (_consultas) return _consultas.ToList(); }
    }

    public Task<ResultadoConsulta?> ConsultarCpfAsync(string cpf) => Registrar("CPF:" + cpf);

    public Task<ResultadoConsulta?> ConsultarCnpjAsync(string cnpj) => Registrar("CNPJ:" + cnpj);

    private Task<ResultadoConsulta?> Registrar(string documento)
    {
        lock (_consultas) _consultas.Add(documento);
        return Task.FromResult(ProximoResultado);
    }
}
