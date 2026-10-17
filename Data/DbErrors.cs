using Microsoft.EntityFrameworkCore;

namespace GestPro.Data;

/// <summary>
/// Reconhece violações de unicidade/chave primária nos dois provedores
/// suportados (PostgreSQL em produção, SQLite em desenvolvimento e testes).
///
/// É a assinatura da corrida de concorrência: dois requests calculam o mesmo
/// "próximo número" entre a checagem e o INSERT (check-then-act) e um deles
/// perde a disputa — o índice único detecta e o chamador tenta de novo com o
/// próximo sufixo.
/// </summary>
public static class DbErrors
{
    public static bool IsDuplicateKeyViolation(DbUpdateException ex) => ex.InnerException switch
    {
        Npgsql.PostgresException pg => pg.SqlState == Npgsql.PostgresErrorCodes.UniqueViolation,
        Microsoft.Data.Sqlite.SqliteException sqlite => sqlite.SqliteErrorCode == 19, // SQLITE_CONSTRAINT
        _ => false
    };
}
