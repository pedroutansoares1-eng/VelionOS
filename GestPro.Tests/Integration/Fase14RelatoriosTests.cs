using System.Globalization;
using System.Net;
using ClosedXML.Excel;
using GestPro.Data;
using GestPro.Models;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

/// <summary>
/// Exportações de relatórios pelo pipeline HTTP: Excel de pedidos e do fluxo de
/// caixa (lidos de volta com o ClosedXML) e PDFs de pedido e de devedores.
/// </summary>
/// <remarks>
/// Os relatórios são o que o usuário entrega para fora do sistema — uma planilha
/// com cabeçalho errado ou um PDF que não abre passam despercebidos em teste
/// unitário. Por isso aqui o arquivo é gerado de verdade e aberto de volta: no
/// Excel as células são conferidas; no PDF, a assinatura do formato.
/// </remarks>
[Collection(nameof(IntegrationCollection))]
public class Fase14RelatoriosTests
{
    private readonly GestProWebAppFactory _factory;

    public Fase14RelatoriosTests(GestProWebAppFactory factory) => _factory = factory;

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

    private static string NovoNumero() => $"REL-T{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

    private Task<int> PrimeiroClienteAsync()
        => WithDbAsync(db => db.Customers.OrderBy(c => c.Id).Select(c => c.Id).FirstAsync());

    private async Task<(string Username, string Password)> CriarVendedorAsync()
    {
        var sufixo = Guid.NewGuid().ToString("N")[..8];
        const string senha = "Venda#Teste2026";
        await WithDbAsync(async db =>
        {
            db.Users.Add(new User
            {
                Username = $"vend{sufixo}",
                Email = $"vend{sufixo}@exemplo.com",
                FullName = "Vendedor de Relatório",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(senha),
                Role = "Vendedor",
                EmailConfirmado = true
            });
            await db.SaveChangesAsync();
            return true;
        });

        return ($"vend{sufixo}", senha);
    }

