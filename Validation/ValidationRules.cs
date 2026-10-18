using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;

namespace GestPro.Validation;

public static class ValidationRules
{
    public static string Digits(string? value) => Regex.Replace(value ?? "", "\\D", "");

    public static bool IsCpfOrCnpj(string? value)
    {
        var digits = Digits(value);
        return digits.Length == 11 ? IsCpf(digits) : digits.Length == 14 && IsCnpj(digits);
    }

    public static bool IsCpf(string digits)
    {
        if (digits.Length != 11 || digits.Distinct().Count() == 1) return false;
        var sum = 0;
        for (var i = 0; i < 9; i++) sum += (digits[i] - '0') * (10 - i);
        var check = (sum * 10) % 11; if (check == 10) check = 0;
        if (check != digits[9] - '0') return false;
        sum = 0;
        for (var i = 0; i < 10; i++) sum += (digits[i] - '0') * (11 - i);
        check = (sum * 10) % 11; if (check == 10) check = 0;
        return check == digits[10] - '0';
    }

    public static bool IsCnpj(string digits)
    {
        if (digits.Length != 14 || digits.Distinct().Count() == 1) return false;
        var weights = new[] { 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2 };
        var sum = weights.Select((w, i) => w * (digits[i] - '0')).Sum();
        var check = sum % 11 < 2 ? 0 : 11 - sum % 11;
        if (check != digits[12] - '0') return false;
        weights = new[] { 6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2 };
        sum = weights.Select((w, i) => w * (digits[i] - '0')).Sum();
        check = sum % 11 < 2 ? 0 : 11 - sum % 11;
        return check == digits[13] - '0';
    }

    /// <summary>
    /// Bases fracas: uma senha que é só uma dessas palavras — mesmo decorada com
    /// maiúscula, dígito e símbolo — continua sendo a primeira coisa que alguém
    /// tenta.
    /// </summary>
    /// <remarks>
    /// A comparação anterior era por igualdade, e por isso nunca decidia nada: as
    /// quatro entradas da lista original ("password", "senha123", "qwerty123",
    /// "12345678") já reprovavam nas regras de composição — nenhuma tem maiúscula
    /// e símbolo —, enquanto as variantes que a lista parecia querer barrar
    /// ("Senha123!", "Qwerty123!") passavam. A comparação passou a ser por
    /// conteúdo, sobre a casca alfabética da senha: "Senha123!" vira "senha" e é
    /// recusada; "SenhaForte@123" vira "senhaforte" e continua aceita, porque a
    /// regra não pune quem usa uma palavra fraca como parte de uma senha maior.
    /// </remarks>
    private static readonly string[] BasesObvias =
    {
        "password", "senha", "qwerty", "asdf", "admin", "abc", "gestpro", "welcome", "letmein", "brasil"
    };

    public static bool IsStrongPassword(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length < 8) return false;
        return !TemBaseObvia(value) && Regex.IsMatch(value, "[A-Z]") && Regex.IsMatch(value, "[a-z]") && Regex.IsMatch(value, "\\d") && Regex.IsMatch(value, "[^a-zA-Z0-9]");
    }

    /// <summary>
    /// Verdadeiro quando a senha é, ou se reduz a, uma base fraca conhecida.
    /// </summary>
    /// <remarks>
    /// A casca sai dos dígitos e símbolos, então trocas por leet ("S3nh4@2026" vira
    /// "snh") escapam de propósito: caçar leet é papel de uma lista de senhas
    /// vazadas, não de heurística caseira.
    /// </remarks>
    private static bool TemBaseObvia(string value)
    {
        var minuscula = value.ToLowerInvariant();
        if (BasesObvias.Contains(minuscula)) return true;

        var casca = new string(minuscula.Where(char.IsLetter).ToArray());
        return casca.Length > 0 && BasesObvias.Contains(casca);
    }
}

public sealed class UsernameAttribute : ValidationAttribute
{
    public UsernameAttribute() => ErrorMessage = "Usuário deve ter 4 a 20 caracteres, começar com letra e conter apenas letras, números, ponto ou underline.";
    public override bool IsValid(object? value) => value is string s && Regex.IsMatch(s, "^[A-Za-z][A-Za-z0-9._]{3,19}$");
}

public sealed class StrongPasswordAttribute : ValidationAttribute
{
    public StrongPasswordAttribute() => ErrorMessage = "A senha deve ter 8 caracteres, maiúscula, minúscula, número e caractere especial; senhas óbvias não são permitidas.";
    public override bool IsValid(object? value) => ValidationRules.IsStrongPassword(value as string);
}

public sealed class CpfCnpjAttribute : ValidationAttribute
{
    public CpfCnpjAttribute() => ErrorMessage = "CPF inválido — verifique os números digitados";
    public override bool IsValid(object? value) => string.IsNullOrWhiteSpace(value as string) || ValidationRules.IsCpfOrCnpj(value as string);
}

public sealed class BrazilianPhoneAttribute : ValidationAttribute
{
    public BrazilianPhoneAttribute() => ErrorMessage = "Telefone obrigatório com DDD válido.";
    public override bool IsValid(object? value)
    {
        var digits = ValidationRules.Digits(value as string);
        return digits.Length is 10 or 11 && digits[0..2] is var ddd && int.TryParse(ddd, out var n) && n is >= 11 and <= 99;
    }
}

/// <summary>
/// Nome de cliente: pessoa ("João da Silva") ou empresa ("Empresa 3M Ltda").
/// </summary>
/// <remarks>
/// A regra herdada aceitava só letras e espaços, o que recusava razão social de
/// verdade — o próprio seed tem "Maria Oliveira - Soluções Tech", com hífen. O
/// efeito no formulário era pior do que a recusa: um script no cliente apagava em
/// silêncio tudo que não fosse letra, então quem digitava "Empresa 3M Ltda" via o
/// campo virar "Empresa M Ltda" sem nenhum aviso e o cliente era gravado errado.
/// A validação passou a aceitar dígitos e a pontuação que aparece em nome de
/// empresa, continuando a exigir pelo menos 3 letras — quem digita "12345"
/// continua sendo recusado, agora com mensagem visível em vez de mutação muda.
/// </remarks>
public sealed class CustomerNameAttribute : ValidationAttribute
{
    public CustomerNameAttribute() => ErrorMessage = "Informe um nome com pelo menos 3 letras.";

    public override bool IsValid(object? value)
    {
        if (value is not string s) return false;

        var nome = s.Trim();
        return nome.Length >= 3
            && nome.Count(char.IsLetter) >= 3
            && Regex.IsMatch(nome, @"^[\p{L}\d .'&/,()\-]+$");
    }
}
