using GestPro.Data;
using Npgsql;

namespace GestPro.Tests;

/// <summary>
/// Normalização da connection string de PostgreSQL.
/// </summary>
/// <remarks>
/// Nasceu de um deploy real no Render + Neon: o app anunciava suporte a
/// DATABASE_URL, mas o Npgsql rejeita a URI que o Neon entrega por padrão
/// ("Couldn't set postgresql://...") e o boot morria depois de cinco retries.
/// Os testes leem o resultado com o próprio NpgsqlConnectionStringBuilder para
/// não depender da ordem/formatação das chaves.
/// </remarks>
public class ConexaoPostgresTests
{
    private static NpgsqlConnectionStringBuilder Ler(string? connectionString)
        => new(ConexaoPostgres.Normalizar(connectionString));

    [Fact]
    public void UriDoNeon_ViraChaveValorQueONpgsqlAceita()
    {
        const string uri = "postgresql://neondb_owner:npg_abc123@ep-dry-dream-ac358tdf-pooler.sa-east-1.aws.neon.tech/neondb?sslmode=require";

        var conexao = Ler(uri);

        Assert.Equal("ep-dry-dream-ac358tdf-pooler.sa-east-1.aws.neon.tech", conexao.Host);
        Assert.Equal(5432, conexao.Port);
        Assert.Equal("neondb", conexao.Database);
        Assert.Equal("neondb_owner", conexao.Username);
        Assert.Equal("npg_abc123", conexao.Password);
        Assert.Equal(SslMode.Require, conexao.SslMode);
    }

    [Fact]
    public void UriComPortaExplicita_RespeitaAPorta()
    {
        var conexao = Ler("postgres://usuario:senha@banco.exemplo.com:6543/gestpro?sslmode=require");

        Assert.Equal("banco.exemplo.com", conexao.Host);
        Assert.Equal(6543, conexao.Port);
        Assert.Equal("gestpro", conexao.Database);
    }

    [Fact]
    public void SenhaComCaracteresCodificados_EhDecodificada()
    {
        var conexao = Ler("postgresql://usuario:p%40ss%3Aword%2F123@host.exemplo.com/db?sslmode=require");

        Assert.Equal("p@ss:word/123", conexao.Password);
    }

    [Fact]
    public void EsquemaPostgresSimples_TambemEhConvertido()
    {
        var conexao = Ler("postgres://usuario:senha@host.exemplo.com/banco");

        Assert.Equal("host.exemplo.com", conexao.Host);
        Assert.Equal("banco", conexao.Database);
        Assert.Equal(5432, conexao.Port);
    }

    [Fact]
    public void ChannelBindingDaUri_EhPreservado()
    {
        var conexao = Ler("postgresql://usuario:senha@host.exemplo.com/db?sslmode=require&channel_binding=require");

        Assert.Equal(ChannelBinding.Require, conexao.ChannelBinding);
    }

    [Fact]
    public void SslTrue_DoHeroku_ViraRequire()
    {
        var conexao = Ler("postgres://usuario:senha@host.exemplo.com/db?ssl=true");

        Assert.Equal(SslMode.Require, conexao.SslMode);
    }

    [Fact]
    public void ParametrosDesconhecidos_NaoImpedemAConversao()
    {
        var conexao = Ler("postgresql://usuario:senha@host.exemplo.com/db?sslmode=require&parametro_estranho=1");

        Assert.Equal("host.exemplo.com", conexao.Host);
        Assert.Equal(SslMode.Require, conexao.SslMode);
    }

    [Theory]
    [InlineData("Host=localhost;Database=gestpro;Username=postgres;SSL Mode=Require")]
    [InlineData("Data Source=gestpro.db")]
    public void ChaveValor_PassaIntacta(string original)
        => Assert.Equal(original, ConexaoPostgres.Normalizar(original));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Vazio_PassaIntacto(string? original)
        => Assert.Equal(original, ConexaoPostgres.Normalizar(original));

    [Theory]
    [InlineData("postgres://usuario@host/db", true)]
    [InlineData("POSTGRESQL://usuario@host/db", true)]
    [InlineData("  postgresql://usuario@host/db", true)]
    [InlineData("Host=host;Database=db", false)]
    [InlineData("data source=gestpro.db", false)]
    [InlineData(null, false)]
    public void EhUri_ReconheceOsDoisEsquemas(string? connectionString, bool esperado)
        => Assert.Equal(esperado, ConexaoPostgres.EhUri(connectionString));
}
