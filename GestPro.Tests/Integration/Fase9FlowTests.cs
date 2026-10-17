using System.Net;
using GestPro.Data;
using GestPro.Models;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

/// <summary>
/// Cobre as correções de segurança/robustez da Fase 9 pelo pipeline HTTP real:
/// isolamento de pedidos por vendedor no detalhe do cliente, bloqueio de
/// exclusão de pedido com nota fiscal, proteção do último admin, usuário criado
/// pelo admin já confirmado e whitelist do lançamento financeiro.
/// </summary>
[Collection(nameof(IntegrationCollection))]
public class Fase9FlowTests
{
    private readonly GestProWebAppFactory _factory;

    public Fase9FlowTests(GestProWebAppFactory factory) => _factory = factory;

    private Task<HttpClient> AdminAsync() =>
        _factory.GetAuthenticatedClientAsync(GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

    private Task<HttpClient> VendedorAsync() =>
        _factory.GetAuthenticatedClientAsync(GestProWebAppFactory.VendedorUser, GestProWebAppFactory.VendedorPassword);

    /// <summary>Abre um escopo de DI e consulta o banco diretamente (arrange/assert).</summary>
    private async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await query(db);
    }

    [Fact]
    public async Task DetalheDoCliente_VendedorNaoVePedidoDeOutroVendedor()
    {
        // PED-0001 pertence ao admin (seed). O vendedor não pode vê-lo no
        // detalhe do cliente compartilhado — antes o Include(c => c.Orders) sem
        // filtro anulava o isolamento por dono aplicado no OrdersController.
        var pedido = await QueryAsync(db => db.Orders.AsNoTracking()
            .FirstAsync(o => o.OrderNumber == "PED-0001"));

        var vendedor = await VendedorAsync();
        var htmlVendedor = await vendedor.GetStringAsync($"/Customers/Details/{pedido.CustomerId}");
        Assert.DoesNotContain("PED-0001", htmlVendedor);

        // Controle: o admin continua enxergando o pedido na mesma tela (o filtro
        // não está simplesmente escondendo tudo).
        var admin = await AdminAsync();
        var htmlAdmin = await admin.GetStringAsync($"/Customers/Details/{pedido.CustomerId}");
        Assert.Contains("PED-0001", htmlAdmin);
    }

