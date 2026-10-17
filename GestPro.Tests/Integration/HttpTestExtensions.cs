using System.Text.RegularExpressions;

namespace GestPro.Tests.Integration;

/// <summary>
/// Ajudantes para os testes de integração navegarem pela aplicação como um
/// navegador faria (inclusive obtendo o token antiforgery do formulário).
/// </summary>
internal static class HttpTestExtensions
{
    private static readonly Regex AntiForgeryInput =
        new("name=\"__RequestVerificationToken\"[^>]*?value=\"([^\"]+)\"", RegexOptions.Compiled);

    /// <summary>GET numa página e devolve o token antiforgery presente no formulário.</summary>
    public static async Task<string> GetAntiForgeryTokenAsync(this HttpClient client, string path)
    {
        var html = await client.GetStringAsync(path);
        var match = AntiForgeryInput.Match(html);
        Assert.True(match.Success, $"Token antiforgery não encontrado em {path}.");
        return match.Groups[1].Value;
    }
}
