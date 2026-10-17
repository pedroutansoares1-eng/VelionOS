using GestPro.Validation;

namespace GestPro.Data;

/// <summary>
/// Chaves de comparação usadas nas colunas *Normalized.
/// </summary>
/// <remarks>
/// Existiam dois problemas nas checagens de unicidade herdadas: a comparação era
/// feita com <c>ToLower()</c> dos dois lados (o que anula qualquer índice sobre a
/// coluna crua) e era um check-then-act — dois requests simultâneos passavam pela
/// checagem e gravavam duplicado. A coluna normalizada resolve o primeiro; o
/// índice único, o segundo.
/// </remarks>
public static class Normalization
{
    /// <summary>Minúsculas e sem espaços nas pontas (usuário, e-mail).</summary>
    public static string Key(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>Igual a <see cref="Key"/>, mas devolve null quando não há valor.</summary>
    public static string? OptionalKey(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : Key(value);

    /// <summary>
    /// Documento apenas com dígitos: "12.345.678/0001-90" e "12345678000190"
    /// passam a ser o mesmo registro (antes conviviam como dois).
    /// </summary>
    public static string? Document(string? value)
    {
        var digits = ValidationRules.Digits(value);
        return digits.Length == 0 ? null : digits;
    }
}
