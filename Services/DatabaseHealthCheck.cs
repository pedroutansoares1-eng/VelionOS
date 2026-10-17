using Microsoft.Extensions.Diagnostics.HealthChecks;
using GestPro.Data;

namespace GestPro.Services;

/// <summary>
/// Health check que verifica a conectividade com o banco de dados.
/// Sem pacotes externos: usa CanConnectAsync() do EF Core. É o que o
/// readiness probe do provedor de hospedagem consulta para decidir se o
/// container deve receber tráfego.
/// </summary>
public sealed class DatabaseHealthCheck(AppDbContext context) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext healthContext,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await context.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy("Banco de dados acessível.")
                : HealthCheckResult.Unhealthy("Não foi possível conectar ao banco de dados.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Erro ao consultar o banco de dados.", ex);
        }
    }
}
