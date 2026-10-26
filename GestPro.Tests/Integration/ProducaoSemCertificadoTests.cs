using Microsoft.AspNetCore.Mvc.Testing;

namespace GestPro.Tests.Integration;

/// <summary>
/// Em produção a Data Protection exige o cert .pfx (fail-fast no boot, mesma
/// semântica do fail-fast do DATABASE_URL): chaves de sessão gravadas sem cifra
/// no banco permitem forjar cookies após um vazamento do banco.
/// </summary>
[Collection(nameof(IntegrationCollection))]
public class ProducaoSemCertificadoTests
{
    private sealed class ProducaoSemCertificadoFactory : GestProWebAppFactory
    {
        protected override string EnvironmentName => "Production";
    }

    [Fact]
    public void ProducaoSemCert_DataProtection_LancaNoBoot()
    {
        // Mesma via do ProducaoSemPublicUrlTests: a connection string precisa
        // existir como env var antes de o host ser construído.
        var producaoDb = Path.Combine(Path.GetTempPath(), $"gestpro-prod-{Guid.NewGuid():N}.db");
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", $"Data Source={producaoDb}");
        Environment.SetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_PATH", null);
        Environment.SetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_PASSWORD", null);
        try
        {
            using var factory = new ProducaoSemCertificadoFactory();
            var ex = Record.Exception(() => factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false
            }));

            Assert.IsType<InvalidOperationException>(ex);
            Assert.Contains("GESTPRO_DATAPROTECTION_CERT_BASE64", ex!.Message);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ConnectionStrings__Default", null);
            try { if (File.Exists(producaoDb)) File.Delete(producaoDb); }
            catch { /* melhor esforço: arquivo temporário órfão não invalida o teste */ }
        }
    }
}
