using System.Globalization;

namespace GestPro.Formatting;

/// <summary>
/// Leitura e escrita de valores em dinheiro.
/// </summary>
/// <remarks>
/// O formulário entrega o formato do navegador, não o do servidor: um
/// <c>&lt;input type="number"&gt;</c> sempre envia "10.25" (o ponto é o separador
/// decimal na especificação HTML) e a máscara de moeda converte o texto pt-BR
/// "R$ 1.234,56" para "1234.56" antes do submit.
///
/// O model binder padrão lê esse texto com a cultura do processo. Sob pt-BR o
/// ponto vale como separador de MILHAR, então "10.25" virava 1025 e "50.00"
/// virava 5000: todo valor digitado na tela saía 100x maior — preço de item,
/// pagamento e lançamento financeiro. O inverso também valia: a leitura acertava
/// o texto pt-BR da máscara e errava o formato do navegador, o que escondia o
/// problema em metade dos campos.
///
/// Como a aplicação não controla o navegador, a leitura abaixo é explícita e
/// independente da cultura do host: o formato do navegador é o contrato e o
/// texto pt-BR continua aceito para não perder valor de quem digita "R$ 1.234,56"
/// (formulário enviado sem JavaScript, por exemplo).
/// </remarks>
public static class Moeda
{
    /// <summary>
    /// Converte o texto de um campo de valor em <see cref="decimal"/>.
    /// </summary>
    /// <remarks>
    /// Aceita "10.25" / "1025.00" (formato do navegador) e "R$ 1.234,56" /
    /// "1.234,56" / "10,25" (formato pt-BR).
    ///
    /// A vírgula, quando existe, decide: ela é o separador decimal e os pontos
    /// são de milhar — não há ambiguidade possível. Sem vírgula, o ponto é o
    /// separador decimal. A regra segue o que o navegador envia: um
    /// <c>type="number"</c> nunca manda separador de milhar, e a máscara
    /// normaliza os milhares antes do submit (ver <c>wwwroot/js/mascaras.js</c>).
    /// </remarks>
    public static bool TentarLer(string? texto, out decimal valor)
    {
        valor = 0m;

        if (string.IsNullOrWhiteSpace(texto))
        {
            return false;
        }

        // "R$ 1.234,56" -> "1.234,56". O espaço não separável aparece quando o
        // valor é copiado da tela para o formulário.
        var limpo = texto
            .Trim()
            .Replace("R$", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("\u00A0", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);

        if (limpo.Length == 0)
        {
            return false;
        }

        if (limpo.Contains(',', StringComparison.Ordinal))
        {
            // pt-BR: ponto é milhar, vírgula é decimal.
            limpo = limpo.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.');
        }
        else if (limpo.Count(c => c == '.') > 1)
        {
            // "1.234.567" — só separadores de milhar (formato do navegador tem,
            // no máximo, um ponto).
            limpo = limpo.Replace(".", string.Empty, StringComparison.Ordinal);
        }

        return decimal.TryParse(
            limpo,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture,
            out valor);
    }

    /// <summary>
    /// Formata um valor para o atributo <c>value</c>/<c>max</c> de um
    /// <c>&lt;input type="number"&gt;</c>.
    /// </summary>
    /// <remarks>
    /// Esse campo só aceita o formato do navegador: com "1.234,56" o navegador
    /// descarta o valor e o campo abre vazio para o usuário.
    /// </remarks>
    public static string ParaCampoNumerico(decimal valor)
        => valor.ToString(CultureInfo.InvariantCulture);
}
