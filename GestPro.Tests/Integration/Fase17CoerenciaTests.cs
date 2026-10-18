using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using GestPro.Validation;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GestPro.Tests.Integration;

/// <summary>
/// Fase 17: a tela não afirma o contrário do que o servidor decide.
/// </summary>
/// <remarks>
/// A fase 16 endureceu a regra de senha e deixou para trás a única camada que
/// ainda descrevia a regra anterior: o medidor de força do cadastro de usuário,
/// que contava só as cinco categorias e mostrava barra verde cheia para
/// "Senha123!" — senha que o servidor passou a recusar. O medidor agora aplica a
/// política que o servidor publica na própria página, e este teste é a garantia
/// de que ela não volta a divergir: compara o que a tela publica com o que
/// <see cref="ValidationRules.IsStrongPassword"/> aplica.
/// </remarks>
[Collection(nameof(IntegrationCollection))]
public class Fase17CoerenciaTests
{
    private readonly GestProWebAppFactory _factory;

    public Fase17CoerenciaTests(GestProWebAppFactory factory) => _factory = factory;

    private Task<HttpClient> AdminAsync()
        => _factory.GetAuthenticatedClientAsync(GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

    [Fact]
    public async Task TelaDeCriarUsuario_PublicaAMesmaPoliticaDeSenhaQueOServidorAplica()
    {
        var client = await AdminAsync();
        var html = await client.GetStringAsync("/Users/Create");

        var politica = LerPolitica(html);

        // Publicado = aplicado, nos dois sentidos.
        Assert.Equal(ValidationRules.ComprimentoMinimoDeSenha, politica.ComprimentoMinimo);
        Assert.Equal(ValidationRules.ComposicaoDeSenha, politica.Composicao);
        Assert.Equal(ValidationRules.BasesFracas, politica.BasesFracas);

        // Cada base publicada precisa ser recusada de verdade quando decorada —
        // é exatamente o critério que o medidor passou a considerar.
        foreach (var baseFraca in politica.BasesFracas)
        {
            var decorada = $"{char.ToUpperInvariant(baseFraca[0])}{baseFraca[1..]}@2026";
            Assert.False(
                ValidationRules.IsStrongPassword(decorada),
                $"A política publicada diz que \"{baseFraca}\" é fraca, mas o servidor aceita \"{decorada}\".");
        }

        // E o inverso: uma senha que atende tudo que foi publicado é aceita. Sem
        // isto, o medidor poderia ser pessimista — chegar a 100% só para o
        // servidor recusar. Se uma regra nova entrar na composição, este caso
        // falha e obriga a decidir o que a tela passa a exigir.
        var canonica = "Politica#DeTeste2026";
        Assert.All(politica.Composicao, padrao => Assert.Matches(padrao, canonica));
        Assert.True(canonica.Length >= politica.ComprimentoMinimo);
        Assert.True(ValidationRules.IsStrongPassword(canonica));
    }

    /// <summary>Lê a política que o campo de senha publica no HTML.</summary>
    private static PoliticaDeSenhaPublicada LerPolitica(string html)
    {
        var atributo = Regex.Match(html, "data-password-policy=\"(?<json>[^\"]+)\"");
        Assert.True(atributo.Success, "A tela de cadastro de usuário não publicou a política de senha (data-password-policy).");

        // O JSON sai escapado dentro do atributo (aspas viram &quot;), como manda o
        // Razor; o navegador entrega o valor já decodificado ao JavaScript.
        using var documento = JsonDocument.Parse(WebUtility.HtmlDecode(atributo.Groups["json"].Value));
        var raiz = documento.RootElement;

        return new PoliticaDeSenhaPublicada(
            raiz.GetProperty("comprimentoMinimo").GetInt32(),
            raiz.GetProperty("composicao").EnumerateArray().Select(p => p.GetString()!).ToArray(),
            raiz.GetProperty("basesFracas").EnumerateArray().Select(p => p.GetString()!).ToArray());
    }

    private sealed record PoliticaDeSenhaPublicada(
        int ComprimentoMinimo,
        IReadOnlyList<string> Composicao,
        IReadOnlyList<string> BasesFracas);
}
