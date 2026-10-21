using System.Net;
using System.Text.Json;
using GestPro.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;

namespace GestPro.Tests;

/// <summary>Ajudantes comuns aos testes de e-mail.</summary>
internal static class EmailTestes
{
    public static IConfiguration Config(params (string Chave, string? Valor)[] pares)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(pares.ToDictionary(p => p.Chave, p => p.Valor))
            .Build();

    /// <summary>Ambiente de hosting mínimo para exercitar o caminho de Development.</summary>
    public sealed class AmbienteFake(string nome) : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = nome;
        public string ApplicationName { get; set; } = "GestPro";
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

/// <summary>
/// Escolha do transporte de e-mail.
/// </summary>
/// <remarks>
/// A escolha errada aqui é silenciosa: o sistema aceita o cadastro, o e-mail não
/// sai e ninguém descobre até o usuário reclamar. Por isso a presença da chave do
/// Brevo já seleciona a API HTTP, e um valor inválido não derruba o boot.
/// </remarks>
public class EmailSenderSelectorTests
{
    [Theory]
    [InlineData("brevo", ProvedorDeEmail.Brevo)]
    [InlineData("Brevo", ProvedorDeEmail.Brevo)]
    [InlineData("brevo-api", ProvedorDeEmail.Brevo)]
    [InlineData("api", ProvedorDeEmail.Brevo)]
    [InlineData("smtp", ProvedorDeEmail.Smtp)]
    [InlineData("SMTP", ProvedorDeEmail.Smtp)]
    public void EscolhaExplicita_EhRespeitada(string valor, ProvedorDeEmail esperado)
        => Assert.Equal(esperado, EmailSenderSelector.Escolher(
            EmailTestes.Config((EmailSenderSelector.ChaveDeConfiguracao, valor))));

    [Fact]
    public void SemEscolha_ComChaveDoBrevo_UsaApiHttp()
        => Assert.Equal(ProvedorDeEmail.Brevo, EmailSenderSelector.Escolher(
            EmailTestes.Config(("Brevo:ApiKey", "xkeysib-1"))));

    [Fact]
    public void SemEscolha_SemChave_UsaSmtp()
        => Assert.Equal(ProvedorDeEmail.Smtp, EmailSenderSelector.Escolher(EmailTestes.Config()));

    [Fact]
    public void ValorDesconhecido_CaiNaDeteccaoAutomatica()
        => Assert.Equal(ProvedorDeEmail.Brevo, EmailSenderSelector.Escolher(
            EmailTestes.Config((EmailSenderSelector.ChaveDeConfiguracao, "sendgrid"), ("Brevo:ApiKey", "xkeysib-1"))));
}

/// <summary>
/// Envio pela API HTTP do Brevo, com <see cref="HttpMessageHandler"/> falso — sem
/// rede e sem chave real.
/// </summary>
public class BrevoEmailSenderTests
{
    private const string Chave = "xkeysib-teste-123";
    private const string Remetente = "VelionOS@protonmail.com";

    private sealed record Pedido(string Url, string? ApiKey, string Corpo);

    private sealed class HandlerFake : HttpMessageHandler
    {
        public List<Pedido> Pedidos { get; } = new();

        public Queue<HttpResponseMessage> Respostas { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var corpo = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            Pedidos.Add(new Pedido(
                request.RequestUri!.ToString(),
                request.Headers.TryGetValues("api-key", out var valores) ? valores.Single() : null,
                corpo));

            return Respostas.Count > 0 ? Respostas.Dequeue() : new HttpResponseMessage(HttpStatusCode.Created);
        }
    }

    private static BrevoEmailSender Criar(
        HandlerFake handler, string ambiente = "Production", string? chave = Chave, string? remetente = Remetente)
        => new(
            new HttpClient(handler),
            EmailTestes.Config(("Brevo:ApiKey", chave), ("Brevo:From", remetente)),
            new EmailTestes.AmbienteFake(ambiente),
            NullLogger<BrevoEmailSender>.Instance);