    [Fact]
    public async Task ExcluirPedidoComNotaFiscal_EhBloqueado()
    {
        // Pedido dedicado (não mexe nos dados do seed) com nota fiscal emitida.
        var orderId = await QueryAsync(async db =>
        {
            var admin = await db.Users.FirstAsync(u => u.Username == GestProWebAppFactory.AdminUser);
            var customer = await db.Customers.FirstAsync();

            var order = new Order
            {
                OrderNumber = "PED-FASE9-NF",
                CustomerId = customer.Id,
                UserId = admin.Id,
                Status = "Fechado",
                TotalAmount = 100m
            };
            db.Orders.Add(order);
            await db.SaveChangesAsync();

            db.NotasFiscais.Add(new NotaFiscal
            {
                Numero = 900001,
                Serie = "T9",
                ClienteId = customer.Id,
                PedidoId = order.Id,
                ValorTotal = 100m,
                ChaveAcesso = new string('7', 44)
            });
            await db.SaveChangesAsync();
            return order.Id;
        });

        var client = await AdminAsync();
        var token = await client.GetAntiForgeryTokenAsync("/Users/Create");

        var response = await client.PostAsync($"/Orders/Delete/{orderId}",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token
            }));

        // Antes a FK RESTRICT estourava DbUpdateException (500). Agora o pedido é
        // bloqueado com uma mensagem e continua existindo.
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.True(await QueryAsync(db => db.Orders.AnyAsync(o => o.Id == orderId)),
            "O pedido com nota fiscal não deveria ter sido excluído.");
    }

    [Fact]
    public async Task UltimoAdmin_NaoPodeSerExcluidoNemRebaixado()
    {
        var adminId = await QueryAsync(db => db.Users
            .Where(u => u.Username == GestProWebAppFactory.AdminUser)
            .Select(u => u.Id)
            .FirstAsync());

        var client = await AdminAsync();
        var token = await client.GetAntiForgeryTokenAsync("/Users/Create");

        // Excluir a própria conta (o único admin) é bloqueado.
        var deleteResponse = await client.PostAsync($"/Users/Delete/{adminId}",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token
            }));
        Assert.Equal(HttpStatusCode.Redirect, deleteResponse.StatusCode);
        Assert.True(await QueryAsync(db => db.Users.AnyAsync(u => u.Id == adminId)),
            "O último admin não deveria ter sido excluído.");

        // Rebaixar o último admin também é bloqueado (volta ao formulário com erro).
        var editResponse = await client.PostAsync($"/Users/Edit/{adminId}", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["fullName"] = "Administrador Geral",
                ["email"] = "admin@gestpro.com",
                ["role"] = "Vendedor",
                ["__RequestVerificationToken"] = token
            }));
        Assert.Equal(HttpStatusCode.OK, editResponse.StatusCode);
        Assert.Equal("Admin", await QueryAsync(db => db.Users
            .Where(u => u.Id == adminId)
            .Select(u => u.Role)
            .FirstAsync()));
    }

    [Fact]
    public async Task UsuarioCriadoPeloAdmin_JaNasceConfirmadoEConsegueLogar()
    {
        const string username = "fase9.vendedor";
        const string password = "Fase9#Teste2026";

        var admin = await AdminAsync();
        var token = await admin.GetAntiForgeryTokenAsync("/Users/Create");

        var create = await admin.PostAsync("/Users/Create", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Username"] = username,
                ["Email"] = "fase9.vendedor@gestpro.com",
                ["FullName"] = "Vendedor Fase Nove",
                ["Role"] = "Vendedor",
                ["Password"] = password,
                ["ConfirmPassword"] = password,
                ["__RequestVerificationToken"] = token
            }));
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);

        // Antes o usuário nasceria com EmailConfirmado=false e sem e-mail de
        // confirmação: "criado com sucesso" na tela, mas login negado para sempre.
        Assert.True(await QueryAsync(db => db.Users
            .Where(u => u.Username == username)
            .Select(u => u.EmailConfirmado)
            .FirstAsync()));

        using var novo = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        var loginToken = await novo.GetAntiForgeryTokenAsync("/Account/Login");
        var login = await novo.PostAsync("/Account/Login", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Username"] = username,
                ["Password"] = password,
                ["__RequestVerificationToken"] = loginToken
            }));

        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Contains("/Dashboard", login.Headers.Location!.ToString());
    }

    [Fact]
    public async Task LancamentoFinanceiro_TipoForaDaWhitelist_EhRejeitado()
    {
        var client = await AdminAsync();

        // Controle: um lançamento válido é aceito (prova que o binding funciona).
        var validToken = await client.GetAntiForgeryTokenAsync("/Financial/CreateTransaction");
        var valid = await client.PostAsync("/Financial/CreateTransaction", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Description"] = "CONTROLE-FASE9",
                ["Type"] = "Entrada",
                ["Category"] = "Vendas",
                ["Amount"] = "10.00",
                ["__RequestVerificationToken"] = validToken
            }));
        Assert.Equal(HttpStatusCode.Redirect, valid.StatusCode);
        Assert.True(await QueryAsync(db => db.FinancialTransactions
            .AnyAsync(t => t.Description == "CONTROLE-FASE9")));

        // Tipo fora da whitelist: rejeitado (200 no formulário) e nada persistido.
        var invalidToken = await client.GetAntiForgeryTokenAsync("/Financial/CreateTransaction");
        var invalid = await client.PostAsync("/Financial/CreateTransaction", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Description"] = "INVALIDO-FASE9",
                ["Type"] = "Invasao",
                ["Category"] = "Vendas",
                ["Amount"] = "10.00",
                ["__RequestVerificationToken"] = invalidToken
            }));
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        Assert.False(await QueryAsync(db => db.FinancialTransactions
            .AnyAsync(t => t.Description == "INVALIDO-FASE9")));
    }
}
