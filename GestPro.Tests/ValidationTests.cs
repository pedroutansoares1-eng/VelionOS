using GestPro.Services;
using GestPro.Validation;

namespace GestPro.Tests;

public class ValidationTests
{
    [Theory]
    [InlineData("123.456.789-09")]
    [InlineData("529.982.247-25")]
    public void CpfValido(string cpf) => Assert.True(ValidadorDocumento.ValidarCpf(cpf));

    [Theory]
    [InlineData("111.111.111-11")]
    [InlineData("123.456.789-00")]
    [InlineData("123")]
    public void CpfInvalido(string cpf) => Assert.False(ValidadorDocumento.ValidarCpf(cpf));

    [Theory]
    [InlineData("04.252.011/0001-10")]
    [InlineData("11.222.333/0001-81")]
    public void CnpjValido(string cnpj) => Assert.True(ValidadorDocumento.ValidarCnpj(cnpj));

    [Theory]
    [InlineData("11.111.111/1111-11")]
    [InlineData("04.252.011/0001-11")]
    public void CnpjInvalido(string cnpj) => Assert.False(ValidadorDocumento.ValidarCnpj(cnpj));

    [Theory]
    [InlineData("cliente@empresa.com")]
    [InlineData("cliente+teste@dominio.com.br")]
    public void EmailFormatoValido(string email) => Assert.True(ValidadorEmail.FormatoValido(email));

    [Theory]
    [InlineData("sem-arroba")]
    [InlineData("usuario@mailinator.com")]
    public void EmailFormatoOuDescartavelInvalido(string email)
    {
        Assert.False(ValidadorEmail.FormatoValido(email) && !ValidadorEmail.DominioDescartavel(email));
    }
}
