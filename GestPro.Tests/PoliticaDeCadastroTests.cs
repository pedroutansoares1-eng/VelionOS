using GestPro.Services;
using Microsoft.Extensions.Configuration;

namespace GestPro.Tests;

/// <summary>
/// Leitura do modo de cadastro (<c>Cadastro:Modo</c>).
/// </summary>
/// <remarks>
/// O modo decide se uma conta nova entra direto, espera aprovação do admin ou
/// espera o link de e-mail. Um erro aqui abre acesso sem verificação — por isso o
/// valor inválido cai no modo mais restritivo, e não no mais permissivo.
/// </remarks>
public class PoliticaDeCadastroTests
{
    private static ModoDeCadastro Ler(string? valor)
    {
        var configuracao = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [PoliticaDeCadastro.ChaveDeConfiguracao] = valor })
            .Build();
        return PoliticaDeCadastro.Ler(configuracao);
    }

    [Fact]
    public void Ausente_UsaConfirmacaoPorEmail()
        => Assert.Equal(ModoDeCadastro.ConfirmacaoEmail, Ler(null));

    [Theory]
    [InlineData("aberto")]
    [InlineData("ABERTO")]
    [InlineData("  open  ")]
    public void Aberto_ReconheceAsVariantes(string valor)
        => Assert.Equal(ModoDeCadastro.Aberto, Ler(valor));

    [Theory]
    [InlineData("AprovacaoAdmin")]
    [InlineData("aprovacao-admin")]
    [InlineData("aprovacao")]
    public void AprovacaoAdmin_ReconheceAsVariantes(string valor)
        => Assert.Equal(ModoDeCadastro.AprovacaoAdmin, Ler(valor));

    [Theory]
    [InlineData("confirmacaoemail")]
    [InlineData("confirmacao-email")]
    [InlineData("email")]
    public void ConfirmacaoEmail_ReconheceAsVariantes(string valor)
        => Assert.Equal(ModoDeCadastro.ConfirmacaoEmail, Ler(valor));

    [Theory]
    [InlineData("qualquer-coisa")]
    [InlineData("")]
    [InlineData("   ")]
    public void ValorInvalido_NaoAbreAcesso(string valor)
        => Assert.Equal(ModoDeCadastro.ConfirmacaoEmail, Ler(valor));

    [Fact]
    public void MensagensDePendencia_DizemQuemLibera()
    {
        Assert.Contains("Confirme seu email", PoliticaDeCadastro.MensagemDePendencia(ModoDeCadastro.ConfirmacaoEmail));
        Assert.Contains("aprovação de um administrador", PoliticaDeCadastro.MensagemDePendencia(ModoDeCadastro.AprovacaoAdmin));
        Assert.Contains("administrador", PoliticaDeCadastro.MensagemDePendencia(ModoDeCadastro.Aberto));
    }
}
