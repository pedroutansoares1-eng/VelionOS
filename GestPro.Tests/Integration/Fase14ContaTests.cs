using System.Net;
using GestPro.Data;
using GestPro.Models;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

/// <summary>
/// Fluxos de conta pelo pipeline HTTP real: confirmação de e-mail, recuperação de
/// senha, troca de senha e o rate limiter de login.
/// </summary>
/// <remarks>
/// Estes caminhos estavam totalmente descobertos e são os que mais importam num
/// sistema com login: é por eles que se entra numa conta e por eles que se
/// derruba quem não deveria estar nela. O token de confirmação/reset só existe no
/// link enviado por e-mail e o banco guarda apenas o hash dele — por isso o
/// <see cref="CapturingEmailSender"/> é o que torna o fluxo verificável de ponta
/// a ponta aqui.
/// </remarks>
[Collection(nameof(IntegrationCollection))]
public class Fase14ContaTests
{
    private const string SenhaPadrao = "Senha#Forte2026";
    private const string SenhaNova = "Nova#Senha2026";

    private readonly GestProWebAppFactory _factory;

    public Fase14ContaTests(GestProWebAppFactory factory) => _factory = factory;

    private CapturingEmailSender Mail => _factory.Services.GetRequiredService<CapturingEmailSender>();

    private HttpClient NewClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    /// <summary>
    /// Cria um usuário pelo banco, e não pela tela: os testes de senha precisam
    /// de um usuário descartável. Trocar a senha do admin do seed mudaria a senha
    /// que outras classes usam para autenticar.
    /// </summary>
    private async Task<(string Usuario, string Email, string Senha)> CriarUsuarioAsync(
        bool confirmado = true, string senha = SenhaPadrao)
    {
        var sufixo = Guid.NewGuid().ToString("N")[..8];
        var usuario = $"u{sufixo}";
        var email = $"u{sufixo}@exemplo.com";

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Users.Add(new User
        {
            Username = usuario,
            Email = email,
            FullName = "Usuário de Teste",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(senha),
            Role = "Vendedor",
            EmailConfirmado = confirmado
        });
        await db.SaveChangesAsync();

        return (usuario, email, senha);
    }

    private static async Task<HttpResponseMessage> LoginAsync(HttpClient client, string usuario, string senha)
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

    /// <summary>Extrai um parâmetro da query string de um link de e-mail.</summary>
    private static string QueryValue(string link, string chave)
    {
        foreach (var parte in new Uri(link).Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var par = parte.Split('=', 2);
            if (par.Length == 2 && Uri.UnescapeDataString(par[0]) == chave)
            {
                return Uri.UnescapeDataString(par[1]);
            }
        }

        throw new InvalidOperationException($"Parâmetro '{chave}' não encontrado no link {link}.");
    }

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    // ---------- rate limiter ----------

