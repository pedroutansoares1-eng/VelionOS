using System.Net;
using GestPro.Data;
using GestPro.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

/// <summary>
/// Fase 10: índices nas colunas filtradas, unicidade de <c>Order.OrderNumber</c>
/// e a numeração sob concorrência (retry sobre violação de unicidade, já que
/// "próximo número" é um check-then-act).
/// </summary>
[Collection(nameof(IntegrationCollection))]
public class Fase10DataTests
{
    private readonly GestProWebAppFactory _factory;

    public Fase10DataTests(GestProWebAppFactory factory) => _factory = factory;

    private async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await query(db);
    }

    private static bool TemIndice(AppDbContext db, Type entidade, string propriedade, bool unico)
    {
        var tipo = db.Model.FindEntityType(entidade);
        return tipo is not null && tipo.GetIndexes().Any(i =>
            i.IsUnique == unico && i.Properties.Any(p => p.Name == propriedade));
    }

    [Fact]
    public void Modelo_TemIndiceUnicoEmOrderNumberEIndicesDeFiltro()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // O índice único é o que torna a numeração segura sob concorrência:
        // transforma a colisão (check-then-act) em erro detectável.
        Assert.True(TemIndice(db, typeof(Order), nameof(Order.OrderNumber), unico: true),
            "Order.OrderNumber precisa de índice único.");
        Assert.True(TemIndice(db, typeof(Order), nameof(Order.Status), unico: false));
        Assert.True(TemIndice(db, typeof(Order), nameof(Order.OrderDate), unico: false));
        Assert.True(TemIndice(db, typeof(Customer), nameof(Customer.Name), unico: false));
        Assert.True(TemIndice(db, typeof(FinancialTransaction), nameof(FinancialTransaction.Type), unico: false));
        Assert.True(TemIndice(db, typeof(NotaFiscal), nameof(NotaFiscal.DataEmissao), unico: false));
    }

    [Fact]
    public async Task CriarPedidoComNumeroJaExistente_GeraSufixoEmVezDeFalhar()
    {
        var clienteId = await QueryAsync(db => db.Customers.Select(c => c.Id).FirstAsync());
        var client = await _factory.GetAuthenticatedClientAsync(
            GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);
        var token = await client.GetAntiForgeryTokenAsync("/Orders/Create");

        // "PED-0002" já existe no seed: o INSERT bate no índice único e o
        // controller tenta o próximo sufixo em vez de devolver 500.
        var response = await client.PostAsync("/Orders/Create", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["OrderNumber"] = "PED-0002",
                ["CustomerId"] = clienteId.ToString(),
                ["OrderDate"] = DateTime.UtcNow.ToString("yyyy-MM-dd"),
                ["Status"] = "Pendente",
                ["Items[0].Description"] = "Item de teste - Fase 10",
                ["Items[0].Quantity"] = "1",
                ["Items[0].UnitPrice"] = "10.00",
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.True(await QueryAsync(db => db.Orders.AnyAsync(o => o.OrderNumber == "PED-0002-2")),
            "Esperava o número com sufixo -2 depois da colisão.");
    }

    [Fact]
    public async Task EmitirNotaFiscal_DoisPedidosConcluidos_NumeracaoSequencialEUnica()
    {
        var pedidos = await QueryAsync(async db =>
        {
            var admin = await db.Users.FirstAsync(u => u.Username == GestProWebAppFactory.AdminUser);
            var cliente = await db.Customers.FirstAsync();

            var a = new Order
            {
                OrderNumber = "PED-FASE10-A",
                CustomerId = cliente.Id,
                UserId = admin.Id,
                Status = "Concluído",
                TotalAmount = 200m
            };
            a.Items.Add(new OrderItem { Description = "Serviço A", Quantity = 1, UnitPrice = 200m });

            var b = new Order
            {
                OrderNumber = "PED-FASE10-B",
                CustomerId = cliente.Id,
                UserId = admin.Id,
                Status = "Concluído",
                TotalAmount = 300m
            };
            b.Items.Add(new OrderItem { Description = "Serviço B", Quantity = 1, UnitPrice = 300m });

            db.Orders.AddRange(a, b);
            await db.SaveChangesAsync();
            return new List<int> { a.Id, b.Id };
        });

        var client = await _factory.GetAuthenticatedClientAsync(
            GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);
        var token = await client.GetAntiForgeryTokenAsync("/Users/Create");

        // O formulário de emissão manda "pedidoId" no corpo (não na rota).
        foreach (var pedidoId in pedidos)
        {
            var response = await client.PostAsync("/NotasFiscais/Emitir", new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["pedidoId"] = pedidoId.ToString(),
                    ["__RequestVerificationToken"] = token
                }));
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        }

        var numeros = await QueryAsync(db => db.NotasFiscais
            .Where(n => pedidos.Contains(n.PedidoId))
            .OrderBy(n => n.Numero)
            .Select(n => n.Numero)
            .ToListAsync());

        Assert.Equal(2, numeros.Count);
        Assert.Equal(2, numeros.Distinct().Count());
        Assert.Equal(numeros[0] + 1, numeros[1]);
    }
}
