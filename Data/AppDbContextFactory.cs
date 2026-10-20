using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace GestPro.Data;

public sealed class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>();

        // Usado apenas em design-time (dotnet ef): o modelo é construído sem abrir
        // conexão, então nenhuma credencial real é necessária. A string vem do
        // ambiente quando presente — nada de senha hardcoded no repositório.
        var connectionString = ConexaoPostgres.Normalizar(
            Environment.GetEnvironmentVariable("GESTPRO_DESIGNTIME_CONNECTION")
            ?? "Host=localhost;Database=gestpro;Username=postgres");
        optionsBuilder.UseNpgsql(connectionString);
        return new AppDbContext(optionsBuilder.Options);
    }
}
