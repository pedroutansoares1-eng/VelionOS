using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using GestPro.Data;

namespace GestPro.Tests.Integration;

/// <summary>
/// Testes de ponta a ponta do site institucional e do portal do cliente.
/// </summary>
/// <remarks>
/// Todo este caminho (/servicos, /contato, /privacidade, /portal/*) entrou no
/// commit das 14 telas sem nenhuma cobertura: build e gate visual passavam, mas
/// nada exercitava o POST do formulário, a whitelist de área, a sanitização, a
/// policy do portal nem o 301 de /Home/Privacy. Estes testes cobrem
/// exatamente os defeitos que a auditoria sênior encontrou depois.
/// </remarks>
[Collection(nameof(IntegrationCollection))]
public class MarketingSiteTests
{
    private readonly GestProWebAppFactory _factory;

    public MarketingSiteTests(GestProWebAppFactory factory) => _factory = factory;

    private HttpClient NewClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    private static async Task<string> TokenAsync(HttpClient client, string path)
    {
        var html = await client.GetStringAsync(path);
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success, $"token antiforgery ausente em {path}");
        return match.Groups[1].Value;
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/servicos")]
    [InlineData("/sobre")]
    [InlineData("/casos")]
    [InlineData("/contato")]
    [InlineData("/privacidade")]
    [InlineData("/termos")]
    public async Task RotasPublicas_Respondem200(string rota)
    {
        using var client = NewClient();

        var response = await client.GetAsync(rota);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Home_ExibeAcessoTextualAoPortalNoCabecalhoMenuERotaSecundaria()
    {
        using var client = NewClient();

        var html = await client.GetStringAsync("/");

        Assert.Contains("<span class=\"sm:hidden\">Entrar</span>", html);
        Assert.Contains("<span class=\"hidden sm:inline\">Portal do Cliente</span>", html);
        Assert.Contains("hidden lg:flex items-center gap-space-lg", html);
        Assert.Contains("aria-label=\"Navegação principal\"", html);
        Assert.Contains("href=\"/servicos\">Soluções &amp; Especialidades</a>", html);
        Assert.Contains("href=\"/sobre\">Metodologia &amp; Sobre</a>", html);
        Assert.Contains("href=\"/casos\">Casos de Sucesso</a>", html);
        Assert.Contains("href=\"/contato\">Contato</a>", html);
        Assert.Contains("<details class=\"lg:hidden relative\">", html);
        Assert.Contains("aria-label=\"Menu mobile\"", html);
        Assert.Contains("Entrar no Portal do Cliente", html);
        Assert.Contains("Já é cliente?", html);
        Assert.Contains(">Entrar no portal</a>", html);
        Assert.True(Regex.Matches(html, "href=\"/Account/Login\"").Count >= 4);
    }

    [Fact]
    public async Task HomePrivacy_RedirecionaParaRotaCanonica()
    {
        using var client = NewClient();

        var response = await client.GetAsync("/Home/Privacy");

        // Rota antiga do template ASP.NET: 301 permanente para /privacidade.
        Assert.Equal(HttpStatusCode.MovedPermanently, response.StatusCode);
        Assert.Equal("/privacidade", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Privacidade_NaoMostraOGUrlControlavelPeloHost()
    {
        using var client = NewClient();
        // Host injection: sem App:PublicUrl configurada, og:url não pode ecoar
        // o header Host do cliente (Open Graph spoofing).
        client.DefaultRequestHeaders.Add("Host", "evil.example.com");

        var html = await client.GetStringAsync("/privacidade");

        var og = Regex.Match(html, "<meta property=\"og:url\" content=\"([^\"]*)\"");
        Assert.True(og.Success);
        Assert.DoesNotContain("evil.example.com", og.Groups[1].Value);
    }

    [Fact]
    public async Task Contato_PostValido_PersisteLeadERedireciona()
    {
        using var client = NewClient();
        var token = await TokenAsync(client, "/contato");

        var response = await client.PostAsync("/contato", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Name"] = "Ana Teste Integracao",
                ["Email"] = "ana.teste@empresa-exemplo.com.br",
                ["Phone"] = "(11) 97777-6666",
                ["Company"] = "Empresa Exemplo",
                ["Area"] = "Gestão Financeira & Caixa",
                ["Message"] = "Diagnóstico de caixa e valuation.",
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/contato", response.Headers.Location!.ToString());

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var lead = await db.ContactLeads
            .OrderByDescending(l => l.Id)
            .FirstOrDefaultAsync(l => l.Email == "ana.teste@empresa-exemplo.com.br");

        Assert.NotNull(lead);
    }

    [Fact]
    public async Task Contato_PostComAreaForaDaWhitelist_NaoPersiste()
    {
        using var client = NewClient();
        var token = await TokenAsync(client, "/contato");
        var email = "area.inventada@empresa-exemplo.com.br";

        var response = await client.PostAsync("/contato", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Name"] = "Area Inventada",
                ["Email"] = email,
                ["Phone"] = "(11) 96666-5555",
                ["Company"] = "Empresa Exemplo",
                ["Area"] = "Area Que Nao Existe",
                ["Message"] = "teste",
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var gravado = await db.ContactLeads.AnyAsync(l => l.Email == email);
        Assert.False(gravado);
    }

    [Fact]
    public async Task Contato_PostSemTokenAntiforgery_Retorna400()
    {
        using var client = NewClient();

        var response = await client.PostAsync("/contato", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Name"] = "Sem Token",
                ["Email"] = "sem.token@empresa-exemplo.com.br",
                ["Phone"] = "(11) 95555-4444",
                ["Company"] = "Empresa Exemplo",
                ["Area"] = "Planejamento Estratégico",
                ["Message"] = "teste"
            }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("abcdefgh")]
    [InlineData("<script>alert(9)</script>")]
    public async Task Contato_TelefoneInvalido_NaoPersisteENemExecuta(string telefone)
    {
        using var client = NewClient();
        var token = await TokenAsync(client, "/contato");
        var email = $"phone.{telefone.GetHashCode():x}@teste.com";

        var response = await client.PostAsync("/contato", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Name"] = "Telefone Invalido",
                ["Email"] = email,
                ["Phone"] = telefone,
                ["Company"] = "Empresa Exemplo",
                ["Area"] = "Organização de Processos",
                ["Message"] = "teste",
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var gravado = await db.ContactLeads.AnyAsync(l => l.Email == email);
        Assert.False(gravado);
    }

    [Fact]
    public async Task Contato_PersisteTextoSemMarcacaoHtml()
    {
        using var client = NewClient();
        var token = await TokenAsync(client, "/contato");
        var email = "xss.lead@empresa-exemplo.com.br";
        const string payload = "<script>alert(1)</script>";

        await client.PostAsync("/contato", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Name"] = payload,
                ["Email"] = email,
                ["Phone"] = "(11) 94444-3333",
                ["Company"] = payload,
                ["Area"] = "Organização de Processos",
                ["Message"] = payload,
                ["__RequestVerificationToken"] = token
            }));

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var lead = await db.ContactLeads
            .OrderByDescending(l => l.Id)
            .FirstOrDefaultAsync(l => l.Email == email);

        Assert.NotNull(lead);
        Assert.DoesNotContain("<script>", lead!.Name);
        Assert.DoesNotContain("<", lead.Company);
        Assert.DoesNotContain("<", lead.Message!);
    }

    [Theory]
    [InlineData("/portal")]
    [InlineData("/portal/projetos")]
    [InlineData("/portal/documentos")]
    [InlineData("/portal/consultoria")]
    [InlineData("/portal/dossie")]
    public async Task Portal_SemSessao_RedirecionaParaLogin(string rota)
    {
        using var client = NewClient();

        var response = await client.GetAsync(rota);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Portal_ComSessao_Responde200()
    {
        var client = await _factory.GetAuthenticatedClientAsync(GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

        var response = await client.GetAsync("/portal");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Portal_NaoExpoeIPDeTerceirosNaTrilha()
    {
        var client = await _factory.GetAuthenticatedClientAsync(GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

        var html = await client.GetStringAsync("/portal/documentos");

        // A trilha continha IPs de pessoas reais (mariana, roberto, henrique).
        // São dados de terceiros sem dono autenticado: não devem sair no HTML.
        var ips = Regex.Matches(html, @"\b\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}\b");
        Assert.Empty(ips);
    }

    [Fact]
    public async Task Robottxt_NaoIndexaOPortal()
    {
        using var client = NewClient();

        var content = await client.GetStringAsync("/robots.txt");

        Assert.Contains("Disallow: /portal", content);
    }

    [Fact]
    public async Task NenhumaViewReferenciaFontesDeTerceiros()
    {
        using var client = NewClient();

        var html = await client.GetStringAsync("/");

        Assert.DoesNotContain("fonts.googleapis.com", html);
        Assert.DoesNotContain("fonts.gstatic.com", html);
    }

    [Fact]
    public async Task ClienteAutenticadoCompartilhado_SobreviveAOutroTeste()
    {
        // Regressão da armadilha do "using" no cliente cacheado: quando um teste
        // descarta o cliente devolvido por GetAuthenticatedClientAsync, os demais
        // testes da coleção falham com ObjectDisposedException em cascata. Este
        // teste consome o cliente cacheado e devolve; o próximo a usá-lo (qualquer
        // um da coleção) prova que ele continua vivo.
        var client = await _factory.GetAuthenticatedClientAsync(
            GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

        var response = await client.GetAsync("/portal/projetos");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
