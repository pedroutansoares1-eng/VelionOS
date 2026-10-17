using GestPro.Models;
using GestPro.Validation;

namespace GestPro.Tests;

/// <summary>
/// Regressão das regras de segurança das fases 1-3: política de senha,
/// usernames, validação de documento e unicidade do security stamp.
/// </summary>
public class SecurityTests
{
    [Theory]
    [InlineData("Senha#Fort1")]
    [InlineData("Abc@1234x")]
    [InlineData("Tr4bu!hado")]
    public void SenhaForteAceita(string senha) => Assert.True(ValidationRules.IsStrongPassword(senha));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("curta1@")]           // 7 caracteres (abaixo do mínimo)
    [InlineData("abcdefgh")]           // sem maiúscula, dígito e especial
    [InlineData("ABCDEFGH")]           // sem minúscula, dígito e especial
    [InlineData("Abcdefgh@")]          // sem dígito
    [InlineData("Abcdefg1")]           // sem caractere especial
    [InlineData("abcdefghA1")]         // sem caractere especial (redundante, garante)
    [InlineData("senha123")]           // óbvia + fraca
    [InlineData("12345678")]           // óbvia
    [InlineData("password")]           // óbvia
    [InlineData("qwerty123")]          // óbvia
    public void SenhaFracaRejeitada(string? senha) => Assert.False(ValidationRules.IsStrongPassword(senha));

    [Fact]
    public void SenhaDaListaObviaExataEhRejeitadaMesmoComCaseDiferente()
    {
        // A lista de óbvias é comparada por igualdade exata (lowercase).
        Assert.False(ValidationRules.IsStrongPassword("Senha123"));
        Assert.False(ValidationRules.IsStrongPassword("Qwerty123"));
        Assert.False(ValidationRules.IsStrongPassword("Password"));
    }

    [Theory]
    [InlineData("ab")]                // abaixo do mínimo (4)
    [InlineData("1user")]              // não começa com letra
    [InlineData("us er")]              // espaço
    [InlineData("user@name")]          // caractere inválido
    [InlineData("username_com_uma_cadeia_muito_longa_demais")]
    public void UsernameInvalidoRejeitado(string username) => Assert.False(new UsernameAttribute().IsValid(username));

    [Theory]
    [InlineData("pedro")]
    [InlineData("pedro.utansoares")]
    [InlineData("user_name1")]
    public void UsernameValidoAceito(string username) => Assert.True(new UsernameAttribute().IsValid(username));

    [Fact]
    public void SecurityStampEhUnicoPorUsuario()
    {
        var u1 = new User { Username = "a1", Email = "a@a.com", FullName = "A", PasswordHash = "x", Role = "Vendedor" };
        var u2 = new User { Username = "b1", Email = "b@b.com", FullName = "B", PasswordHash = "x", Role = "Vendedor" };
        Assert.False(string.IsNullOrWhiteSpace(u1.SecurityStamp));
        Assert.NotEqual(u1.SecurityStamp, u2.SecurityStamp);
    }

    [Fact]
    public void SecurityStampNaoEhEspacoEmBranco()
    {
        var u = new User { Username = "c1", Email = "c@c.com", FullName = "C", PasswordHash = "x", Role = "Admin" };
        Assert.Matches("^[0-9a-f]{32}$", u.SecurityStamp);
    }
}
