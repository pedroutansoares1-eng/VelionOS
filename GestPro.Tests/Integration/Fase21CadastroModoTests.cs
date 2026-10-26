using System.Net;
using GestPro.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

/// <summary>
/// Cadastro público sem depender de e-mail: aprovação pelo administrador e
/// acesso imediato, além do modo padrão (confirmação por e-mail) intacto.
/// </summary>
/// <remarks>
/// O modo existe porque a confirmação por e-mail precisa de SMTP de saída, que
/// planos gratuitos de hospedagem bloqueiam (Render Free: 25/465/587). Sem
/// alternativa, toda conta criada pela tela ficava presa em "confirme seu email"
/// sem ninguém capaz de confirmar.
///
/// Cada teste sobe a aplicação com o seu modo: a política é lida da configuração
/// a cada requisição, então o mesmo binário serve aos três fluxos.
/// </remarks>
[Collection(nameof(IntegrationCollection))]
public class Fase21CadastroModoTests
{
    private const string Senha = "Senha#Forte2026";

    /// <summary>Fábrica que sobe a aplicação com um modo de cadastro específico.</summary>
    private sealed class FabricaComModo(string modo) : GestProWebAppFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Cadastro:Modo"] = modo }));
        }
    }

    private static HttpClient NovoCliente(GestProWebAppFactory factory) => factory.CreateClient(
        new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

    private static async Task<T> ComDbAsync<T>(GestProWebAppFactory factory, Func<AppDbContext, Task<T>> acao)
    {
        using var escopo = factory.Services.CreateScope();
        return await acao(escopo.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static string NovoEmail(string prefixo) => $"{prefixo}{Guid.NewGuid():N}"[..18] + "@exemplo.com";

    private static async Task<HttpResponseMessage> CadastrarAsync(HttpClient client, string email)
    {
        var token = await client.GetAntiForgeryTokenAsync("/Account/Register");
        return await client.PostAsync("/Account/Register", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["FullName"] = "Usuário de Teste",
                ["Email"] = email,
                ["Password"] = Senha,
                ["ConfirmPassword"] = Senha,
                ["__RequestVerificationToken"] = token
            }));
    }

    private static async Task<HttpResponseMessage> EntrarAsync(HttpClient client, string usuario, string senha)
    {
        var token = await client.GetAntiForgeryTokenAsync("/Account/Login");
        return await client.PostAsync("/Account/Login", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Username"] = usuario,
                ["Password"] = senha,
                ["__RequestVerificationToken"] = token
            }));
    }

    [Fact]
    public async Task AprovacaoAdmin_CadastroEsperaAdminLiberar()
    {
        using var factory = new FabricaComModo("AprovacaoAdmin");
        var email = NovoEmail("aprov");

        using var cliente = NovoCliente(factory);
        Assert.Equal(HttpStatusCode.Redirect, (await CadastrarAsync(cliente, email)).StatusCode);

        var pendente = await ComDbAsync(factory, db => db.Users.AsNoTracking().SingleAsync(u => u.Email == email));
        Assert.False(pendente.EmailConfirmado);

        // Nenhum e-mail é tentado neste modo.
        Assert.Empty(factory.Services.GetRequiredService<CapturingEmailSender>().Confirmations);

        // Sem aprovação, o login é recusado com a mensagem do modo.
        using var tentativa = NovoCliente(factory);
        var negado = await EntrarAsync(tentativa, pendente.Username, Senha);
        Assert.Equal(HttpStatusCode.OK, negado.StatusCode);
        var html = WebUtility.HtmlDecode(await negado.Content.ReadAsStringAsync());
        Assert.Contains("aguardando aprovação de um administrador", html);

        // E a opção de reenviar confirmação por e-mail some da tela de acesso.
        Assert.DoesNotContain("Reenviar email de confirmação", html);

        // O admin libera em /Users.
        var admin = await factory.GetAuthenticatedClientAsync(
            GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);
        var token = await admin.GetAntiForgeryTokenAsync("/Users");
        var aprovacao = await admin.PostAsync($"/Users/Aprovar/{pendente.Id}", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));
        Assert.Equal(HttpStatusCode.Redirect, aprovacao.StatusCode);

        var liberado = await ComDbAsync(factory, db =>
            db.Users.AsNoTracking().SingleAsync(u => u.Id == pendente.Id));
        Assert.True(liberado.EmailConfirmado);

        using var depois = NovoCliente(factory);
        var entrada = await EntrarAsync(depois, pendente.Username, Senha);
        Assert.Equal(HttpStatusCode.Redirect, entrada.StatusCode);
        Assert.Equal("/Dashboard", GestProWebAppFactory.CaminhoDoRedirecionamento(entrada));
    }

    [Fact]
    public async Task Aberto_CadastroEntraNaHoraSemEmail()
    {
        using var factory = new FabricaComModo("Aberto");
        var email = NovoEmail("aberto");

        using var cliente = NovoCliente(factory);
        Assert.Equal(HttpStatusCode.Redirect, (await CadastrarAsync(cliente, email)).StatusCode);

        var criado = await ComDbAsync(factory, db => db.Users.AsNoTracking().SingleAsync(u => u.Email == email));
        Assert.True(criado.EmailConfirmado);
        Assert.Empty(factory.Services.GetRequiredService<CapturingEmailSender>().Confirmations);

        using var entrada = NovoCliente(factory);
        var resposta = await EntrarAsync(entrada, criado.Username, Senha);
        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Equal("/Dashboard", GestProWebAppFactory.CaminhoDoRedirecionamento(resposta));
    }

    [Fact]
    public async Task ConfirmacaoEmail_ContinuaEnviandoLinkEBloqueando()
    {
        using var factory = new FabricaComModo("confirmacaoemail");
        var email = NovoEmail("email");

        using var cliente = NovoCliente(factory);
        await CadastrarAsync(cliente, email);

        var criado = await ComDbAsync(factory, db => db.Users.AsNoTracking().SingleAsync(u => u.Email == email));
        Assert.False(criado.EmailConfirmado);

        var mail = factory.Services.GetRequiredService<CapturingEmailSender>();
        Assert.NotNull(mail.LastConfirmationFor(email));

        using var entrada = NovoCliente(factory);
        var negado = await EntrarAsync(entrada, criado.Username, Senha);
        var html = WebUtility.HtmlDecode(await negado.Content.ReadAsStringAsync());
        Assert.Contains("Confirme seu email", html);
        Assert.Contains("Não recebeu a confirmação?", html);
        Assert.Contains("Reenviar", html);
    }
}