    [Fact]
    public async Task RateLimiter_Login_BloqueiaAposDezTentativasDoMesmoIp()
    {
        using var client = _factory.CreateClientWithIp("10.9.9.9");
        var token = await client.GetAntiForgeryTokenAsync("/Account/Login");

        // Usuário inexistente de propósito: o limite é por IP, e autenticar contra
        // o admin de verdade cinco vezes travaria a conta dele para o resto da suíte.
        var tentativas = new List<HttpStatusCode>();
        for (var i = 1; i <= 11; i++)
        {
            var resposta = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["Username"] = "nao-existe",
                    ["Password"] = "qualquer-senha",
                    ["__RequestVerificationToken"] = token
                }));
            tentativas.Add(resposta.StatusCode);
        }

        Assert.Equal(10, tentativas.Take(10).Count(c => c == HttpStatusCode.OK));
        Assert.Equal(HttpStatusCode.TooManyRequests, tentativas[10]);
    }

    [Fact]
    public async Task RateLimiter_BloqueioDeUmIp_NaoAfetaOutroCliente()
    {
        // Ancora o isolamento por cliente da fábrica: sem ele, o bloqueio acima
        // derrubaria qualquer outro teste que autenticasse na mesma janela.
        using var bloqueado = _factory.CreateClientWithIp("10.9.9.8");
        var token = await bloqueado.GetAntiForgeryTokenAsync("/Account/Login");
        var corpo = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Username"] = "nao-existe",
            ["Password"] = "qualquer-senha",
            ["__RequestVerificationToken"] = token
        });

        for (var i = 0; i < 10; i++) await bloqueado.PostAsync("/Account/Login", corpo);

        var (usuario, _, senha) = await CriarUsuarioAsync();
        using var outro = NewClient();

        var resposta = await LoginAsync(outro, usuario, senha);

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Equal("/Dashboard", GestProWebAppFactory.CaminhoDoRedirecionamento(resposta));
    }

    // ---------- confirmação de e-mail ----------

    [Fact]
    public async Task ConfirmEmail_LinkDoCadastro_ConfirmaEPermiteLogin()
    {
        var sufixo = Guid.NewGuid().ToString("N")[..8];
        var email = $"novo{sufixo}@exemplo.com";

        using var client = NewClient();

        // O cadastro público nasce sem e-mail confirmado e já dispara o envio.
        var form = await client.GetAntiForgeryTokenAsync("/Account/Register");
        var cadastro = await client.PostAsync("/Account/Register", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["FullName"] = "Usuário Confirmado",
                ["Email"] = email,
                ["Password"] = SenhaPadrao,
                ["ConfirmPassword"] = SenhaPadrao,
                ["__RequestVerificationToken"] = form
            }));

        Assert.Equal(HttpStatusCode.Redirect, cadastro.StatusCode);

        var pendente = await WithDbAsync(db => db.Users.SingleAsync(u => u.EmailNormalized == email));
        Assert.False(pendente.EmailConfirmado);

        var link = Mail.LastConfirmationFor(email);
        Assert.NotNull(link);
        Assert.Contains("/Account/ConfirmEmail", link);

        // Enquanto não confirma, a conta não entra.
        using var antes = NewClient();
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(antes, pendente.Username, SenhaPadrao)).StatusCode);

        var confirmacao = await client.GetAsync(new Uri(link!).PathAndQuery);
        Assert.Equal(HttpStatusCode.OK, confirmacao.StatusCode);
        Assert.Contains("E-mail confirmado!", await confirmacao.Content.ReadAsStringAsync());

        var confirmado = await WithDbAsync(db => db.Users.SingleAsync(u => u.EmailNormalized == email));
        Assert.True(confirmado.EmailConfirmado);

        var usado = await WithDbAsync(db => db.EmailConfirmationTokens
            .Where(t => t.UserId == confirmado.Id)
            .Select(t => t.UsedAt)
            .SingleAsync());
        Assert.NotNull(usado);

        // O token é de uso único: o mesmo link não confirma duas vezes.
        var segunda = await client.GetAsync(new Uri(link!).PathAndQuery);
        Assert.Contains("expirado", await segunda.Content.ReadAsStringAsync());

        using var depois = NewClient();
        Assert.Equal(HttpStatusCode.Redirect, (await LoginAsync(depois, pendente.Username, SenhaPadrao)).StatusCode);
    }

    // ---------- recuperação de senha ----------

    [Fact]
    public async Task ForgotPassword_EnviaLinkEResetPermiteLoginComANovaSenha()
    {
        var (usuario, email, senha) = await CriarUsuarioAsync();
        using var client = NewClient();

        var token = await client.GetAntiForgeryTokenAsync("/Account/ForgotPassword");
        var pedido = await client.PostAsync("/Account/ForgotPassword", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Email"] = email,
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(HttpStatusCode.Redirect, pedido.StatusCode);

        var link = Mail.LastPasswordResetFor(email);
        Assert.NotNull(link);
        var tokenReset = QueryValue(link!, "token");

        // O banco guarda o hash, nunca o token em claro.
        var guardado = await WithDbAsync(db => db.Users.SingleAsync(u => u.EmailNormalized == email));
        Assert.NotNull(guardado.PasswordResetToken);
        Assert.NotEqual(tokenReset, guardado.PasswordResetToken);
        var stampAntes = guardado.SecurityStamp;

        var tokenForm = await client.GetAntiForgeryTokenAsync(
            $"/Account/ResetPassword?token={Uri.EscapeDataString(tokenReset)}&email={Uri.EscapeDataString(email)}");
        var reset = await client.PostAsync("/Account/ResetPassword", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Token"] = tokenReset,
                ["Email"] = email,
                ["Password"] = SenhaNova,
                ["ConfirmPassword"] = SenhaNova,
                ["__RequestVerificationToken"] = tokenForm
            }));

        Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);

        var depois = await WithDbAsync(db => db.Users.SingleAsync(u => u.EmailNormalized == email));
        Assert.Null(depois.PasswordResetToken);
        Assert.Null(depois.ResetTokenExpires);
        Assert.NotEqual(stampAntes, depois.SecurityStamp); // derruba as sessões antigas

        using var comNova = NewClient();
        Assert.Equal(HttpStatusCode.Redirect, (await LoginAsync(comNova, usuario, SenhaNova)).StatusCode);

        using var comAntiga = NewClient();
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(comAntiga, usuario, senha)).StatusCode);
    }

    [Fact]
    public async Task ResetPassword_TokenInvalido_Recusa()
    {
        var (_, email, _) = await CriarUsuarioAsync();
        using var client = NewClient();

        var token = await client.GetAntiForgeryTokenAsync("/Account/ForgotPassword");
        var reset = await client.PostAsync("/Account/ResetPassword", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Token"] = "token-inventado",
                ["Email"] = email,
                ["Password"] = SenhaNova,
                ["ConfirmPassword"] = SenhaNova,
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
    }

    [Fact]
    public async Task ResetPassword_TokenExpirado_Recusa()
    {
        var (usuario, email, senha) = await CriarUsuarioAsync();
        using var client = NewClient();

        var token = await client.GetAntiForgeryTokenAsync("/Account/ForgotPassword");
        await client.PostAsync("/Account/ForgotPassword", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Email"] = email,
                ["__RequestVerificationToken"] = token
            }));

        var link = Mail.LastPasswordResetFor(email)!;
        var tokenReset = QueryValue(link, "token");

        // Envelhece o token: é o único jeito de exercitar a expiração sem esperar 2h.
        await WithDbAsync(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.EmailNormalized == email);
            user.ResetTokenExpires = DateTime.UtcNow.AddMinutes(-1);
            return await db.SaveChangesAsync();
        });

        var tokenForm = await client.GetAntiForgeryTokenAsync("/Account/ForgotPassword");
        var reset = await client.PostAsync("/Account/ResetPassword", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Token"] = tokenReset,
                ["Email"] = email,
                ["Password"] = SenhaNova,
                ["ConfirmPassword"] = SenhaNova,
                ["__RequestVerificationToken"] = tokenForm
            }));

        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

        // Sem alterar a senha: a antiga continua valendo.
        using var login = NewClient();
        Assert.Equal(HttpStatusCode.Redirect, (await LoginAsync(login, usuario, senha)).StatusCode);
    }

    [Fact]
    public async Task ForgotPassword_EmailInexistente_NaoRevelaESegueParaOLogin()
    {
        using var client = NewClient();
        var token = await client.GetAntiForgeryTokenAsync("/Account/ForgotPassword");

        var resposta = await client.PostAsync("/Account/ForgotPassword", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Email"] = $"nao-existe-{Guid.NewGuid():N}@exemplo.com",
                ["__RequestVerificationToken"] = token
            }));

        // Mesma resposta do caso existente: não dá para descobrir e-mail cadastrado
        // por aqui.
        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Contains("/Account/Login", resposta.Headers.Location!.ToString());
    }

    // ---------- troca de senha ----------

    [Fact]
    public async Task ChangePassword_SenhaAtualErrada_NaoAlteraNada()
    {
        var (usuario, _, senha) = await CriarUsuarioAsync();
        using var client = NewClient();
        await LoginAsync(client, usuario, senha);

        var token = await client.GetAntiForgeryTokenAsync("/Account/ChangePassword");
        var resposta = await client.PostAsync("/Account/ChangePassword", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["CurrentPassword"] = "senha-errada",
                ["NewPassword"] = SenhaNova,
                ["ConfirmNewPassword"] = SenhaNova,
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);

        using var login = NewClient();
        Assert.Equal(HttpStatusCode.Redirect, (await LoginAsync(login, usuario, senha)).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_MesmaSenhaAtual_Recusa()
    {
        var (usuario, _, senha) = await CriarUsuarioAsync();
        using var client = NewClient();
        await LoginAsync(client, usuario, senha);

        var token = await client.GetAntiForgeryTokenAsync("/Account/ChangePassword");
        var resposta = await client.PostAsync("/Account/ChangePassword", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["CurrentPassword"] = senha,
                ["NewPassword"] = senha,
                ["ConfirmNewPassword"] = senha,
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_Sucesso_RotacionaStampEDerrubaAsOutrasSessoes()
    {
        var (usuario, _, senha) = await CriarUsuarioAsync();

        using var outraSessao = NewClient();
        Assert.Equal(HttpStatusCode.Redirect, (await LoginAsync(outraSessao, usuario, senha)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await outraSessao.GetAsync("/Dashboard")).StatusCode);

        using var sessaoAtual = NewClient();
        await LoginAsync(sessaoAtual, usuario, senha);

        var token = await sessaoAtual.GetAntiForgeryTokenAsync("/Account/ChangePassword");
        var resposta = await sessaoAtual.PostAsync("/Account/ChangePassword", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["CurrentPassword"] = senha,
                ["NewPassword"] = SenhaNova,
                ["ConfirmNewPassword"] = SenhaNova,
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        // Quem trocou continua dentro...
        Assert.Equal(HttpStatusCode.OK, (await sessaoAtual.GetAsync("/Dashboard")).StatusCode);

        // ...e a outra sessão cai: o cookie antigo tem o stamp anterior.
        var derrubada = await outraSessao.GetAsync("/Dashboard");
        Assert.Equal(HttpStatusCode.Redirect, derrubada.StatusCode);
        Assert.Contains("/Account/Login", derrubada.Headers.Location!.ToString());

        using var comNova = NewClient();
        Assert.Equal(HttpStatusCode.Redirect, (await LoginAsync(comNova, usuario, SenhaNova)).StatusCode);
    }
}
