using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace GestPro.Services;

public static class ValidadorDocumento
{
    public static string ApenasDigitos(string? documento) => Regex.Replace(documento ?? string.Empty, "\\D", string.Empty);

    public static bool ValidarCpf(string cpf)
    {
        var d = ApenasDigitos(cpf);
        if (d.Length != 11 || d.Distinct().Count() == 1) return false;
        var soma = Enumerable.Range(0, 9).Sum(i => (d[i] - '0') * (10 - i));
        var primeiro = soma % 11 < 2 ? 0 : 11 - soma % 11;
        if (primeiro != d[9] - '0') return false;
        soma = Enumerable.Range(0, 10).Sum(i => (d[i] - '0') * (11 - i));
        var segundo = soma % 11 < 2 ? 0 : 11 - soma % 11;
        return segundo == d[10] - '0';
    }

    public static bool ValidarCnpj(string cnpj)
    {
        var d = ApenasDigitos(cnpj);
        if (d.Length != 14 || d.Distinct().Count() == 1) return false;
        var pesos = new[] { 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2 };
        var soma = pesos.Select((peso, i) => peso * (d[i] - '0')).Sum();
        var primeiro = soma % 11 < 2 ? 0 : 11 - soma % 11;
        if (primeiro != d[12] - '0') return false;
        pesos = new[] { 6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2 };
        soma = pesos.Select((peso, i) => peso * (d[i] - '0')).Sum();
        var segundo = soma % 11 < 2 ? 0 : 11 - soma % 11;
        return segundo == d[13] - '0';
    }

    public static string? DetectarTipo(string? documento)
    {
        var tamanho = ApenasDigitos(documento).Length;
        return tamanho == 11 ? "CPF" : tamanho == 14 ? "CNPJ" : null;
    }

    public static bool Validar(string? documento) => DetectarTipo(documento) switch
    {
        "CPF" => ValidarCpf(documento!),
        "CNPJ" => ValidarCnpj(documento!),
        _ => false
    };
}

public sealed class ValidarCpfCnpjAttribute : ValidationAttribute
{
    public ValidarCpfCnpjAttribute() => ErrorMessage = "CPF/CNPJ inválido — verifique os dígitos digitados.";
    public override bool IsValid(object? value) => string.IsNullOrWhiteSpace(value as string) || ValidadorDocumento.Validar(value as string);
}
