using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GestPro.Tests.Integration;

/// <summary>
/// Separação entre liveness e readiness.
/// </summary>
/// <remarks>
/// O health check do provedor decide reiniciar a instância. Se ele consultar o
/// banco e o banco estiver acordando (Neon free suspende após ~5 min), a resposta
/// pode passar do limite do probe e a aplicação entra em loop de reinício sem
/// estar quebrada. O liveness responde pelo processo; o readiness continua
/// atestando o banco.
/// </remarks>
[Collection(nameof(IntegrationCollection))]
public class Fase22HealthTests
{
    private readonly GestProWebAppFactory _factory;

    public Fase22HealthTests(GestProWebAppFactory factory) => _factory = factory;

    private HttpClient NewClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    [Fact]
    public async Task Liveness_RespondeSemAutenticacaoESemDependerDoBanco()
    {
        using var client = NewClient();

        var resposta = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var corpo = await resposta.Content.ReadAsStringAsync();
        Assert.Contains("live", corpo);
        // O corpo do liveness não carrega checagens: ele não consulta serviços.
        Assert.DoesNotContain("database", corpo);
    }

    [Fact]
    public async Task Readiness_ContinuaAtestandoOBanco()
    {
        using var client = NewClient();

        var resposta = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var corpo = await resposta.Content.ReadAsStringAsync();
        Assert.Contains("Healthy", corpo);
        Assert.Contains("database", corpo);
    }
}
