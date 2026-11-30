using GestPro.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

/// <summary>
/// Sobe a aplicação real (Program.cs) em memória (TestServer) com um banco
/// SQLite temporário e usuários semeados. É a base dos testes de integração que
/// exercitam os controllers pelo pipeline HTTP completo (CSP, antiforgery,
/// rate limiting, cookie de autenticação).
/// </summary>
public class GestProWebAppFactory : WebApplicationFactory<Program>
{
    public const string AdminUser = "admin";
    public const string AdminEmail = "admin@gestpro.com";
    public const string AdminPassword = "Admin#Teste2026";
    public const string VendedorUser = "vendedor";
    public const string VendedorPassword = "Vend#Teste2026";

    /// <summary>
    /// Ambiente em que a aplicação sobe. Sobrescrevível para exercitar caminhos
    /// exclusivos de produção (ex.: ausência de App:PublicUrl).
    /// </summary>
    protected virtual string EnvironmentName => "Development";

    // Banco isolado por fábrica: sem isso, classes de teste compartilhariam
    // estado (usuários, lockout, chaves de DataProtection).
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"gestpro-test-{Guid.NewGuid():N}.db");

    // Clientes já autenticados, reaproveitados entre testes: o login roda BCrypt
    // (lento de propósito) e cada cliente novo consome a própria cota do rate
    // limiter — ver TestClientIpStartupFilter.
    private readonly Dictionary<string, HttpClient> _authedClients = new();

    // Contador usado para dar a cada cliente HTTP um IP próprio.
    private int _clientCounter;

    // IP forçado do próximo cliente criado (ver CreateClientWithIp). Um campo
    // simples basta porque a coleção de integração roda em série.
    private string? _forcedIp;

    /// <summary>
    /// Cliente HTTP com IP simulado fixo, para testes que precisam compartilhar a
    /// partição do rate limiter de propósito (ex.: verificar o 429).
    /// </summary>
    public HttpClient CreateClientWithIp(string ip)
    {
        _forcedIp = ip;
        try
        {
            return CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false
            });
        }
        finally
        {
            _forcedIp = null;
        }
    }

    /// <summary>
    /// Caminho do redirecionamento, sem query string.
    /// </summary>
    /// <remarks>
    /// O ASP.NET devolve o <c>Location</c> relativo ("/Dashboard"); usar
    /// <see cref="Uri.AbsolutePath"/> direto lança em URI relativa.
    /// </remarks>
    internal static string CaminhoDoRedirecionamento(HttpResponseMessage resposta)
    {
        var destino = resposta.Headers.Location;
        if (destino is null) return "(sem redirecionamento)";

        return destino.IsAbsoluteUri ? destino.AbsolutePath : destino.OriginalString.Split('?')[0];
    }

    /// <inheritdoc />
    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);

        // Cada cliente ganha um IP próprio: sem isso as requisições de todas as
        // classes caem na mesma partição do rate limiter ("unknown" no TestServer)
        // e passam a competir pelo mesmo limite.
        var sequencia = Interlocked.Increment(ref _clientCounter);
        var ip = _forcedIp ?? $"10.77.{sequencia / 250}.{(sequencia % 250) + 1}";
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.HeaderName, ip);
    }

    /// <summary>
    /// Devolve um cliente HTTP já autenticado (cookie de sessão) para o usuário
    /// informado. O login é feito uma única vez por usuário e reaproveitado.
    /// </summary>
    /// <remarks>
    /// NÃO use <c>using</c> com o retorno: o cliente fica no cache e é
    /// compartilhado por todas as classes da coleção. Descartá-lo aqui quebra os
    /// testes seguintes com <c>ObjectDisposedException</c> (137 falhas em cascata
    /// na primeira vez que isso aconteceu). Se precisar descartar, crie outro
    /// com <see cref="CreateClientWithIp"/> e autentique-o no fluxo do teste.
    /// </remarks>
    public async Task<HttpClient> GetAuthenticatedClientAsync(string username, string password)
    {
        lock (_authedClients)
        {
            if (_authedClients.TryGetValue(username, out var cached)) return cached;
        }

        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        var response = await CompleteLoginAsync(client, username, password);

        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Dashboard", CaminhoDoRedirecionamento(response));

        lock (_authedClients)
        {
            _authedClients[username] = client;
        }

        return client;
    }

    public async Task<HttpResponseMessage> CompleteLoginAsync(HttpClient client, string username, string password)
    {
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GestPro.Data.AppDbContext>();
            var key = GestPro.Data.Normalization.Key(username);
            var userId = await db.Users
                .Where(u => u.UsernameNormalized == key || u.EmailNormalized == key)
                .Select(u => (int?)u.Id)
                .SingleOrDefaultAsync();
            if (userId.HasValue)
            {
                var now = DateTime.UtcNow;
                await db.LoginVerificationChallenges
                    .Where(c => c.UserId == userId.Value)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(c => c.UsedAt, now)
                        .SetProperty(c => c.LastSentAt, now.AddMinutes(-2)));
            }
        }

        var token = await client.GetAntiForgeryTokenAsync("/Account/Login");
        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Username"] = username,
                ["Password"] = password,
                ["__RequestVerificationToken"] = token
            }));
        if (response.StatusCode != System.Net.HttpStatusCode.OK) return response;

        var challengePage = await response.Content.ReadAsStringAsync();
        if (!challengePage.Contains("name=\"ChallengeToken\"", StringComparison.Ordinal))
            return response;

        var challengeToken = HttpTestExtensions.GetInputValue(challengePage, "ChallengeToken");
        var verificationToken = HttpTestExtensions.GetInputValue(challengePage, "__RequestVerificationToken");
        string email;
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GestPro.Data.AppDbContext>();
            var user = await db.Users.SingleAsync(u => u.UsernameNormalized == GestPro.Data.Normalization.Key(username)
                || u.EmailNormalized == GestPro.Data.Normalization.Key(username));
            email = user.Email;
        }

        var code = Services.GetRequiredService<CapturingEmailSender>().LastLoginVerificationCodeFor(email);
        Assert.NotNull(code);
        return await client.PostAsync("/Account/VerifyLoginCode", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["ChallengeToken"] = challengeToken,
                ["Code"] = code,
                ["RememberMe"] = "false",
                ["__RequestVerificationToken"] = verificationToken
            }));
    }

    // A cultura NÃO é fixada aqui: quem decide é o Program.cs (pt-BR), o mesmo
    // caminho de produção, e a leitura dos campos de dinheiro é independente de
    // cultura (Formatting/Moeda). Fixar a suíte na cultura invariante foi
    // justamente o que escondeu o bug de 100x: o formato que o navegador envia
    // ("10.25") coincide com o da invariante, então os testes passavam enquanto a
    // aplicação real, sob pt-BR, gravava 1025. Fase15ValoresTests cobre o caso
    // com o formato que o navegador realmente manda.

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // O DbInitializer lê estas variáveis direto do ambiente antes de semear
        // os usuários — precisam existir antes do host subir.
        Environment.SetEnvironmentVariable("GESTPRO_ADMIN_PASSWORD", AdminPassword);
        Environment.SetEnvironmentVariable("GESTPRO_VENDEDOR_PASSWORD", VendedorPassword);
        Environment.SetEnvironmentVariable("GESTPRO_SEED_DEMO", "true");

        builder.UseEnvironment(EnvironmentName);

        // O banco de teste vai por configuração em memória. Ela é aplicada depois
        // do host ser construído, então não serve para as leituras "de boot" do
        // Program (fail-fast de connection string em produção) — por isso o
        // Program resolve a connection string dentro do registro do DbContext.
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = $"Data Source={_dbPath}"
            });
        });

        builder.ConfigureTestServices(services =>
        {
            // O pipeline de teste não fala com o mundo: SMTP e a API da Receita
            // viram dublês. Sem isso, os fluxos de senha e de cadastro de cliente
            // dependeriam de rede e de terceiros para passar.
            services.AddSingleton<CapturingEmailSender>();
            services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<CapturingEmailSender>());

            // O dublê da Receita também é registrado como tipo concreto: os testes
            // precisam inspecionar as consultas que ele recebeu.
            services.AddSingleton<FakeReceitaService>();
            services.AddSingleton<IReceitaService>(sp => sp.GetRequiredService<FakeReceitaService>());

            // Roda antes do UseRateLimiter e troca o IP da conexão pelo que veio
            // no header do cliente, isolando a cota de cada teste.
            services.AddSingleton<IStartupFilter, TestClientIpStartupFilter>();
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (!disposing) return;

        foreach (var client in _authedClients.Values) client.Dispose();
        _authedClients.Clear();

        try
        {
            if (File.Exists(_dbPath)) File.Delete(_dbPath);
        }
        catch
        {
            // Melhor esforço: um arquivo temporário órfão não invalida o teste.
        }
    }
}
