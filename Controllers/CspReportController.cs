using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Mvc;

namespace GestPro.Controllers;

/// <summary>
/// Endpoint para o navegador reportar violações de CSP (declarado via
/// report-uri e Reporting-Endpoints). É anônimo de propósito: o navegador
/// envia o relatório sem cookies. Rate-limitado para não inundar os logs.
/// Os relatos alimentam os logs estruturados — procure por "CSP violation"
/// para detectar tentativas de XSS ou recursos bloqueados em produção.
/// </summary>
[EnableRateLimiting("csp-report")]
public class CspReportController : Controller
{
    private readonly ILogger<CspReportController> _logger;

    public CspReportController(ILogger<CspReportController> logger) => _logger = logger;

    [HttpPost("/CspReport")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Report()
    {
        // Relatórios podem chegar como objeto único ou lista (Reporting API).
        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync();

        if (string.IsNullOrWhiteSpace(body))
            return Ok();

        // Corpo truncado: um atacante não consegue usar o endpoint para
        // gravar payloads gigantes nos logs.
        if (body.Length > 4096)
            body = body[..4096] + "...(truncado)";

        _logger.LogWarning("CSP violation report: {Report}", body);
        return Ok();
    }
}
