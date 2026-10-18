using System.Net;
using System.Text.Json;
using GestPro.Data;
using GestPro.Models;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

/// <summary>
/// Fase 13: unicidade garantida pelo banco (e não por checagem em código) para
/// usuário, e-mail e documento de cliente.
/// </summary>
/// <remarks>
/// O padrão antigo era <c>AnyAsync(...)</c> seguido de <c>INSERT</c>: duas
/// requisições simultâneas passavam pela checagem e gravavam duplicado, e a
/// comparação com <c>ToLower()</c> ainda impedia o uso de índice. Os testes
/// abaixo atacam a garantia no nível do banco — que é o que sobrevive à corrida —
/// e conferem que o usuário recebe mensagem de negócio em vez de 500.
/// </remarks>
[Collection(nameof(IntegrationCollection))]
public class Fase13UnicidadeTests
{
    private readonly GestProWebAppFactory _factory;

    public Fase13UnicidadeTests(GestProWebAppFactory factory) => _factory = factory;

    private HttpClient NewClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await action(db);
    }

    private static User NovoUsuario(string email, string username) => new()
    {
        Username = username,
        Email = email,
        FullName = "Usuário de Teste",
        PasswordHash = "hash-qualquer",
        Role = "Vendedor",
        EmailConfirmado = true
    };

    [Fact]
    public async Task Normalizacao_ÉAplicadaNaGravacao()
    {
        var sufixo = Guid.NewGuid().ToString("N")[..8];

        var user = await WithDbAsync(async db =>
        {
            var u = NovoUsuario($"  Teste.{sufixo}@Exemplo.COM  ", $"  Teste.{sufixo}  ");
            db.Users.Add(u);
            await db.SaveChangesAsync();
            return u;
        });

        // A coluna exibida preserva o que foi digitado (só sem espaços nas pontas,
        // responsabilidade do chamador); a chave de unicidade é sempre minúscula e
        // sem espaços — inclusive quando o valor foi gravado direto pelo EF.
        Assert.Equal($"teste.{sufixo}@exemplo.com", user.EmailNormalized);
        Assert.Equal($"teste.{sufixo}", user.UsernameNormalized);

        var customer = await WithDbAsync(async db =>
        {
            var c = new Customer
            {
                Name = $"Cliente Normalizado {sufixo}",
                Phone = "(11) 90000-0000",
                Email = $"  Contato.{sufixo}@Exemplo.COM ",
                CpfCnpj = "111.222.333-44"
            };
            db.Customers.Add(c);
            await db.SaveChangesAsync();
            return c;
        });

        Assert.Equal($"contato.{sufixo}@exemplo.com", customer.EmailNormalized);
        Assert.Equal("11122233344", customer.CpfCnpjNormalized);
    }

    [Fact]
    public async Task Usuario_EmailDuplicadoComOutraCaixa_ÉRejeitadoPeloBanco()
    {
        var sufixo = Guid.NewGuid().ToString("N")[..8];

        await WithDbAsync(async db =>
        {
            db.Users.Add(NovoUsuario($"dup.{sufixo}@exemplo.com", $"dup{sufixo}"));
            return await db.SaveChangesAsync();
        });

        // Sem passar por nenhuma checagem de controller: é o índice único que
        // precisa barrar (é o que acontece quando duas requisições concorrentes
        // passam pelo AnyAsync ao mesmo tempo).
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => WithDbAsync(async db =>
        {
            db.Users.Add(NovoUsuario($"DUP.{sufixo}@EXEMPLO.com", $"outro{sufixo}"));
            return await db.SaveChangesAsync();
        }));

        Assert.True(DbErrors.IsDuplicateKeyViolation(ex), "A violação deveria ser reconhecida como duplicidade.");
    }

    [Fact]
    public async Task Usuario_UsernameDuplicadoComOutraCaixa_ÉRejeitadoPeloBanco()
    {
        var sufixo = Guid.NewGuid().ToString("N")[..8];

        await WithDbAsync(async db =>
        {
            db.Users.Add(NovoUsuario($"nome.{sufixo}@exemplo.com", $"Nome{sufixo}"));
            return await db.SaveChangesAsync();
        });

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => WithDbAsync(async db =>
        {
            db.Users.Add(NovoUsuario($"outro.{sufixo}@exemplo.com", $"nome{sufixo}"));
            return await db.SaveChangesAsync();
        }));

        Assert.True(DbErrors.IsDuplicateKeyViolation(ex));
    }

    [Fact]
    public async Task Cliente_DocumentoComMascaraESemMascara_SaoOMesmoRegistro()
    {
        var sufixo = Guid.NewGuid().ToString("N")[..8];
        var cpf = "52998224725"; // dígitos diferentes a cada teste pelo e-mail, o documento é o mesmo de propósito

        await WithDbAsync(async db =>
        {
            db.Customers.Add(new Customer
            {
                Name = $"Cliente Mascara {sufixo}",
                Phone = "(11) 90000-0000",
                Email = $"mascara.{sufixo}@exemplo.com",
                CpfCnpj = "529.982.247-25"
            });
            return await db.SaveChangesAsync();
        });

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => WithDbAsync(async db =>
        {
            db.Customers.Add(new Customer
            {
                Name = $"Cliente Sem Mascara {sufixo}",
                Phone = "(11) 90000-0000",
                Email = $"semmascara.{sufixo}@exemplo.com",
                CpfCnpj = cpf
            });
            return await db.SaveChangesAsync();
        }));

        Assert.True(DbErrors.IsDuplicateKeyViolation(ex));
    }

    [Fact]
    public async Task Cliente_EmailDuplicadoComOutraCaixa_ÉRejeitadoPeloBanco()
    {
        var sufixo = Guid.NewGuid().ToString("N")[..8];

        await WithDbAsync(async db =>
        {
            db.Customers.Add(new Customer
            {
                Name = $"Cliente Email A {sufixo}",
                Phone = "(11) 90000-0000",
                Email = $"cliente.{sufixo}@exemplo.com"
            });
            return await db.SaveChangesAsync();
        });

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => WithDbAsync(async db =>
        {
            db.Customers.Add(new Customer
            {
                Name = $"Cliente Email B {sufixo}",
                Phone = "(11) 90000-0000",
                Email = $"CLIENTE.{sufixo}@EXEMPLO.COM"
            });
            return await db.SaveChangesAsync();
        }));

        Assert.True(DbErrors.IsDuplicateKeyViolation(ex));
    }

    [Fact]
    public async Task Login_AceitaUsuarioComOutraCaixa()
    {
        using var client = NewClient();
        var token = await client.GetAntiForgeryTokenAsync("/Account/Login");

        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Username"] = GestProWebAppFactory.AdminUser.ToUpperInvariant(),
                ["Password"] = GestProWebAppFactory.AdminPassword,
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Dashboard", GestProWebAppFactory.CaminhoDoRedirecionamento(response));
    }

    [Fact]
    public async Task CheckAvailability_DetectaEmailEmOutraCaixa()
    {
        using var client = NewClient();

        var json = await client.GetStringAsync(
            $"/Account/CheckAvailability?email={Uri.EscapeDataString(GestProWebAppFactory.AdminUser + "@GESTPRO.COM")}");

        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetProperty("emailTaken").GetBoolean());
    }

    [Fact]
    public async Task CheckAvailabilityCliente_DetectaDocumentoComMascara()
    {
        // Cliente do seed: CPF/CNPJ "12.345.678/0001-90" gravado como dígitos.
        var client = await _factory.GetAuthenticatedClientAsync(
            GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

        var json = await client.GetStringAsync(
            $"/Customers/CheckAvailability?cpfCnpj={Uri.EscapeDataString("12.345.678/0001-90")}");

        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetProperty("documentTaken").GetBoolean());
    }

    [Fact]
    public async Task Register_EmailDuplicadoEmOutraCaixa_NaoCriaContaENaoRetorna500()
    {
        using var client = NewClient();
        var token = await client.GetAntiForgeryTokenAsync("/Account/Register");

        var response = await client.PostAsync("/Account/Register", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["FullName"] = "Fulano Duplicado",
                ["Email"] = GestProWebAppFactory.AdminUser.ToUpperInvariant() + "@GESTPRO.COM",
                ["Password"] = "Senha#Forte2026",
                ["ConfirmPassword"] = "Senha#Forte2026",
                ["__RequestVerificationToken"] = token
            }));

        // Antes: a checagem não pegava a diferença de caixa, o INSERT estourava o
        // índice único e o cadastro virava 500.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        // O Razor codifica acentos ("j&#xE1;"), então a checagem é pelo trecho sem acento.
        Assert.Contains("cadastrado", body);

        var contas = await WithDbAsync(db => db.Users.CountAsync(
            u => u.EmailNormalized == "admin@gestpro.com"));
        Assert.Equal(1, contas);
    }
}
