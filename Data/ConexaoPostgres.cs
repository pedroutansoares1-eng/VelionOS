using Npgsql;

namespace GestPro.Data;

/// <summary>
/// Converte a connection string em formato URI (<c>postgres://</c> e
/// <c>postgresql://</c>) para o formato chave=valor que o Npgsql aceita.
/// </summary>
/// <remarks>
/// Neon, Render, Heroku e Supabase entregam o valor como URI —
/// <c>postgresql://usuario:senha@host/banco?sslmode=require</c>. O Npgsql recusa
/// esse formato com <see cref="ArgumentException"/> ("Couldn't set
/// postgresql://..."), e o app anunciava suporte a <c>DATABASE_URL</c> sem tratar
/// a forma em que o provedor entrega o valor: o boot ficava em retry até morrer.
///
/// Qualquer string que não seja URI passa intacta — quem já usa chave=valor não
/// paga nada pela normalização.
/// </remarks>
public static class ConexaoPostgres
{
    /// <summary>Indica se o valor está no formato URI de PostgreSQL.</summary>
    public static bool EhUri(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return false;

        var texto = connectionString.TrimStart();
        return texto.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
            || texto.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Devolve a string em formato chave=valor. Valores que não são URI, ou que
    /// não podem ser interpretados, voltam sem alteração para que o Npgsql
    /// reporte o erro real em vez de receber uma string remontada pela metade.
    /// </summary>
    public static string? Normalizar(string? connectionString)
    {
        if (!EhUri(connectionString)) return connectionString;

        var texto = connectionString!.Trim();
        if (!Uri.TryCreate(texto, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
            return connectionString;

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            // Esquemas postgres:// não têm porta padrão para o System.Uri (Port = -1).
            Port = uri.Port > 0 ? uri.Port : 5432
        };

        var banco = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
        if (!string.IsNullOrWhiteSpace(banco)) builder.Database = banco;

        // UserInfo é "usuario:senha"; a senha pode conter ':', então split em 2.
        var credenciais = uri.UserInfo.Split(':', 2);
        if (credenciais[0].Length > 0) builder.Username = Uri.UnescapeDataString(credenciais[0]);
        if (credenciais.Length > 1) builder.Password = Uri.UnescapeDataString(credenciais[1]);

        foreach (var parametro in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var partes = parametro.Split('=', 2);
            var chave = Uri.UnescapeDataString(partes[0]).ToLowerInvariant();
            var valor = partes.Length > 1 ? Uri.UnescapeDataString(partes[1]) : string.Empty;

            // Parâmetros desconhecidos são ignorados de propósito: a URI pode trazer
            // extras de outros provedores sem impedir a conexão.
            switch (chave)
            {
                case "sslmode":
                    if (MapearSslMode(valor) is { } sslMode) builder.SslMode = sslMode;
                    break;
                case "ssl":
                    builder.SslMode = valor is "true" or "1" ? SslMode.Require : SslMode.Disable;
                    break;
                case "channel_binding":
                    if (MapearChannelBinding(valor) is { } channelBinding) builder.ChannelBinding = channelBinding;
                    break;
                case "application_name" when valor.Length > 0:
                    builder.ApplicationName = valor;
                    break;
                case "connect_timeout" when int.TryParse(valor, out var segundos) && segundos > 0:
                    builder.Timeout = segundos;
                    break;
                case "command_timeout" when int.TryParse(valor, out var segundosComando) && segundosComando > 0:
                    builder.CommandTimeout = segundosComando;
                    break;
                case "options" when valor.Length > 0:
                    builder.Options = valor;
                    break;
                case "search_path" when valor.Length > 0:
                    builder.SearchPath = valor;
                    break;
            }
        }

        return builder.ConnectionString;
    }

    private static SslMode? MapearSslMode(string valor) => valor.ToLowerInvariant() switch
    {
        "disable" => SslMode.Disable,
        "allow" => SslMode.Allow,
        "prefer" => SslMode.Prefer,
        "require" => SslMode.Require,
        "verify-ca" => SslMode.VerifyCA,
        "verify-full" => SslMode.VerifyFull,
        _ => null
    };

    private static ChannelBinding? MapearChannelBinding(string valor) => valor.ToLowerInvariant() switch
    {
        "disable" => ChannelBinding.Disable,
        "prefer" => ChannelBinding.Prefer,
        "require" => ChannelBinding.Require,
        _ => null
    };
}
