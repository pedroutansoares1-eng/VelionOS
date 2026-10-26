using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GestPro.Tests.Integration;

/// <summary>
/// A ausência de <c>App:PublicUrl</c> em produção não pode derrubar o boot: seria
/// uma parada total do sistema (clientes, pedidos, financeiro) por causa de um
/// recurso de e-mail. O app precisa subir e apenas os fluxos de e-mail falharem
/// fechados — nunca montando o link a partir do header Host do request.
/// </summary>
[Collection(nameof(IntegrationCollection))]
public class ProducaoSemPublicUrlTests
{
    /// <summary>Fábrica em produção e deliberadamente sem App:PublicUrl.</summary>
    private sealed class ProducaoSemPublicUrlFactory : GestProWebAppFactory
    {
        protected override string EnvironmentName => "Production";
    }

    /// <summary>
    /// Com o fail-fast de DataProtection em produção, este cenário precisa de um
    /// cert válido (o assunto do teste é App:PublicUrl, não o certificado).
    /// </summary>
    internal static (string Path, string Password) CertificadoDeTeste(string baseName)
    {
        var senha = "gestpro-test";
        var caminho = Path.Combine(Path.GetTempPath(), $"{baseName}-{Guid.NewGuid():N}.pfx");
        using var rsa = RSA.Create(2048);
        var requisicao = new CertificateRequest(
            "CN=gestpro-test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = requisicao.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        File.WriteAllBytes(caminho, cert.Export(X509ContentType.Pfx, senha));
        return (caminho, senha);
    }

    [Fact]
    public async Task ProducaoSemPublicUrl_AppSobeEForgetPasswordFalhaFechado()
    {
        // Em produção o boot exige uma connection string visível antes de o host
        // ser construído (a sobreposição in-memory da fábrica só é aplicada
        // depois), então ela vai por variável de ambiente — a mesma via do
        // provedor de hospedagem.
        var producaoDb = Path.Combine(Path.GetTempPath(), $"gestpro-prod-{Guid.NewGuid():N}.db");
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", $"Data Source={producaoDb}");
        var (certPath, certPassword) = CertificadoDeTeste("gestpro-prod-cert");
        Environment.SetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_PATH", certPath);
        Environment.SetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_PASSWORD", certPassword);
        try
        {
            using var factory = new ProducaoSemPublicUrlFactory();
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false
            });

            // Antes a ausência de App:PublicUrl abortava o processo no boot.
            var login = await client.GetAsync("/Account/Login");
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);

            var token = await client.GetAntiForgeryTokenAsync("/Account/ForgotPassword");
            var response = await client.PostAsync("/Account/ForgotPassword", new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["Email"] = "admin@gestpro.com",
                    ["__RequestVerificationToken"] = token
                }));

            // Falha fechada com aviso ao usuário — e não um 500 nem um e-mail com
            // link apontando para o host enviado pelo cliente. (O Razor codifica
            // os acentos — "indispon&#xED;vel" —, então conferimos um trecho ASCII.)
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("no momento. Contate o administrador do sistema.", html);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ConnectionStrings__Default", null);
            Environment.SetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_PATH", null);
            Environment.SetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_PASSWORD", null);
            try
            {
                if (File.Exists(producaoDb)) File.Delete(producaoDb);
                if (File.Exists(certPath)) File.Delete(certPath);
            }
            catch { /* melhor esforço: arquivo temporário órfão não invalida o teste */ }
        }
    }
}
