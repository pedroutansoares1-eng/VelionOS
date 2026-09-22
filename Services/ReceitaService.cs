using System.Collections.Concurrent;
using System.Net.Http.Json;
using Microsoft.Extensions.Caching.Memory;
using GestPro.Services;

namespace GestPro.Services;

public sealed class ResultadoConsulta
{
    public string? Status { get; set; }
    public string? Nome { get; set; }
    public string? RazaoSocial { get; set; }
    public string? Situacao { get; set; }
    public string? MensagemErro { get; set; }
}

public interface IReceitaService
{
    Task<ResultadoConsulta?> ConsultarCpfAsync(string cpf);
    Task<ResultadoConsulta?> ConsultarCnpjAsync(string cnpj);
}

public sealed class ReceitaService : IReceitaService
{
    private readonly HttpClient _http;
    private readonly IMemoryCache _cache;
    private readonly ILogger<ReceitaService> _logger;
    private static readonly ConcurrentQueue<DateTimeOffset> Consultas = new();

    public ReceitaService(HttpClient http, IMemoryCache cache, ILogger<ReceitaService> logger)
    {
        _http = http;
        _cache = cache;
        _logger = logger;
        _http.Timeout = TimeSpan.FromSeconds(10);
    }

    public Task<ResultadoConsulta?> ConsultarCpfAsync(string cpf) => ConsultarAsync($"https://receitaws.com.br/v1/cpf/receita/{ValidadorDocumento.ApenasDigitos(cpf)}", ValidadorDocumento.ApenasDigitos(cpf));
    public Task<ResultadoConsulta?> ConsultarCnpjAsync(string cnpj) => ConsultarAsync($"https://receitaws.com.br/v1/cnpj/{ValidadorDocumento.ApenasDigitos(cnpj)}", ValidadorDocumento.ApenasDigitos(cnpj));

    private async Task<ResultadoConsulta?> ConsultarAsync(string url, string documento)
    {
        if (_cache.TryGetValue<ResultadoConsulta>("receita:" + documento, out var cached)) return cached;
        while (Consultas.TryPeek(out var data) && data < DateTimeOffset.UtcNow.AddMinutes(-1)) Consultas.TryDequeue(out _);
        if (Consultas.Count >= 3) return new ResultadoConsulta { Status = "PENDENTE", MensagemErro = "Limite de consultas externas atingido. Aguardando confirmação externa." };
        Consultas.Enqueue(DateTimeOffset.UtcNow);
        try
        {
            var result = await _http.GetFromJsonAsync<ResultadoConsulta>(url);
            if (result != null) _cache.Set("receita:" + documento, result, TimeSpan.FromHours(24));
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Falha ao consultar documento na Receita");
            return new ResultadoConsulta { Status = "PENDENTE", MensagemErro = "Aguardando confirmação externa." };
        }
    }
}