    [Fact]
    public async Task Confirmacao_VaiParaAApiComChaveERemetente()
    {
        var handler = new HandlerFake();
        var sender = Criar(handler);

        await sender.SendConfirmationAsync(
            "cliente@exemplo.com", "https://app.exemplo.com/Account/ConfirmEmail?userId=7&token=abc");

        var pedido = Assert.Single(handler.Pedidos);
        Assert.Equal(BrevoEmailSender.Endpoint, pedido.Url);
        Assert.Equal(Chave, pedido.ApiKey);

        using var json = JsonDocument.Parse(pedido.Corpo);
        var raiz = json.RootElement;
        Assert.Equal(Remetente, raiz.GetProperty("sender").GetProperty("email").GetString());
        Assert.Equal("Vélion OS", raiz.GetProperty("sender").GetProperty("name").GetString());
        Assert.Equal("cliente@exemplo.com", raiz.GetProperty("to").EnumerateArray().Single()
            .GetProperty("email").GetString());
        Assert.Contains("Confirme seu e-mail", raiz.GetProperty("subject").GetString());
        Assert.Contains("token=abc", raiz.GetProperty("textContent").GetString());
    }

    [Fact]
    public async Task RecuperacaoDeSenha_UsaOMesmoTransporte()
    {
        var handler = new HandlerFake();
        var sender = Criar(handler);

        await sender.SendPasswordResetAsync("cliente@exemplo.com", "https://app.exemplo.com/reset?token=xyz");

        using var json = JsonDocument.Parse(Assert.Single(handler.Pedidos).Corpo);
        Assert.Contains("Recuperação de senha", json.RootElement.GetProperty("subject").GetString());
        Assert.Contains("token=xyz", json.RootElement.GetProperty("textContent").GetString());
    }

    [Fact]
    public async Task ErroDoProvedor_LancaComStatusSemVazarAChave()
    {
        var handler = new HandlerFake();
        handler.Respostas.Enqueue(new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("{\"message\":\"sender not valid\"}")
        });
        var sender = Criar(handler);

        var erro = await Assert.ThrowsAsync<HttpRequestException>(
            () => sender.SendPasswordResetAsync("cliente@exemplo.com", "https://app.exemplo.com/reset?token=xyz"));

        Assert.Contains("400", erro.Message);
        Assert.Contains("sender not valid", erro.Message);
        Assert.DoesNotContain(Chave, erro.Message);
    }

    [Fact]
    public async Task RateLimit_RepeteUmaVezAntesDeDesistir()
    {
        var handler = new HandlerFake();
        handler.Respostas.Enqueue(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        handler.Respostas.Enqueue(new HttpResponseMessage(HttpStatusCode.Created));
        var sender = Criar(handler);

        await sender.SendConfirmationAsync("cliente@exemplo.com", "https://app.exemplo.com/confirmar?token=abc");

        Assert.Equal(2, handler.Pedidos.Count);
    }

    [Fact]
    public async Task SemChaveEmProducao_LancaSemTentarEnviar()
    {
        var handler = new HandlerFake();
        var sender = Criar(handler, chave: null);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => sender.SendConfirmationAsync("cliente@exemplo.com", "https://app.exemplo.com/confirmar?token=abc"));
        Assert.Empty(handler.Pedidos);
    }

    [Fact]
    public async Task SemChaveEmDevelopment_NaoLancaENaoChamaAApi()
    {
        var handler = new HandlerFake();
        var sender = Criar(handler, ambiente: "Development", chave: null);

        await sender.SendConfirmationAsync("cliente@exemplo.com", "https://app.exemplo.com/confirmar?token=abc");

        Assert.Empty(handler.Pedidos);
    }
}

/// <summary>
/// Comportamento do transporte SMTP quando falta configuração: falha fechada em
/// produção, link no log em Development.
/// </summary>
public class SmtpEmailSenderTests
{
    [Fact]
    public async Task ProducaoSemConfiguracao_Lanca()
    {
        var sender = new SmtpEmailSender(
            EmailTestes.Config(), new EmailTestes.AmbienteFake("Production"), NullLogger<SmtpEmailSender>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => sender.SendConfirmationAsync("cliente@exemplo.com", "https://app.exemplo.com/confirmar?token=abc"));
    }

    [Fact]
    public async Task DevelopmentSemConfiguracao_NaoLanca()
    {
        var sender = new SmtpEmailSender(
            EmailTestes.Config(), new EmailTestes.AmbienteFake("Development"), NullLogger<SmtpEmailSender>.Instance);

        await sender.SendConfirmationAsync("cliente@exemplo.com", "https://app.exemplo.com/confirmar?token=abc");
    }
}
