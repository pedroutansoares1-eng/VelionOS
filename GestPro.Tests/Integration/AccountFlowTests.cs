using System.Net;
using GestPro.Data;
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
        var token = await client.GetAntiForgeryTokenAsync("/Account/Login");

        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Username"] = GestProWebAppFactory.AdminUser,
                ["Password"] = GestProWebAppFactory.AdminPassword,
                ["__RequestVerificationToken"] = token
            }));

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
        var token = await client.GetAntiForgeryTokenAsync("/Account/Login");

        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Username"] = " ADMIN@GESTPRO.COM ",
                ["Password"] = GestProWebAppFactory.AdminPassword,
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Dashboard", GestProWebAppFactory.CaminhoDoRedirecionamento(response));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Dashboard")).StatusCode);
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
}
