using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using GestPro.Data;
using GestPro.Models;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

/// <summary>
/// Dashboard pelo pipeline HTTP: a renderização da tela e o endpoint JSON que o
/// front usa para abrir o detalhe de um pedido.
/// </summary>
/// <remarks>
/// O <c>GetOrderDetailsJson</c> expõe dados de pedido para qualquer sessão
/// autenticada — inclusive nome, telefone e e-mail do cliente. Sem a mesma
/// checagem de dono aplicada em OrdersController, um vendedor leria por JSON o
/// que a tela de detalhes nega. É isso que os testes de acesso fixam.
/// </remarks>
[Collection(nameof(IntegrationCollection))]
public class Fase14DashboardTests
{
    private readonly GestProWebAppFactory _factory;

    public Fase14DashboardTests(GestProWebAppFactory factory) => _factory = factory;

    private Task<HttpClient> AdminAsync()
        => _factory.GetAuthenticatedClientAsync(GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

    private Task<HttpClient> VendedorAsync()
        => _factory.GetAuthenticatedClientAsync(GestProWebAppFactory.VendedorUser, GestProWebAppFactory.VendedorPassword);

    private HttpClient NewClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static string NovoNumero() => $"DASH-T{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

    private async Task<int> CriarPedidoAsync(HttpClient client, string numero, decimal total)
    {
        var clienteId = await WithDbAsync(db => db.Customers.OrderBy(c => c.Id).Select(c => c.Id).FirstAsync());
        var token = await client.GetAntiForgeryTokenAsync("/Orders/Create");

        var resposta = await client.PostAsync("/Orders/Create", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["OrderNumber"] = numero,
            ["CustomerId"] = clienteId.ToString(),
            ["Status"] = "Pendente",
            ["OrderDate"] = "2026-03-15",
            ["Items[0].Description"] = "Item do dashboard",
            ["Items[0].Quantity"] = "2",
            ["Items[0].UnitPrice"] = (total / 2).ToString("0.00", CultureInfo.InvariantCulture),
            ["__RequestVerificationToken"] = token
        }));

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        return await WithDbAsync(db => db.Orders.Where(o => o.OrderNumber == numero).Select(o => o.Id).FirstAsync());
    }

    private static void AssertAcessoNegado(HttpResponseMessage resposta)
    {
        var destino = GestProWebAppFactory.CaminhoDoRedirecionamento(resposta);
        Assert.True(
            resposta.StatusCode == HttpStatusCode.Forbidden || destino == "/Account/AccessDenied",
            $"Esperado acesso negado (403 ou /Account/AccessDenied); veio {(int)resposta.StatusCode} para {destino}.");
    }

    [Fact]
    public async Task Index_RenderizaComOsDadosDeKpi()
    {
        var client = await AdminAsync();

        var html = await client.GetStringAsync("/Dashboard");

        Assert.Contains("Dashboard Gerencial", html);
        Assert.Contains("Total a Receber", html);
        Assert.Contains("Pedidos Abertos", html);
    }

    [Fact]
    public async Task Index_Vendedor_RenderizaSemEstourar()
    {
        var vendedor = await VendedorAsync();

        var resposta = await vendedor.GetAsync("/Dashboard");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
    }

    [Fact]
    public async Task Index_Vendedor_EscopaResumoFinanceiroDevedoresEClientesEAdminContinuaGlobal()
    {
        var seller = await VendedorAsync();
        var admin = await AdminAsync();
        var sellerBaseline = await DashboardFinanceiroAsync(seller);
        var adminBaseline = await DashboardFinanceiroAsync(admin);
        var nomes = await WithDbAsync(async db =>
        {
            var sellerId = await db.Users.Where(u => u.Username == GestProWebAppFactory.VendedorUser).Select(u => u.Id).SingleAsync();
            var adminId = await db.Users.Where(u => u.Username == GestProWebAppFactory.AdminUser).Select(u => u.Id).SingleAsync();
            var suffix = Guid.NewGuid().ToString("N")[..8];
            var sellerCustomer = new Customer { Name = $"ClienteVendedor{suffix}", Phone = "11999991111" };
            var adminCustomer = new Customer { Name = $"ClienteAdmin{suffix}", Phone = "11999992222" };
            db.Customers.AddRange(sellerCustomer, adminCustomer);
            await db.SaveChangesAsync();

            var sellerOrder = new Order
            {
                OrderNumber = $"SELL-{suffix}",
                CustomerId = sellerCustomer.Id,
                UserId = sellerId,
                Status = "Pendente",
                OrderDate = DateTime.UtcNow,
                TotalAmount = 9_876_543.21m
            };
            var adminOrder = new Order
            {
                OrderNumber = $"ADMIN-{suffix}",
                CustomerId = adminCustomer.Id,
                UserId = adminId,
                Status = "Pendente",
                OrderDate = DateTime.UtcNow,
                TotalAmount = 8_765_432.10m
            };
            db.Orders.AddRange(sellerOrder, adminOrder);
            await db.SaveChangesAsync();
            db.FinancialTransactions.AddRange(
                new FinancialTransaction
                {
                    Description = $"Recebimento vendedor {suffix}",
                    Type = "Entrada",
                    Category = "Vendas",
                    Amount = 17.25m,
                    Date = DateTime.UtcNow,
                    OrderId = sellerOrder.Id,
                    CustomerId = sellerCustomer.Id
                },
                new FinancialTransaction
                {
                    Description = $"Recebimento admin {suffix}",
                    Type = "Entrada",
                    Category = "Vendas",
                    Amount = 91.50m,
                    Date = DateTime.UtcNow,
                    OrderId = adminOrder.Id,
                    CustomerId = adminCustomer.Id
                });
            await db.SaveChangesAsync();
            return (Seller: sellerCustomer.Name, Admin: adminCustomer.Name);
        });

        var sellerHtml = await seller.GetStringAsync("/Dashboard");
        var adminHtml = await admin.GetStringAsync("/Dashboard");

        Assert.Contains(nomes.Seller, sellerHtml);
        Assert.DoesNotContain(nomes.Admin, sellerHtml);
        Assert.Contains(nomes.Seller, adminHtml);
        Assert.Contains(nomes.Admin, adminHtml);
        Assert.Equal(17.25m, await DeltaReceitaMesAtualAsync(seller, sellerBaseline));
        Assert.Equal(108.75m, await DeltaReceitaMesAtualAsync(admin, adminBaseline));
        Assert.Contains("href=\"/Dashboard#debtors\"", sellerHtml);
        Assert.Contains("href=\"/Orders\"", sellerHtml);
    }

    [Fact]
    public async Task Dashboard_PagamentoRapido_UsaAddPaymentEAtualizaSaldoDoPedido()
    {
        var client = await AdminAsync();
        var orderId = await CriarPedidoAsync(client, NovoNumero(), 100m);
        var dashboard = await client.GetStringAsync("/Dashboard");

        Assert.Contains("action=\"/Financial/AddPayment\"", dashboard);
        Assert.Contains($"<option value=\"{orderId}\"", dashboard);
        Assert.Contains("name=\"orderId\"", dashboard);
        Assert.Contains("name=\"paymentMethod\"", dashboard);
        Assert.Contains("name=\"__RequestVerificationToken\"", dashboard);

        var token = await client.GetAntiForgeryTokenAsync("/Dashboard");
        var resposta = await client.PostAsync("/Financial/AddPayment", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["orderId"] = orderId.ToString(),
            ["amount"] = "25.00",
            ["paymentMethod"] = "Pix",
            ["notes"] = "Pagamento rápido do dashboard",
            ["__RequestVerificationToken"] = token
        }));

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Equal($"/Orders/Details/{orderId}", GestProWebAppFactory.CaminhoDoRedirecionamento(resposta));
        var detalhes = await client.GetStringAsync(resposta.Headers.Location!.ToString());
        Assert.Contains("Pagamento de R$ 25,00 registrado com sucesso!", detalhes);
        Assert.Equal(25m, await WithDbAsync(db => db.Orders.Where(o => o.Id == orderId).Select(o => o.AmountPaid).SingleAsync()));
    }

    [Fact]
    public async Task GetOrderDetailsJson_DevolveOsDadosDoPedidoComOsItens()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var id = await CriarPedidoAsync(client, numero, 250.50m);

        var resposta = await client.GetAsync($"/Dashboard/GetOrderDetailsJson/{id}");
        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal("application/json", resposta.Content.Headers.ContentType?.MediaType);

        var json = JsonDocument.Parse(await resposta.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(id, json.GetProperty("id").GetInt32());
        Assert.Equal(numero, json.GetProperty("orderNumber").GetString());
        Assert.Equal("Pendente", json.GetProperty("status").GetString());
        Assert.Equal(250.50m, json.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(0m, json.GetProperty("amountPaid").GetDecimal());
        Assert.Equal(250.50m, json.GetProperty("balanceDue").GetDecimal());
        Assert.False(string.IsNullOrWhiteSpace(json.GetProperty("customerName").GetString()));

        var itens = json.GetProperty("items").EnumerateArray().ToList();
        Assert.Single(itens);
        Assert.Equal("Item do dashboard", itens[0].GetProperty("description").GetString());
        Assert.Equal(250.50m, itens[0].GetProperty("totalPrice").GetDecimal());
    }

    [Fact]
    public async Task GetOrderDetailsJson_PedidoComPagamento_RefleteOSaldo()
    {
        var client = await AdminAsync();
        var id = await CriarPedidoAsync(client, NovoNumero(), 100m);

        var token = await client.GetAntiForgeryTokenAsync("/Financial/CreateTransaction");
        await client.PostAsync("/Financial/AddPayment", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["orderId"] = id.ToString(),
            ["amount"] = "30.00",
            ["paymentMethod"] = "Pix",
            ["__RequestVerificationToken"] = token
        }));

        var json = JsonDocument.Parse(await client.GetStringAsync($"/Dashboard/GetOrderDetailsJson/{id}")).RootElement;

        Assert.Equal(30m, json.GetProperty("amountPaid").GetDecimal());
        Assert.Equal(70m, json.GetProperty("balanceDue").GetDecimal());
        Assert.Single(json.GetProperty("payments").EnumerateArray());
    }

    [Fact]
    public async Task GetOrderDetailsJson_PedidoDeOutroVendedor_Negado()
    {
        var admin = await AdminAsync();
        var id = await CriarPedidoAsync(admin, NovoNumero(), 100m);

        var vendedor = await VendedorAsync();
        var resposta = await vendedor.GetAsync($"/Dashboard/GetOrderDetailsJson/{id}");

        AssertAcessoNegado(resposta);
    }

    [Fact]
    public async Task GetOrderDetailsJson_PedidoInexistente_Retorna404()
    {
        var client = await AdminAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Dashboard/GetOrderDetailsJson/99999999")).StatusCode);
    }

    [Fact]
    public async Task ClientDeslogado_NaoAcessaDashboard()
    {
        using var anonimo = NewClient();

        var tela = await anonimo.GetAsync("/Dashboard");
        var json = await anonimo.GetAsync("/Dashboard/GetOrderDetailsJson/1");

        foreach (var resposta in new[] { tela, json })
        {
            Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
            Assert.Contains("/Account/Login", resposta.Headers.Location!.ToString());
        }
    }

    private static async Task<Dictionary<string, decimal>> DashboardFinanceiroAsync(HttpClient client)
        => await LerReceitasAsync(await client.GetStringAsync("/Dashboard"));

    private static async Task<decimal> DeltaReceitaMesAtualAsync(HttpClient client, Dictionary<string, decimal> baseline)
    {
        var current = await DashboardFinanceiroAsync(client);
        var month = DateTime.UtcNow.ToString("MMM", CultureInfo.GetCultureInfo("pt-BR"));
        return current[month] - baseline[month];
    }

    private static Task<Dictionary<string, decimal>> LerReceitasAsync(string html)
    {
        var match = Regex.Match(html, "id=\"fin-data\">(?<json>.*?)</script>", RegexOptions.Singleline);
        Assert.True(match.Success, "O JSON do gráfico financeiro não foi renderizado.");
        using var json = JsonDocument.Parse(match.Groups["json"].Value);
        return Task.FromResult(json.RootElement.EnumerateArray().ToDictionary(
            item => item.GetProperty("Month").GetString()!,
            item => item.GetProperty("Receita").GetDecimal()));
    }
}
