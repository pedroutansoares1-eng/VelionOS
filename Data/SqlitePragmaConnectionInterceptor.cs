using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GestPro.Data;

/// <summary>
/// Configura <c>busy_timeout</c> e <c>synchronous</c> sempre que uma conexão
/// SQLite é aberta (inclusive conexões reaproveitadas do pool), para que
/// escritas concorrentes aguardem o lock em vez de lançar <c>SQLite Error 5</c>.
/// </summary>
public sealed class SqlitePragmaConnectionInterceptor : DbConnectionInterceptor
{
    public static readonly SqlitePragmaConnectionInterceptor Instance = new();

    private const string PragmasSql = "PRAGMA busy_timeout = 15000; PRAGMA synchronous = NORMAL;";

    private SqlitePragmaConnectionInterceptor()
    {
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = connection.CreateCommand();
        command.CommandText = PragmasSql;
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = PragmasSql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
