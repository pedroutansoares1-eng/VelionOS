using GestPro.Data;
using GestPro.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GestPro.Tests;

/// <summary>
/// Fase 8: o seed inicial precisa tolerar a corrida de startup. Antes, quando
/// dois processos subiam juntos, o segundo batia em
/// "UNIQUE constraint failed: Users.Username" e derrubava o boot do container.
/// </summary>
public class DbInitializerSeedTests
{
    private const string AdminPassword = "Admin#Teste2026";
    private const string VendedorPassword = "Vend#Teste2026";

    public DbInitializerSeedTests()
    {
        // O seed lê as senhas direto do ambiente (ver DbInitializer).
        Environment.SetEnvironmentVariable("GESTPRO_ADMIN_PASSWORD", AdminPassword);
        Environment.SetEnvironmentVariable("GESTPRO_VENDEDOR_PASSWORD", VendedorPassword);
    }

    private static AppDbContext NewContext(string dbPath)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            // Mesma supressão do caminho SQLite do Program.cs: as migrations são
            // scaffoldeadas para Postgres, então o SQLite "parece" ter drift.
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        return new AppDbContext(options);
    }

    private static string NewDbPath() =>
        Path.Combine(Path.GetTempPath(), $"gestpro-seed-{Guid.NewGuid():N}.db");

    [Fact]
    public void Initialize_ComBancoVazio_SemeiaOsDoisUsuarios()
    {
        var path = NewDbPath();
        try
        {
            using var db = NewContext(path);
            DbInitializer.Initialize(db, includeDemoData: false);

            Assert.Equal(2, db.Users.Count());
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void Initialize_ChamadoDuasVezes_NaoDuplicaNemLanca()
    {
        var path = NewDbPath();
        try
        {
            using (var db = NewContext(path))
                DbInitializer.Initialize(db, includeDemoData: false);

            // Segunda subida (ex.: reinício do container) precisa ser no-op.
            var ex = Record.Exception(() =>
            {
                using var db = NewContext(path);
                DbInitializer.Initialize(db, includeDemoData: false);
            });

            Assert.Null(ex);

            using var check = NewContext(path);
            Assert.Equal(2, check.Users.Count());
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void Seed_ToleraCorridaDeStartup_QuandoOutroProcessoJaSemeou()
    {
        var path = NewDbPath();
        try
        {
            using var db = NewContext(path);
            db.Database.Migrate();

            // Simula o "outro pod" que venceu a corrida: os usuários já existem.
            db.Users.Add(new User
            {
                Username = "admin",
                Email = "admin@gestpro.com",
                FullName = "Administrador Geral",
                Role = "Admin",
                EmailConfirmado = true,
                PasswordHash = "hash-de-outro-processo",
                SecurityStamp = Guid.NewGuid().ToString("N"),
                CreatedAt = DateTime.UtcNow
            });
            db.SaveChanges();

            // Este processo tenta inserir os mesmos usuários: deve tolerar a
            // violação de unicidade em vez de derrubar o boot.
            var ex = Record.Exception(() =>
                DbInitializer.InsertInitialUsers(db, includeDemoData: false, logger: null));

            Assert.Null(ex);
            Assert.Single(db.Users.Where(u => u.Username == "admin"));
        }
        finally { Cleanup(path); }
    }

    private static void Cleanup(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* melhor esforço: arquivo temporário órfão não invalida o teste */ }
    }
}
