using System.Net;
using System.Security.Claims;
using GestPro.Controllers;
using GestPro.Data;
using GestPro.Models;
using GestPro.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace GestPro.Tests.Integration;

/// <summary>
/// Fase 12: as telas que somavam pedidos em memória passaram a agregar no banco.
/// Os testes abaixo garantem que a conta continua a mesma (comparando com a
/// implementação antiga, mantida aqui como referência) e que toda consulta
/// reescrita é traduzida pelos dois provedores — o EF só reclama de tradução em
/// tempo de execução, então uma tela quebrada apareceria como 500 em produção.
/// </summary>
[Collection(nameof(IntegrationCollection))]
public class Fase12ConsultasTests
{
    private readonly GestProWebAppFactory _factory;

    public Fase12ConsultasTests(GestProWebAppFactory factory) => _factory = factory;

    private async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await query(db);
    }

    /// <summary>
    /// Implementação de referência: exatamente o que as telas faziam antes da
    /// Fase 12 (carregar clientes com pedidos e somar em memória).
    /// </summary>
    private static (int Count, decimal Total) DevedoresEmMemoria(AppDbContext db, int? restrictToUserId = null)
    {
        var balances = db.Customers
            .AsNoTracking()
            .Include(c => c.Orders)
            .ToList()
            .Select(c => c.Orders
                .Where(o => o.Status != "Cancelado" && (restrictToUserId == null || o.UserId == restrictToUserId))
                .ToList())
            .Select(orders => orders.Sum(o => o.TotalAmount) - orders.Sum(o => o.AmountPaid))
            .Where(balance => balance > 0)
            .ToList();

        return (balances.Count, balances.Sum());
    }

    private static DashboardController DashboardFor(AppDbContext db, string role, int userId)
    {
        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                new Claim(ClaimTypes.Name, "tester"),
                new Claim(ClaimTypes.Role, role)
            ], "Teste"))
        };

        return new DashboardController(db, new HttpUserContext(
            new HttpContextAccessor { HttpContext = httpContext }))
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            Url = Mock.Of<IUrlHelper>()
        };
    }

    /// <summary>Cria cliente com pedidos conhecidos e devolve os ids.</summary>
    private static async Task<(int CustomerId, List<int> OrderIds)> SeedClienteComPedidosAsync(
        AppDbContext db, string nome, int adminId, int vendedorId,
        params (decimal Total, decimal Pago, string Status, bool DoVendedor)[] pedidos)
    {
        var customer = new Customer { Name = nome, Phone = "(11) 90000-0000" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var ids = new List<int>();
        var offset = 0;

        foreach (var pedido in pedidos)
        {
            var order = new Order
            {
                OrderNumber = $"PED-{Guid.NewGuid().ToString("N")[..12].ToUpperInvariant()}",
                CustomerId = customer.Id,
                UserId = pedido.DoVendedor ? vendedorId : adminId,
                OrderDate = DateTime.UtcNow.AddDays(-offset++),
                Status = pedido.Status,
                TotalAmount = pedido.Total,
                AmountPaid = pedido.Pago
            };
            db.Orders.Add(order);
            ids.Add(order.Id);
        }

        await db.SaveChangesAsync();
        return (customer.Id, ids);
    }

    [Fact]
    public async Task Devedores_AgregamNoBancoOsMesmosNumerosDoCalculoEmMemoria()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var adminId = await db.Users.Where(u => u.Username == GestProWebAppFactory.AdminUser).Select(u => u.Id).FirstAsync();
        var vendedorId = await db.Users.Where(u => u.Username == GestProWebAppFactory.VendedorUser).Select(u => u.Id).FirstAsync();

        // Cliente com um pedido quitado e um parcialmente pago: só o parcial entra
        // no saldo devedor, e o total comprado inclui os dois.
        var (clienteId, _) = await SeedClienteComPedidosAsync(
            db, $"Devedor Teste {Guid.NewGuid():N}", adminId, vendedorId,
            (1000m, 1000m, "Entregue", false),
            (500m, 200m, "Pendente", false));

        // Cliente cujo único pedido está cancelado: não pode aparecer.
        var (canceladoId, _) = await SeedClienteComPedidosAsync(
            db, $"Cancelado Teste {Guid.NewGuid():N}", adminId, vendedorId,
            (800m, 0m, "Cancelado", false));

        // Cliente quitado: não é devedor.
        var (quitadoId, _) = await SeedClienteComPedidosAsync(
            db, $"Quitado Teste {Guid.NewGuid():N}", adminId, vendedorId,
            (250m, 250m, "Entregue", false));

        var devedores = await DebtorQueries.Debtors(db).ToListAsync();

        var meu = Assert.Single(devedores, d => d.CustomerId == clienteId);
        Assert.Equal(1500m, meu.TotalSpent);
        Assert.Equal(1200m, meu.TotalPaid);
        Assert.Equal(300m, meu.BalanceDue);
        Assert.Equal(1, meu.UnpaidOrdersCount);
        Assert.NotNull(meu.OldestUnpaidDate);

        Assert.DoesNotContain(devedores, d => d.CustomerId == canceladoId);
        Assert.DoesNotContain(devedores, d => d.CustomerId == quitadoId);

        // E a agregação no banco bate com o cálculo em memória (referência).
        var (esperadoCount, esperadoTotal) = DevedoresEmMemoria(db);
        Assert.Equal(esperadoCount, devedores.Count);
        Assert.Equal(esperadoTotal, devedores.Sum(d => d.BalanceDue));
    }

    [Fact]
    public async Task Devedores_RestritosAoVendedor_IgnoramPedidosDeTerceiros()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var adminId = await db.Users.Where(u => u.Username == GestProWebAppFactory.AdminUser).Select(u => u.Id).FirstAsync();
        var vendedorId = await db.Users.Where(u => u.Username == GestProWebAppFactory.VendedorUser).Select(u => u.Id).FirstAsync();

        // Pedido do admin em aberto + pedido do vendedor já quitado.
        var (clienteId, _) = await SeedClienteComPedidosAsync(
            db, $"Escopo Teste {Guid.NewGuid():N}", adminId, vendedorId,
            (100m, 0m, "Pendente", false),
            (900m, 900m, "Entregue", true));

        // Visão global: 1000 comprados, 900 pagos => devedor de 100.
        var devedoresGlobais = await DebtorQueries.Debtors(db).ToListAsync();
        var global = Assert.Single(devedoresGlobais, d => d.CustomerId == clienteId);
        Assert.Equal(100m, global.BalanceDue);

        // Vendedor só enxerga o próprio pedido (quitado) => não é devedor para ele.
        var doVendedor = await DebtorQueries.Debtors(db, vendedorId).ToListAsync();
        Assert.DoesNotContain(doVendedor, d => d.CustomerId == clienteId);

        // Admin só vê o pedido em aberto dele => mesmo saldo de 100.
        var devedoresDoAdmin = await DebtorQueries.Debtors(db, adminId).ToListAsync();
        var doAdmin = Assert.Single(devedoresDoAdmin, d => d.CustomerId == clienteId);
        Assert.Equal(100m, doAdmin.BalanceDue);
        Assert.Equal(100m, doAdmin.TotalSpent);
        Assert.Equal(0m, doAdmin.TotalPaid);

        // E confere com a referência em memória para o mesmo escopo.
        var (esperadoCount, esperadoTotal) = DevedoresEmMemoria(db, vendedorId);
        Assert.Equal(esperadoCount, doVendedor.Count);
        Assert.Equal(esperadoTotal, doVendedor.Sum(d => d.BalanceDue));
    }

    [Fact]
    public async Task Dashboard_MostraOsDevedoresAgregadosNoBanco()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var adminId = await db.Users.Where(u => u.Username == GestProWebAppFactory.AdminUser).Select(u => u.Id).FirstAsync();

        await SeedClienteComPedidosAsync(
            db, $"Dashboard Teste {Guid.NewGuid():N}", adminId, adminId,
            (400m, 100m, "Em produção", false));

        var (esperadoCount, esperadoTotal) = DevedoresEmMemoria(db);

        var result = Assert.IsType<ViewResult>(await DashboardFor(db, "Admin", adminId).Index());

        Assert.Equal(esperadoCount, result.ViewData["DebtorsCount"]);
        Assert.Equal(esperadoTotal, result.ViewData["DebtorsTotalAmount"]);
        Assert.True(esperadoCount > 0, "O cenário precisa de pelo menos um devedor.");
    }

    [Fact]
    public async Task Dashboard_ListaDeDevedores_VemDoBancoOrdenadaPorSaldo()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var adminId = await db.Users.Where(u => u.Username == GestProWebAppFactory.AdminUser).Select(u => u.Id).FirstAsync();

        var result = Assert.IsType<ViewResult>(await DashboardFor(db, "Admin", adminId).Index());
        var lista = Assert.IsAssignableFrom<List<DashboardDebtorViewModel>>(result.ViewData["DebtorsList"]);

        Assert.Equal(lista.OrderByDescending(d => d.BalanceDue).Select(d => d.CustomerId).ToList(),
                     lista.Select(d => d.CustomerId).ToList());
        Assert.All(lista, d => Assert.True(d.BalanceDue > 0));
        Assert.All(lista, d => Assert.False(string.IsNullOrWhiteSpace(d.Initials)));
    }

    [Theory]
    [InlineData("/Dashboard")]
    [InlineData("/Financial")]
    [InlineData("/Financial/Debtors")]
    [InlineData("/Orders")]
    [InlineData("/Customers")]
    [InlineData("/Users")]
    public async Task TelasReescritas_RespondemSemErro(string url)
    {
        var client = await _factory.GetAuthenticatedClientAsync(
            GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData(GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword)]
    [InlineData(GestProWebAppFactory.VendedorUser, GestProWebAppFactory.VendedorPassword)]
    public async Task RelatorioDeDevedores_EmPdf_RespondeParaOsDoisPerfis(string usuario, string senha)
    {
        var client = await _factory.GetAuthenticatedClientAsync(usuario, senha);

        var response = await client.GetAsync("/Reports/ExportDebtorsPdf");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.True((await response.Content.ReadAsByteArrayAsync()).Length > 0);
    }

    /// <summary>
    /// A suíte roda em SQLite, mas a produção é PostgreSQL. Uma agregação pode
    /// traduzir em um provedor e não no outro, e isso só apareceria como 500 em
    /// produção — então aqui compilamos a consulta no Npgsql (sem abrir conexão)
    /// e conferimos que ela vira GROUP BY/HAVING de verdade.
    /// </summary>
    [Fact]
    public void Devedores_TraduzemParaSqlNoProvedorDeProducao()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=gestpro;Username=teste;Password=teste")
            .Options;

        using var db = new AppDbContext(options);

        var sql = DebtorQueries.Debtors(db).ToQueryString();

        Assert.Contains("GROUP BY", sql);
        Assert.Contains("HAVING", sql);
        Assert.Contains("ORDER BY", sql);
        Assert.Contains("JOIN", sql);
    }
}
