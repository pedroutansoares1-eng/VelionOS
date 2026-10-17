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
public sealed class GestProWebAppFactory : WebApplicationFactory<Program>
{
    public const string AdminUser = "admin";
    public const string AdminPassword = "Admin#Teste2026";
    public const string VendedorUser = "vendedor";
    public const string VendedorPassword = "Vend#Teste2026";

    // Banco isolado por fábrica: sem isso, classes de teste compartilhariam
    // estado (usuários, lockout, chaves de DataProtection).
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"gestpro-test-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // O DbInitializer lê estas variáveis direto do ambiente antes de semear
        // os usuários — precisam existir antes do host subir.
        Environment.SetEnvironmentVariable("GESTPRO_ADMIN_PASSWORD", AdminPassword);
        Environment.SetEnvironmentVariable("GESTPRO_VENDEDOR_PASSWORD", VendedorPassword);
        Environment.SetEnvironmentVariable("GESTPRO_SEED_DEMO", "true");

        builder.UseEnvironment("Development");

        // Sobrescreve a connection string antes de o Program lê-la. Em memória é
        // o jeito mais previsível de fixar o banco de teste.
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
