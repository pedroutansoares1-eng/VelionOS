using GestPro.Data;
using GestPro.Services;
using GestPro.Validation;

namespace GestPro.Tests;

/// <summary>
/// Regras de validação que não dependem de banco nem de HTTP: dígitos de
/// documento, senha forte, nome de usuário, telefone e nome de pessoa.
/// </summary>
/// <remarks>
/// São as regras que decidem o que entra na base. Um furo aqui não aparece em
/// nenhuma tela — entra dado inválido e o erro só surge depois, na hora de usar.
/// </remarks>
public class ValidationRulesTests
{
    [Theory]
    [InlineData("12.345.678/0001-90", "12345678000190")]
    [InlineData("(11) 98888-7777", "11988887777")]
    [InlineData("sem numero", "")]
    [InlineData(null, "")]
    public void Digits_ExtraiApenasNumeros(string? entrada, string esperado)
        => Assert.Equal(esperado, ValidationRules.Digits(entrada));

    [Theory]
    [InlineData("529.982.247-25", true)]
    [InlineData("52998224725", true)]
    [InlineData("11.222.333/0001-81", true)]
    [InlineData("529.982.247-26", false)] // dígito verificador trocado
    [InlineData("11.222.333/0001-82", false)]
    [InlineData("123", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsCpfOrCnpj_DecidePeloTamanho(string? documento, bool esperado)
        => Assert.Equal(esperado, ValidationRules.IsCpfOrCnpj(documento));

    [Theory]
    [InlineData("52998224725", "CPF")]
    [InlineData("11222333000181", "CNPJ")]
    [InlineData("1234567890", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void DetectarTipo_ClassificaPorQuantidadeDeDigitos(string? documento, string? esperado)
        => Assert.Equal(esperado, ValidadorDocumento.DetectarTipo(documento));

    [Theory]
    [InlineData("Senha#Forte2026", true)]
    [InlineData("Abcdef1!", true)]
    [InlineData("Abcdefg!", false)]   // sem número
    [InlineData("abcdefg1!", false)]  // sem maiúscula
    [InlineData("ABCDEFG1!", false)]  // sem minúscula
    [InlineData("Abcdefg1", false)]   // sem caractere especial
    [InlineData("Ab1!", false)]       // curta demais
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsStrongPassword_ExigeAsQuatroCategoriasEComprimento(string? senha, bool esperado)
        => Assert.Equal(esperado, ValidationRules.IsStrongPassword(senha));

    [Theory]
    [InlineData("password")]
    [InlineData("senha123")]
    [InlineData("qwerty123")]
    [InlineData("12345678")]
    public void IsStrongPassword_RecusaSenhasObvias(string senha)
        => Assert.False(ValidationRules.IsStrongPassword(senha));

    [Theory]
    [InlineData("Senha123!")]      // base "senha"
    [InlineData("Qwerty123!")]     // base "qwerty"
    [InlineData("Password@2026")]  // base "password"
    [InlineData("Admin@2026")]     // base "admin"
    [InlineData("Gestpro@2026")]   // a base é o nome do próprio sistema
    public void IsStrongPassword_RecusaAsVariantesObvias(string senha)
    {
        // Este teste ancorava o contrário antes: as variantes passavam, porque a
        // lista de senhas óbvias comparava por igualdade e nenhuma entrada dela
        // conseguia decidir — todas já reprovavam nas regras de composição. A
        // comparação passou a ser por conteúdo (a casca alfabética da senha), então
        // decorar uma base fraca com maiúscula, dígito e símbolo não passa mais.
        Assert.False(ValidationRules.IsStrongPassword(senha));
    }

    [Theory]
    [InlineData("SenhaForte@123")]  // "senhaforte" não é base fraca
    [InlineData("Tr4balho#2026")]   // "trbalho" não é base fraca
    [InlineData("Marcos@2026abc")]
    public void IsStrongPassword_NaoPuneBaseFracaNoMeioDeSenhaMaior(string senha)
        => Assert.True(ValidationRules.IsStrongPassword(senha));

    [Theory]
    [InlineData("joao.silva", true)]
    [InlineData("joao_silva", true)]
    [InlineData("Joao1234", true)]
    [InlineData("abcd", true)]
    [InlineData("abc", false)]              // curto demais
    [InlineData("1joao", false)]            // não começa com letra
    [InlineData("joao-silva", false)]       // hífen não é aceito
    [InlineData("joao silva", false)]       // espaço não é aceito
    [InlineData("abcdefghij1234567890x", false)] // 21 caracteres
    public void Username_ExigeLetraInicialEDentroDoLimite(string valor, bool esperado)
        => Assert.Equal(esperado, new UsernameAttribute().IsValid(valor));

    [Theory]
    [InlineData("529.982.247-25", true)]
    [InlineData("", true)]   // vazio é opcional; quem exige é o [Required] do modelo
    [InlineData(null, true)]
    [InlineData("111.111.111-11", false)]
    public void CpfCnpj_ValidaQuandoPreenchido(string? documento, bool esperado)
        => Assert.Equal(esperado, new CpfCnpjAttribute().IsValid(documento));

    [Theory]
    [InlineData("(11) 98888-7777", true)]
    [InlineData("11988887777", true)]
    [InlineData("1133334444", true)]   // fixo de 10 dígitos
    [InlineData("(01) 98888-7777", false)] // DDD inválido
    [InlineData("98888-7777", false)]      // sem DDD
    [InlineData("", false)]
    public void BrazilianPhone_ExigeDddValido(string? telefone, bool esperado)
        => Assert.Equal(esperado, new BrazilianPhoneAttribute().IsValid(telefone));

    [Theory]
    [InlineData("João Silva", true)]
    [InlineData("Ana", true)]
    [InlineData("Empresa 3M Ltda", true)]                // razão social com número
    [InlineData("Maria Oliveira - Soluções Tech", true)] // nome do próprio seed, com hífen
    [InlineData("Casa & Cia", true)]
    [InlineData("D'Ávila ME", true)]
    [InlineData("Loja 24h", true)]
    [InlineData("João123", true)] // era recusado: dígito em razão social é legítimo
    [InlineData("Jo", false)]     // curto demais
    [InlineData("12345", false)]  // sem 3 letras
    [InlineData("  !!!  ", false)]
    [InlineData("João@Silva", false)] // "@" não é caractere de nome
    [InlineData("<script>alert(1)</script>", false)]
    public void CustomerName_AceitaRazaoSocialEExigeTresLetras(string? nome, bool esperado)
        => Assert.Equal(esperado, new CustomerNameAttribute().IsValid(nome));

    [Theory]
    [InlineData("João da Silva", true)]
    [InlineData("Ana-Maria D'Ávila", true)]  // hífen e apóstrofo
    [InlineData("João Jr.", true)]            // ponto de abreviação
    [InlineData("  Maria Clara  ", true)]     // espaços nas pontas são aparados
    [InlineData("Yü Bo", true)]               // letras fora do alfabeto latino
    [InlineData("12345", false)]              // era aceito como nome completo até a fase 18
    [InlineData("João 3", false)]             // dígito não faz parte de nome de pessoa
    [InlineData("Jo", false)]                 // menos de 3 letras
    [InlineData("Empresa 3M Ltda", false)]    // razão social é assunto da regra de cliente
    [InlineData("Maria@Silva", false)]
    [InlineData("João😀", false)]
    [InlineData("...", false)]
    [InlineData("", false)]
    public void PersonName_RecusaDigitosEAceitaNomeDePessoa(string? nome, bool esperado)
        => Assert.Equal(esperado, new PersonNameAttribute().IsValid(nome));

    [Fact]
    public void MensagensDescrevemOsLimitesQueAsRegrasAplicam()
    {
        // Onde o C# consegue derivar o número, a mensagem sai da constante e o
        // compilador garante a coerência. Onde não consegue — argumento de atributo
        // exige constante, e interpolação de int não é constante para o C# —, quem
        // garante é esta conferência: sem ela, a frase pode passar a mentir quando o
        // limite mudar.
        Assert.Contains(ValidationRules.ComprimentoMaximoDeSenha.ToString(), ValidationRules.MensagemTamanhoDeSenha);
        Assert.Contains(ValidationRules.ComprimentoMaximoDoNome.ToString(), ValidationRules.MensagemTamanhoDoNome);
        Assert.Contains(ValidationRules.ComprimentoMinimoDeSenha.ToString(), ValidationRules.MensagemSenhaForte);
        Assert.Contains(ValidationRules.MinimoDeLetrasNoNome.ToString(), ValidationRules.MensagemNomeDePessoa);

        // Limites de pedido (fase 19): a frase tem o número escrito em pt-BR e a
        // regra compara com o número de verdade; se um dos dois mudar sozinho, aqui
        // quebra.
        var ptBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        Assert.Contains(ValidationRules.QuantidadeMaximaPorItem.ToString("N0", ptBr), ValidationRules.MensagemQuantidadeForaDoLimite);
        Assert.Contains(ValidationRules.ValorMaximo.ToString("N2", ptBr), ValidationRules.MensagemValorForaDaFaixa);
        Assert.Contains(ValidationRules.ValorMaximo.ToString("N2", ptBr), ValidationRules.MensagemTotalAcimaDoLimite);
        Assert.StartsWith("R$ 0,00", ValidationRules.MensagemValorForaDaFaixa.Split("entre ")[1]);
    }

    [Theory]
    [InlineData("mailinator.com", true)]
    [InlineData("sub.mailinator.com", true)]
    [InlineData("usuario@guerrillamail.com", true)]
    [InlineData("empresa.com.br", false)]
    [InlineData(null, false)]
    public void DominioDescartavel_ReconheceSubdominios(string? email, bool esperado)
        => Assert.Equal(esperado, ValidadorEmail.DominioDescartavel(email));

    [Theory]
    [InlineData("  Admin@Empresa.COM  ", "admin@empresa.com")]
    [InlineData("admin", "admin")]
    [InlineData(null, "")]
    public void Normalization_Key_MinusculaSemEspacos(string? entrada, string esperado)
        => Assert.Equal(esperado, Normalization.Key(entrada));

    [Theory]
    [InlineData("   ", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("  A@B.COM ", "a@b.com")]
    public void Normalization_OptionalKey_NuloQuandoVazio(string? entrada, string? esperado)
        => Assert.Equal(esperado, Normalization.OptionalKey(entrada));

    [Theory]
    [InlineData("12.345.678/0001-90", "12345678000190")]
    [InlineData("529.982.247-25", "52998224725")]
    [InlineData("", null)]
    [InlineData("sem numeros", null)]
    [InlineData(null, null)]
    public void Normalization_Document_DeixaSoDigitos(string? entrada, string? esperado)
        => Assert.Equal(esperado, Normalization.Document(entrada));
}
