using GestPro.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GestPro.Tests;

/// <summary>
/// Smoke de SQLite contra as migrations reais: aplica-as num banco novo e roda
/// uma leitura básica de cada entidade principal. Pega drift de migration ou de
/// dialeto (coluna/índice que o SQLite recusa) antes do deploy.
/// </summary>
/// <remarks>
/// Reúso do padrão de <see cref="DbInitializerSeedTests"/>: mesmo helper de
/// contexto, mesma supressão de PendingModelChanges (migrations scaffoldeadas
/// contra Postgres). O <see cref="DbInitializer.Initialize"/> já roda
/// <see cref="Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.Migrate"/>.
/// </remarks>
public class SmokeSqliteMigrationsTests
{
    private static AppDbContext NewContext(string dbPath)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            // Mesma supressão do caminho SQLite do Program.cs (ver lá).
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        return new AppDbContext(options);
    }

    private static string NewDbPath() =>
        Path.Combine(Path.GetTempPath(), $"gestpro-smoke-{Guid.NewGuid():N}.db");

    [Fact]
    public void MigracoesAplicamEmSQLite_QueriesBasicasPassam()
    {
        // O seed inicial exige senhas do ambiente (mesmo padrão dos testes de seed).
        Environment.SetEnvironmentVariable("GESTPRO_ADMIN_PASSWORD", "Admin#Teste2026");
        Environment.SetEnvironmentVariable("GESTPRO_VENDEDOR_PASSWORD", "Vend#Teste2026");

        var path = NewDbPath();
        try
        {
            using var db = NewContext(path);
            DbInitializer.Initialize(db, includeDemoData: true);

            Assert.Equal(2, db.Users.Count());
            Assert.True(db.Customers.Count() >= 1);
            Assert.True(db.Orders.Count() >= 1);
            Assert.True(db.OrderItems.Count() >= 1);
            Assert.True(db.Payments.Count() >= 1);
            Assert.True(db.FinancialTransactions.Count() >= 1);
            // NotasFiscais/ContactLeads não têm seed: o que importa é a query
            // rodar contra o dialeto, sem erro de coluna/tipo.
            _ = db.NotasFiscais.Count();
            _ = db.ContactLeads.Count();
        }
        finally { File.Delete(path); }
    }
}
