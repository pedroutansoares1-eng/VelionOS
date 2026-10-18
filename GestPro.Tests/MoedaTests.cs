using System.Globalization;
using GestPro.Formatting;

namespace GestPro.Tests;

/// <summary>
/// Leitura e escrita dos campos de dinheiro.
/// </summary>
/// <remarks>
/// O formulário manda o formato do navegador ("10.25"), não o do servidor. Com a
/// leitura presa à cultura do host, sob pt-BR o ponto valia como separador de
/// milhar e todo valor saía 100x maior. Estes casos fixam os dois formatos que
/// realmente chegam do navegador.
/// </remarks>
public class MoedaTests
{
    [Theory]
    [InlineData("10.25", "10.25")]        // input number (formato do navegador)
    [InlineData("0.01", "0.01")]
    [InlineData("1025.00", "1025.00")]
    [InlineData("1234.56", "1234.56")]    // o que a máscara envia no submit
    [InlineData("1025", "1025")]
    [InlineData("R$ 1.234,56", "1234.56")] // texto pt-BR (formulário sem JavaScript)
    [InlineData("1.234,56", "1234.56")]
    [InlineData("10,25", "10.25")]
    [InlineData("R$ 0,00", "0")]
    [InlineData("1.234.567", "1234567")]
    [InlineData("-3.5", "-3.5")]
    [InlineData("R$\u00A01.234,56", "1234.56")]
    [InlineData(" 10.25 ", "10.25")]
    public void TentarLer_LeOsFormatosQueChegamDoFormulario(string entrada, string esperado)
    {
        Assert.True(Moeda.TentarLer(entrada, out var valor));
        Assert.Equal(decimal.Parse(esperado, CultureInfo.InvariantCulture), valor);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("R$")]
    [InlineData("abc")]
    [InlineData("12,34,56")]
    public void TentarLer_RecusaTextoSemValor(string? entrada)
        => Assert.False(Moeda.TentarLer(entrada, out _));

    /// <summary>
    /// "1.025" é ambíguo (milhar em pt-BR, decimal no formato do navegador).
    /// </summary>
    /// <remarks>
    /// A regra segue o contrato real: um <c>type="number"</c> nunca manda
    /// separador de milhar, e a máscara normaliza os milhares antes do submit —
    /// então, sem vírgula, o ponto é o separador decimal.
    /// </remarks>
    [Fact]
    public void TentarLer_SemVirgula_TrataOPontoComoSeparadorDecimal()
    {
        Assert.True(Moeda.TentarLer("1.025", out var valor));
        Assert.Equal(1.025m, valor);
    }

    [Fact]
    public void TentarLer_NaoDependeDaCulturaDoHost()
    {
        var anterior = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("pt-BR");

            Assert.True(Moeda.TentarLer("10.25", out var valor));
            Assert.Equal(10.25m, valor);
        }
        finally
        {
            CultureInfo.CurrentCulture = anterior;
        }
    }

    [Theory]
    [InlineData("10.25", "10.25")]
    [InlineData("1234.56", "1234.56")]
    [InlineData("0", "0")]
    public void ParaCampoNumerico_UsaOFormatoDoNavegador(string de, string esperado)
        => Assert.Equal(esperado, Moeda.ParaCampoNumerico(decimal.Parse(de, CultureInfo.InvariantCulture)));

    /// <summary>
    /// O campo numérico só aceita o ponto: com vírgula o navegador descarta o
    /// valor e o campo abre vazio.
    /// </summary>
    [Fact]
    public void ParaCampoNumerico_UsaPontoMesmoSobCulturaPtBr()
    {
        var anterior = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("pt-BR");
            var texto = Moeda.ParaCampoNumerico(1234.56m);

            Assert.Equal("1234.56", texto);
            Assert.DoesNotContain(",", texto, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = anterior;
        }
    }
}
