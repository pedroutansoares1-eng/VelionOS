using System.Net;
using GestPro.Data;
using GestPro.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

/// <summary>
/// Testes de ponta a ponta do fluxo de autenticação por HTTP: exercitam o
/// AccountController através do pipeline real (antiforgery, rate limiting,
/// cookie de sessão e CSP).
/// </summary>
[Collection(nameof(IntegrationCollection))]
public class AccountFlowTests
{
    private readonly GestProWebAppFactory _factory;

    public AccountFlowTests(GestProWebAppFactory factory) => _factory = factory;

    private HttpClient NewClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    [Fact]
    public async Task Login_PaginaPublica_Retorna200()
    {
        using var client = NewClient();

        var response = await client.GetAsync("/Account/Login");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task AreaProtegida_SemSessao_RedirecionaParaLogin()
    {
        using var client = NewClient();

        var response = await client.GetAsync("/Dashboard");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Login_CredenciaisValidas_AutenticaEDaAcesso()
    {
        using var client = NewClient();
        var challenge = await StartLoginAsync(client, GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Dashboard")).StatusCode);
        var response = await SubmitCodeAsync(client, challenge, challenge.Code);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Dashboard", response.Headers.Location!.ToString());

        // Com o cookie de sessão, a área protegida passa a responder 200.
        var dashboard = await client.GetAsync("/Dashboard");
        Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);
    }

    [Fact]
    public async Task Login_EmailValidoNormalizado_AutenticaEDaAcesso()
    {
        using var client = NewClient();
        var challenge = await StartLoginAsync(client, " ADMIN@GESTPRO.COM ", GestProWebAppFactory.AdminPassword);
        var response = await SubmitCodeAsync(client, challenge, challenge.Code);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Dashboard", GestProWebAppFactory.CaminhoDoRedirecionamento(response));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Dashboard")).StatusCode);
    }

    [Fact]
    public async Task Login_CodigoInvalido_NaoAutentica()
    {
        using var client = NewClient();
        var challenge = await StartLoginAsync(client, GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);
        var wrongCode = challenge.Code == "000000" ? "000001" : "000000";

        var response = await SubmitCodeAsync(client, challenge, wrongCode);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        var statusMessage = System.Text.RegularExpressions.Regex.Match(
            html, "<p[^>]*role=\"status\"[^>]*>(.*?)</p>", System.Text.RegularExpressions.RegexOptions.Singleline)
            .Groups[1].Value.Trim();
        Assert.Equal("Código inválido ou expirado.", System.Net.WebUtility.HtmlDecode(statusMessage));
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Dashboard")).StatusCode);
    }

    [Fact]
    public async Task Login_CodigoEChallengeNaoSaoPersistidosEmClaro()
    {
        using var client = NewClient();
        var challenge = await StartLoginAsync(client, GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var saved = await db.LoginVerificationChallenges.OrderByDescending(c => c.Id).FirstAsync();

        Assert.NotEqual(challenge.Code, saved.ProtectedCode);
        Assert.NotEqual(challenge.Token, saved.ChallengeTokenHash);
        Assert.Equal(64, saved.ChallengeTokenHash.Length);
    }

    [Fact]
    public async Task Login_CodigoExpirado_NaoAutentica()
    {
        using var client = NewClient();
        var challenge = await StartLoginAsync(client, GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var savedChallenge = await db.LoginVerificationChallenges
                .OrderByDescending(c => c.Id).FirstAsync();
            savedChallenge.ExpiresAt = DateTime.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        }

        var response = await SubmitCodeAsync(client, challenge, challenge.Code);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Dashboard")).StatusCode);
    }

    [Fact]
    public async Task Login_CincoCodigosInvalidos_EncerraDesafio()
    {
        using var client = NewClient();
        var challenge = await StartLoginAsync(client, GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);
        var wrongCode = challenge.Code == "000000" ? "000001" : "000000";

        for (var attempt = 0; attempt < 5; attempt++)
        {
            var response = await SubmitCodeAsync(client, challenge, wrongCode);
            Assert.Equal(attempt == 4 ? HttpStatusCode.Redirect : HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Dashboard")).StatusCode);
    }

    [Fact]
    public async Task Login_CodigoUsadoNaoPodeCriarOutraSessao()
    {
        using var client = NewClient();
        var challenge = await StartLoginAsync(client, GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);
        Assert.Equal(HttpStatusCode.Redirect, (await SubmitCodeAsync(client, challenge, challenge.Code)).StatusCode);

        using var replayClient = NewClient();
        var token = await replayClient.GetAntiForgeryTokenAsync("/Account/Login");
        var replay = await replayClient.PostAsync("/Account/VerifyLoginCode", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["ChallengeToken"] = challenge.Token,
                ["Code"] = challenge.Code,
                ["RememberMe"] = "false",
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(HttpStatusCode.Redirect, replay.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await replayClient.GetAsync("/Dashboard")).StatusCode);
    }

    [Fact]
    public async Task Login_VerificacaoExcedeLimitePorIp_Retorna429()
    {
        using var client = _factory.CreateClientWithIp("10.77.250.10");
        var challenge = await StartLoginAsync(client, GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);
        var wrongCode = challenge.Code == "000000" ? "000001" : "000000";
        HttpResponseMessage? response = null;

        for (var attempt = 0; attempt < 11; attempt++)
            response = await SubmitCodeAsync(client, challenge, wrongCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, response!.StatusCode);
    }

    [Fact]
    public async Task Login_ReenvioDeCodigoEhLimitado()
    {
        using var client = NewClient();
        var challenge = await StartLoginAsync(client, GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);
        var sender = _factory.Services.GetRequiredService<CapturingEmailSender>();
        var sentBefore = sender.LoginVerificationCodes.Count;
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["ChallengeToken"] = challenge.Token,
            ["RememberMe"] = "false",
            ["__RequestVerificationToken"] = challenge.AntiForgeryToken
        });

        var firstResend = await client.PostAsync("/Account/ResendLoginCode", form);
        Assert.Equal(HttpStatusCode.OK, firstResend.StatusCode);
        Assert.Contains("Aguarde", await firstResend.Content.ReadAsStringAsync());
        Assert.Equal(sentBefore, sender.LoginVerificationCodes.Count);

        var secondResend = await client.PostAsync("/Account/ResendLoginCode", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["ChallengeToken"] = challenge.Token,
                ["RememberMe"] = "false",
                ["__RequestVerificationToken"] = challenge.AntiForgeryToken
            }));
        Assert.Equal(HttpStatusCode.TooManyRequests, secondResend.StatusCode);
    }

    [Fact]
    public async Task Login_CredenciaisInvalidas_NaoAutentica()
    {
        using var client = NewClient();
        var token = await client.GetAntiForgeryTokenAsync("/Account/Login");

        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Username"] = GestProWebAppFactory.AdminUser,
                ["Password"] = "senha-errada-123",
                ["__RequestVerificationToken"] = token
            }));

        // Credencial inválida volta para o formulário (200), sem redirect de sucesso.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var dashboard = await client.GetAsync("/Dashboard");
        Assert.Equal(HttpStatusCode.Redirect, dashboard.StatusCode);
    }

    [Fact]
    public async Task Login_EmailComSenhaInvalida_NaoAutentica()
    {
        using var client = NewClient();
        var token = await client.GetAntiForgeryTokenAsync("/Account/Login");

        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Username"] = "admin@gestpro.com",
                ["Password"] = "senha-errada-123",
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Dashboard")).StatusCode);
    }

    [Fact]
    public async Task Login_EmailDeContaBloqueada_NaoContornaLockout()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var admin = await db.Users.SingleAsync(u => u.UsernameNormalized == GestProWebAppFactory.AdminUser);
            admin.LockoutEnd = DateTime.UtcNow.AddMinutes(5);
            await db.SaveChangesAsync();
        }

        try
        {
            using var client = NewClient();
            var token = await client.GetAntiForgeryTokenAsync("/Account/Login");
            var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["Username"] = "admin@gestpro.com",
                    ["Password"] = GestProWebAppFactory.AdminPassword,
                    ["__RequestVerificationToken"] = token
                }));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Conta bloqueada temporariamente", await response.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Dashboard")).StatusCode);
        }
        finally
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var admin = await db.Users.SingleAsync(u => u.UsernameNormalized == GestProWebAppFactory.AdminUser);
            admin.LockoutEnd = null;
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Login_SemTokenAntiforgery_Retorna400()
    {
        using var client = NewClient();

        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Username"] = GestProWebAppFactory.AdminUser,
                ["Password"] = GestProWebAppFactory.AdminPassword
            }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task RespostaIncluiCspEstritaEHeadersDeSeguranca()
    {
        using var client = NewClient();

        var response = await client.GetAsync("/Account/Login");

        var csp = response.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("default-src 'self'", csp);
        Assert.Contains("frame-ancestors 'none'", csp);
        Assert.Contains("object-src 'none'", csp);
        Assert.DoesNotContain("unpkg.com", csp); // nenhuma CDN externa de script

        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    private async Task<LoginChallenge> StartLoginAsync(HttpClient client, string username, string password)
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var admin = await db.Users.SingleAsync(u => u.UsernameNormalized == GestProWebAppFactory.AdminUser);
            await db.LoginVerificationChallenges
                .Where(c => c.UserId == admin.Id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(c => c.UsedAt, DateTime.UtcNow)
                    .SetProperty(c => c.LastSentAt, DateTime.UtcNow.AddMinutes(-2)));
        }

        var token = await client.GetAntiForgeryTokenAsync("/Account/Login");
        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Username"] = username,
                ["Password"] = password,
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        var challengeToken = HttpTestExtensions.GetInputValue(html, "ChallengeToken");
        var verificationToken = HttpTestExtensions.GetInputValue(html, "__RequestVerificationToken");
        var sender = _factory.Services.GetRequiredService<CapturingEmailSender>();
        var code = sender.LoginVerificationCodes.Last().Link;
        return new LoginChallenge(challengeToken, verificationToken, code);
    }

    private static Task<HttpResponseMessage> SubmitCodeAsync(
        HttpClient client, LoginChallenge challenge, string code)
        => client.PostAsync("/Account/VerifyLoginCode", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["ChallengeToken"] = challenge.Token,
                ["Code"] = code,
                ["RememberMe"] = "false",
                ["__RequestVerificationToken"] = challenge.AntiForgeryToken
            }));

    private sealed record LoginChallenge(string Token, string AntiForgeryToken, string Code);
}
