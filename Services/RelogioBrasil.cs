namespace GestPro.Services;

/// <summary>
/// Hora local do Brasil (São Paulo) derivada de UTC.
/// </summary>
/// <remarks>
/// Criado para a saudação do portal, que antes usava um offset fixo
/// <c>AddHours(-3)</c>: correto hoje (sem horário de verão desde 2019), mas
/// erraria uma hora caso o DST volte. <see cref="TimeZoneInfo"/> resolve a zona
/// pelos dois identificadores possíveis (IANA no Linux, Windows no Windows) e o
/// offset fixo fica apenas como rede de segurança.
/// </remarks>
public static class RelogioBrasil
{
    /// <summary>Identificadores da zona de São Paulo, por plataforma.</summary>
    private static readonly string[] Ids = { "America/Sao_Paulo", "E. South America Standard Time" };

    /// <summary>
    /// Agora em horário de Brasília. Cai para UTC-3 se a zona não existir no host
    /// (imagem mínima sem banco de zonas).
    /// </summary>
    public static DateTime AgoraBrasilia() => Converter(DateTime.UtcNow);

    /// <summary>Converte um instante UTC para o horário de Brasília.</summary>
    public static DateTime Converter(DateTime utc)
    {
        var kind = utc.Kind == DateTimeKind.Utc ? utc : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        foreach (var id in Ids)
        {
            try
            {
                return TimeZoneInfo.ConvertTimeFromUtc(kind, TimeZoneInfo.FindSystemTimeZoneById(id));
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }
        return utc.AddHours(-3);
    }

    /// <summary>"Bom dia" / "Boa tarde" / "Boa noite" pela hora local.</summary>
    public static string Saudacao(DateTime horaLocal) =>
        horaLocal.Hour < 12 ? "Bom dia"
        : horaLocal.Hour < 18 ? "Boa tarde"
        : "Boa noite";
}