    private static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string caminho, Dictionary<string, string> campos)
    {
        campos["__RequestVerificationToken"] = await client.GetAntiForgeryTokenAsync("/Orders/Create");
        return await client.PostAsync(caminho, new FormUrlEncodedContent(campos));
    }

    private async Task<int> CriarPedidoAsync(HttpClient client, string numero, decimal total)
    {
        var clienteId = await PrimeiroClienteAsync();
        var resposta = await PostFormAsync(client, "/Orders/Create", new Dictionary<string, string>
        {
            ["OrderNumber"] = numero,
            ["CustomerId"] = clienteId.ToString(),
            ["Status"] = "Pendente",
            ["OrderDate"] = "2026-03-15",
            ["Items[0].Description"] = "Item do relatório",
            ["Items[0].Quantity"] = "1",
            ["Items[0].UnitPrice"] = total.ToString("0.00", CultureInfo.InvariantCulture)
        });

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        return await WithDbAsync(db => db.Orders.Where(o => o.OrderNumber == numero).Select(o => o.Id).FirstAsync());
    }

    private static async Task<IXLWorksheet> LerPlanilhaAsync(HttpResponseMessage resposta)
    {
        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal(
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            resposta.Content.Headers.ContentType?.MediaType);

        var bytes = await resposta.Content.ReadAsByteArrayAsync();
        Assert.NotEmpty(bytes);

        var workbook = new XLWorkbook(new MemoryStream(bytes));
        return workbook.Worksheet(1);
    }

    private static bool PlanilhaContem(IXLWorksheet planilha, string valor)
    {
        var ultimaLinha = planilha.LastRowUsed()?.RowNumber() ?? 1;

        for (var linha = 1; linha <= ultimaLinha; linha++)
        {
            var celulas = planilha.Row(linha).CellsUsed();
            if (celulas.Any(c => c.GetString().Contains(valor, StringComparison.OrdinalIgnoreCase))) return true;
        }

        return false;
    }

    private static async Task AssertEhPdfAsync(HttpResponseMessage resposta)
    {
        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal("application/pdf", resposta.Content.Headers.ContentType?.MediaType);

        var bytes = await resposta.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 500, $"PDF suspeito: {bytes.Length} bytes.");
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
    }

    private static void AssertAcessoNegado(HttpResponseMessage resposta)
    {
        var destino = GestProWebAppFactory.CaminhoDoRedirecionamento(resposta);
        Assert.True(
            resposta.StatusCode == HttpStatusCode.Forbidden || destino == "/Account/AccessDenied",
            $"Esperado acesso negado (403 ou /Account/AccessDenied); veio {(int)resposta.StatusCode} para {destino}.");
    }

    // ---------- Excel de pedidos ----------

    [Fact]
    public async Task ExportOrdersExcel_DevolvePlanilhaComCabecalhoEOsPedidos()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        await CriarPedidoAsync(client, numero, 321.45m);

        var planilha = await LerPlanilhaAsync(await client.GetAsync("/Reports/ExportOrdersExcel"));

        Assert.Equal("Número", planilha.Cell(1, 1).GetString());
        Assert.Equal("Cliente", planilha.Cell(1, 2).GetString());
        Assert.Equal("Saldo Devedor (R$)", planilha.Cell(1, 8).GetString());
        Assert.True(PlanilhaContem(planilha, numero), $"O pedido {numero} não apareceu na planilha.");
    }

    [Fact]
    public async Task ExportOrdersExcel_FiltroSemCorrespondencia_TrazSoOCabecalho()
    {
        var client = await AdminAsync();

        var planilha = await LerPlanilhaAsync(await client.GetAsync("/Reports/ExportOrdersExcel?status=StatusInexistente"));

        Assert.Equal("Número", planilha.Cell(1, 1).GetString());
        Assert.True(planilha.Cell(2, 1).IsEmpty(), "Não deveria haver linha de dados para um status inexistente.");
    }

    [Fact]
    public async Task ExportOrdersExcel_Vendedor_NaoExportaPedidoDeOutroVendedor()
    {
        var vendedor = await VendedorAsync();

        var planilha = await LerPlanilhaAsync(await vendedor.GetAsync("/Reports/ExportOrdersExcel"));

        // PED-0001 é do admin; o vendedor só enxerga os próprios pedidos.
        Assert.False(PlanilhaContem(planilha, "PED-0001"));
        Assert.True(PlanilhaContem(planilha, "PED-0002"));
    }

    // ---------- Excel do fluxo de caixa ----------

    [Fact]
    public async Task ExportFinancialExcel_DevolvePlanilhaComLancamentoEColunas()
    {
        var client = await AdminAsync();
        var descricao = $"Relatório financeiro {Guid.NewGuid().ToString("N")[..6]}";

        var gravacao = await PostFormAsync(client, "/Financial/CreateTransaction", new Dictionary<string, string>
        {
            ["Description"] = descricao,
            ["Type"] = "Saída",
            ["Category"] = "Serviços",
            ["Amount"] = "77.70"
        });
        Assert.Equal(HttpStatusCode.Redirect, gravacao.StatusCode);

        var planilha = await LerPlanilhaAsync(await client.GetAsync("/Reports/ExportFinancialExcel"));

        Assert.Equal("ID", planilha.Cell(1, 1).GetString());
        Assert.Equal("Valor (R$)", planilha.Cell(1, 8).GetString());
        Assert.True(PlanilhaContem(planilha, descricao), "O lançamento criado não apareceu na planilha.");
    }

    [Fact]
    public async Task ExportFinancialExcel_FiltroPorTipo_ExcluiOTipoOposto()
    {
        var client = await AdminAsync();
        var descricao = $"Entrada filtrada {Guid.NewGuid().ToString("N")[..6]}";

        await PostFormAsync(client, "/Financial/CreateTransaction", new Dictionary<string, string>
        {
            ["Description"] = descricao,
            ["Type"] = "Entrada",
            ["Category"] = "Vendas",
            ["Amount"] = "55.00"
        });

        var planilha = await LerPlanilhaAsync(await client.GetAsync("/Reports/ExportFinancialExcel?type=Saída"));

        Assert.False(PlanilhaContem(planilha, descricao), "Uma entrada não pode sair no relatório filtrado por saídas.");
    }

    [Fact]
    public async Task ExportFinancialExcel_VendedoresVeemSomenteTransacoesDosPropriosPedidos_AdminVeTudo()
    {
        var vendedorA = await VendedorAsync();
        var novoVendedor = await CriarVendedorAsync();
        var vendedorB = await _factory.GetAuthenticatedClientAsync(novoVendedor.Username, novoVendedor.Password);
        var admin = await AdminAsync();
        var descricoes = await WithDbAsync(async db =>
        {
            var vendedorAId = await db.Users.Where(u => u.Username == GestProWebAppFactory.VendedorUser)
                .Select(u => u.Id).SingleAsync();
            var vendedorBId = await db.Users.Where(u => u.Username == novoVendedor.Username)
                .Select(u => u.Id).SingleAsync();
            var adminId = await db.Users.Where(u => u.Username == GestProWebAppFactory.AdminUser)
                .Select(u => u.Id).SingleAsync();
            var sufixo = Guid.NewGuid().ToString("N")[..8];
            var clientes = new[]
            {
                new Customer { Name = $"Cliente Relatório A {sufixo}", Phone = "11999991111" },
                new Customer { Name = $"Cliente Relatório B {sufixo}", Phone = "11999992222" },
                new Customer { Name = $"Cliente Relatório Admin {sufixo}", Phone = "11999993333" }
            };
            db.Customers.AddRange(clientes);
            await db.SaveChangesAsync();

            var pedidos = new[]
            {
                new Order { OrderNumber = $"REL-A-{sufixo}", CustomerId = clientes[0].Id, UserId = vendedorAId, Status = "Pendente", OrderDate = DateTime.UtcNow, TotalAmount = 100m },
                new Order { OrderNumber = $"REL-B-{sufixo}", CustomerId = clientes[1].Id, UserId = vendedorBId, Status = "Pendente", OrderDate = DateTime.UtcNow, TotalAmount = 200m },
                new Order { OrderNumber = $"REL-ADM-{sufixo}", CustomerId = clientes[2].Id, UserId = adminId, Status = "Pendente", OrderDate = DateTime.UtcNow, TotalAmount = 300m }
            };
            db.Orders.AddRange(pedidos);
            await db.SaveChangesAsync();

            var transacoes = new[]
            {
                $"Relatorio vendedor A {sufixo}",
                $"Relatorio vendedor B {sufixo}",
                $"Relatorio admin {sufixo}",
                $"Relatorio sem pedido {sufixo}"
            };
            db.FinancialTransactions.AddRange(
                new FinancialTransaction { Description = transacoes[0], Type = "Entrada", Category = "Vendas", Amount = 10m, Date = DateTime.UtcNow, OrderId = pedidos[0].Id, CustomerId = clientes[0].Id },
                new FinancialTransaction { Description = transacoes[1], Type = "Entrada", Category = "Vendas", Amount = 20m, Date = DateTime.UtcNow, OrderId = pedidos[1].Id, CustomerId = clientes[1].Id },
                new FinancialTransaction { Description = transacoes[2], Type = "Entrada", Category = "Vendas", Amount = 30m, Date = DateTime.UtcNow, OrderId = pedidos[2].Id, CustomerId = clientes[2].Id },
                new FinancialTransaction { Description = transacoes[3], Type = "Saída", Category = "Outros", Amount = 40m, Date = DateTime.UtcNow, CustomerId = clientes[0].Id });
            await db.SaveChangesAsync();
            return transacoes;
        });

        var planilhaA = await LerPlanilhaAsync(await vendedorA.GetAsync("/Reports/ExportFinancialExcel"));
        var planilhaB = await LerPlanilhaAsync(await vendedorB.GetAsync("/Reports/ExportFinancialExcel"));
        var planilhaAdmin = await LerPlanilhaAsync(await admin.GetAsync("/Reports/ExportFinancialExcel"));

        Assert.True(PlanilhaContem(planilhaA, descricoes[0]));
        Assert.False(PlanilhaContem(planilhaA, descricoes[1]));
        Assert.False(PlanilhaContem(planilhaA, descricoes[2]));
        Assert.False(PlanilhaContem(planilhaA, descricoes[3]));

        Assert.True(PlanilhaContem(planilhaB, descricoes[1]));
        Assert.False(PlanilhaContem(planilhaB, descricoes[0]));
        Assert.False(PlanilhaContem(planilhaB, descricoes[2]));
        Assert.False(PlanilhaContem(planilhaB, descricoes[3]));

        foreach (var descricao in descricoes)
            Assert.True(PlanilhaContem(planilhaAdmin, descricao));
    }

    // ---------- PDF de pedido ----------

    [Fact]
    public async Task ExportOrderPdf_DevolvePdfValido()
    {
        var client = await AdminAsync();
        var id = await CriarPedidoAsync(client, NovoNumero(), 199.90m);

        await AssertEhPdfAsync(await client.GetAsync($"/Reports/ExportOrderPdf/{id}"));
    }

    [Fact]
    public async Task ExportOrderPdf_PedidoComPagamento_NaoQuebra()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var id = await CriarPedidoAsync(client, numero, 100m);

        await PostFormAsync(client, "/Financial/AddPayment", new Dictionary<string, string>
        {
            ["orderId"] = id.ToString(),
            ["amount"] = "50.00",
            ["paymentMethod"] = "Pix",
            ["notes"] = "Entrada"
        });

        // O bloco de histórico de pagamentos só aparece quando há pagamento.
        await AssertEhPdfAsync(await client.GetAsync($"/Reports/ExportOrderPdf/{id}"));
    }

    [Fact]
    public async Task ExportOrderPdf_PedidoDeOutroVendedor_Negado()
    {
        var admin = await AdminAsync();
        var id = await CriarPedidoAsync(admin, NovoNumero(), 100m);

        var vendedor = await VendedorAsync();
        var resposta = await vendedor.GetAsync($"/Reports/ExportOrderPdf/{id}");

        AssertAcessoNegado(resposta);
    }

    [Fact]
    public async Task ExportOrderPdf_PedidoInexistente_Retorna404()
    {
        var client = await AdminAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Reports/ExportOrderPdf/99999999")).StatusCode);
    }

    // ---------- PDF de devedores ----------

    [Fact]
    public async Task ExportDebtorsPdf_Admin_DevolvePdfValido()
    {
        var client = await AdminAsync();

        await AssertEhPdfAsync(await client.GetAsync("/Reports/ExportDebtorsPdf"));
    }

    [Fact]
    public async Task ExportDebtorsPdf_Vendedor_DevolvePdfValido()
    {
        var vendedor = await VendedorAsync();

        await AssertEhPdfAsync(await vendedor.GetAsync("/Reports/ExportDebtorsPdf"));
    }

    // ---------- acesso ----------

    [Fact]
    public async Task ClientDeslogado_NaoExportaRelatorios()
    {
        using var anonimo = NewClient();

        var excel = await anonimo.GetAsync("/Reports/ExportOrdersExcel");
        var pdf = await anonimo.GetAsync("/Reports/ExportOrderPdf/1");

        foreach (var resposta in new[] { excel, pdf })
        {
            Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
            Assert.Contains("/Account/Login", resposta.Headers.Location!.ToString());
        }
    }
}
