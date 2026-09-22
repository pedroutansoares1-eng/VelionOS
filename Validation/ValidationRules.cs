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

    public static bool IsStrongPassword(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length < 8) return false;
        var obvious = new[] { "12345678", "password", "senha123", "qwerty123" };
        return !obvious.Contains(value.ToLowerInvariant()) && Regex.IsMatch(value, "[A-Z]") && Regex.IsMatch(value, "[a-z]") && Regex.IsMatch(value, "\\d") && Regex.IsMatch(value, "[^a-zA-Z0-9]");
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

public sealed class PersonNameAttribute : ValidationAttribute
{
    public PersonNameAttribute() => ErrorMessage = "Informe um nome com pelo menos 3 letras e espaços.";
    public override bool IsValid(object? value) => value is string s && s.Trim().Length >= 3 && Regex.IsMatch(s.Trim(), "^[\\p{L} ]+$");
}
