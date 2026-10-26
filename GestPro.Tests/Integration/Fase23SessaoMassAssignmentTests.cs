using System.Net;
using System.Security.Claims;
using GestPro.Data;
using GestPro.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GestPro.Tests.Integration;

/// <summary>
/// Regressão das correções de segurança de sessão e de cadastro: cookie sem o
/// claim NameIdentifier não pode derrubar a requisição com 500, o POST em
/// Customers/Create não pode gravar o Id fornecido no formulário (mass
/// assignment) e a troca de senha tem que respeitar Session:Hours na duração
/// do ticket, em vez das 8h gravadas no código.
/// </summary>
[Collection(nameof(IntegrationCollection))]
public class Fase23SessaoMassAssignmentTests
{
    private readonly GestProWebAppFactory _factory;

    public Fase23SessaoMassAssignmentTests(GestProWebAppFactory factory) => _factory = factory;

    private HttpClient NewClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    private Task<HttpClient> AdminAsync()
        => _factory.GetAuthenticatedClientAsync(GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

    private async Task<HttpResponseMessage> LoginAsync(HttpClient client, string usuario, string senha)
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

    // ---------- cookie autenticado sem o claim NameIdentifier ----------

    /// <summary>
    /// Forja um cookie com o SecurityStamp válido, mas SEM NameIdentifier: o
    /// parse do claim não pode estourar (500) — o principal deve ser rejeitado
    /// e a requisição tratada como anônima.
    /// </summary>
    [Fact]
    public async Task CookieSemNameIdentifier_ÉRejeitadoSem500()
    {
        _ = await AdminAsync(); // garante as chaves de sessão no cache/banco

        var ticketDataFormat = _factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme).TicketDataFormat;

        // Stamp real do admin: sem ele o próprio OnValidatePrincipal rejeitaria
        // antes do ponto que estamos testando (ausência do NameIdentifier).
        string stamp;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            stamp = (await db.Users.FirstAsync(u => u.Username == GestProWebAppFactory.AdminUser)).SecurityStamp;
        }

        // Nome do cookie do ASP.NET Core de sessão (não persistente).
        var cookieNome = ".AspNetCore.Cookies";
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            new List<Claim> { new Claim("SecurityStamp", stamp) },
            "Cookies"));
        var ticket = new AuthenticationTicket(principal, new AuthenticationProperties(),
            CookieAuthenticationDefaults.AuthenticationScheme);
        var valor = ticketDataFormat.Protect(ticket);
        Assert.NotNull(valor);

        using var client = NewClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/Dashboard");
        request.Headers.TryAddWithoutValidation("Cookie", $"{cookieNome}={valor}");

        var resposta = await client.SendAsync(request);

        // Rejeitado = anônimo = redirect ao login (com ReturnUrl), nunca 500.
        Assert.NotEqual(HttpStatusCode.InternalServerError, resposta.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Contains("/Account/Login", GestProWebAppFactory.CaminhoDoRedirecionamento(resposta));
    }

    // ---------- mass assignment em Customers/Create ----------

    /// <summary>
    /// POST com Id no formulário: antes a entidade Customer era ligada direto
    /// do corpo e o Id (e CreatedAt) enviado era gravado. O mapeamento campo a
    /// campo ignora essas colunas — um Id inexistente não é usado (nem como
    /// chave explícita de INSERT).
    /// </summary>
    [Fact]
    public async Task CustomersCreate_ComIdNoForm_NãoGravaOIdFornecido()
    {
        var cliente = await AdminAsync();
        var nome = $"Mass Assign {Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";

        var token = await cliente.GetAntiForgeryTokenAsync("/Customers/Create");
        var resposta = await cliente.PostAsync("/Customers/Create", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Id"] = "999",
                ["Name"] = nome,
                ["Phone"] = "(41) 99999-0000",
                ["Email"] = "",
                ["CpfCnpj"] = "",
                ["Address"] = "",
                ["Notes"] = "",
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Customers.AnyAsync(c => c.Id == 999), "O Id enviado no formulário foi gravado.");
        await db.Entry(await db.Customers.FirstAsync(c => c.Name == nome)).ReloadAsync();
        var gravado = await db.Customers.FirstAsync(c => c.Name == nome);
        Assert.NotEqual(999, gravado.Id);
    }

    // ---------- ChangePassword respeitando Session:Hours ----------

    /// <summary>Dura 2h em vez do padrão 8h, para observarmos o Session:Hours no ticket.</summary>
    private class FactorySessao2h : GestProWebAppFactory
    {
        protected override string EnvironmentName => "Development";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            // Depois do base: in-memory adicionado por último tem prioridade maior.
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?> { ["Session:Hours"] = "2" }));
        }
    }

    /// <summary>
    /// A troca de senha re-emitia o ticket com 8h gravadas na mão. Agora, sem
    /// ExpiresUtc explícito, o ticket herda o ExpireTimeSpan do cookie — que é
    /// o Session:Hours centralizado. A prova é descriptografar o ticket do
    /// Set-Cookie e comparar Issued → Expires com a janela configurada.
    /// </summary>
    [Fact]
    public async Task ChangePassword_UsaSessionHoursNoTicket()
    {
        var (usuario, senha) = ("", "Senha#Forte2026");
        const string novaSenha = "Nova#Senha2026";

        using var factory = new FactorySessao2h();

        // O usuário precisa existir no banco DESTA factory: cada
        // GestProWebAppFactory tem SQLite temporário próprio.
        {
            var sufixo = Guid.NewGuid().ToString("N")[..8];
            var nomeUsuario = $"ss{sufixo}";
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(new User
            {
                Username = nomeUsuario,
                Email = $"ss{sufixo}@exemplo.com",
                FullName = "Usuário de Teste de Sessão",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(senha),
                Role = "Vendedor",
                EmailConfirmado = true
            });
            await db.SaveChangesAsync();
            usuario = nomeUsuario;
        }

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        var respostaLogin = await LoginAsync(client, usuario, senha);
        Assert.Equal(HttpStatusCode.Redirect, respostaLogin.StatusCode);
        Assert.Equal("/Dashboard", GestProWebAppFactory.CaminhoDoRedirecionamento(respostaLogin));

        var token = await client.GetAntiForgeryTokenAsync("/Account/ChangePassword");
        var resposta = await client.PostAsync("/Account/ChangePassword", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["CurrentPassword"] = senha,
                ["NewPassword"] = novaSenha,
                ["ConfirmNewPassword"] = novaSenha,
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode); // permanece autenticado

        var cookieNaoPersistente = resposta.Headers
            .Where(kv => string.Equals(kv.Key, "Set-Cookie", StringComparison.OrdinalIgnoreCase))
            .SelectMany(kv => kv.Value)
            .Single(v => v.StartsWith(".AspNetCore.Cookies=", StringComparison.OrdinalIgnoreCase))
            .Split(';')[0];
        var valor = cookieNaoPersistente[".AspNetCore.Cookies=".Length..];

        var ticketDataFormat = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme).TicketDataFormat;
        var ticket = ticketDataFormat.Unprotect(valor);
        Assert.NotNull(ticket);

        // Não persistente: navegador não recebe.expires; quem manda na duração
        // é o ExpireTimeSpan configurado (Session:Hours=2).
        var duração = (ticket!.Properties.ExpiresUtc - ticket.Properties.IssuedUtc) ?? TimeSpan.Zero;
        Assert.InRange(duração.TotalMinutes, 105, 120 + 5); // 2h com folga
    }
}
