using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GestPro.Tests.Integration;

/// <summary>
/// O /health é o que o readiness probe do provedor consulta para decidir se o
/// container recebe tráfego: precisa responder 200 com o banco acessível.
/// </summary>
[Collection(nameof(IntegrationCollection))]
public class HealthTests
{
    private readonly GestProWebAppFactory _factory;

    public HealthTests(GestProWebAppFactory factory) => _factory = factory;

    [Fact]
    public async Task Health_BancoAcessivel_Retorna200Healthy()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });

        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Healthy", document.RootElement.GetProperty("status").GetString());
    }
}
