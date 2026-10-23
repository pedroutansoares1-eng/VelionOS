using GestPro.Data;
using Microsoft.EntityFrameworkCore;

namespace GestPro.Services;

/// <summary>
/// Rotina de retenção de leads: remove <see cref="ContactLead"/> com mais de
/// <see cref="RetencaoMeses"/> meses.
/// </summary>
/// <remarks>
/// A Política de Privacidade publicada em /privacidade afirma que leads são
/// mantidos "até 24 meses após a última interação". Sem este serviço essa frase
/// era um compromisso sem implementação — a tabela só crescia com PII de
/// terceiro (nome, e-mail, telefone, IP). O job roda uma vez por dia e o intervalo
/// é configurável, para não depender de scheduler externo.
/// </remarks>
public sealed class ContactLeadRetentionService : BackgroundService
{
    internal const int RetencaoMeses = 24;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ContactLeadRetentionService> _logger;
    private readonly TimeSpan _intervalo;

    public ContactLeadRetentionService(
        IServiceScopeFactory scopeFactory,
        ILogger<ContactLeadRetentionService> logger,
        Microsoft.Extensions.Configuration.IConfiguration configuration)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        // Padrão diário. Em Dev/teste dá para encurtar para ver o efeito:
        // RetencaoLead__Horas=1
        var texto = configuration["RetencaoLead:Horas"];
        _intervalo = double.TryParse(texto, System.Globalization.CultureInfo.InvariantCulture, out var horas) && horas > 0
            ? TimeSpan.FromHours(horas)
            : TimeSpan.FromHours(24);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Retenção de leads ativa: purge a cada {Horas}h, removendo leads com mais de {Meses} meses.",
            _intervalo.TotalHours, RetencaoMeses);

        using var timer = new PeriodicTimer(_intervalo);

        // Roda uma vez na subida (o período de "24 meses" pode já ter passado
        // enquanto o app ficou fora) e depois pelo timer.
        do
        {
            await LimparAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task LimparAsync(CancellationToken cancellationToken)
    {
        try
        {
            var limite = DateTime.UtcNow.AddMonths(-RetencaoMeses);
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var removidos = await db.ContactLeads
                .Where(l => l.CreatedAtUtc < limite)
                .ExecuteDeleteAsync(cancellationToken);

            if (removidos > 0)
            {
                _logger.LogInformation("Retenção de leads: {Removidos} lead(s) anteriores a {Limite:u} removidos.", removidos, limite);
            }
        }
        catch (OperationCanceledException)
        {
            // Desligamento normal: não faz nada.
        }
        catch (Exception ex)
        {
            // Nunca derruba o host por causa do purge: o próximo ciclo tenta de novo.
            _logger.LogError(ex, "Falha na rotina de retenção de leads. O próximo ciclo tentará novamente.");
        }
    }
}
