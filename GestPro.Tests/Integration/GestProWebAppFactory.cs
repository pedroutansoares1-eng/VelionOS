using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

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

    // Clientes já autenticados, reaproveitados entre testes. O rate limiter de
    // login é chaveado por IP e no TestServer todos os testes compartilham o
    // mesmo endereço: refazer login em cada teste estouraria o limite de
    // 10/min e deixaria a suíte intermitente (429).
    private readonly Dictionary<string, HttpClient> _authedClients = new();

    /// <summary>
    /// Devolve um cliente HTTP já autenticado (cookie de sessão) para o usuário
    /// informado. O login é feito uma única vez por usuário e reaproveitado.
    /// </summary>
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

        var token = await client.GetAntiForgeryTokenAsync("/Account/Login");
        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Username"] = username,
                ["Password"] = password,
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Dashboard", response.Headers.Location!.ToString());

        lock (_authedClients)
        {
            _authedClients[username] = client;
        }

        return client;
    }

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
