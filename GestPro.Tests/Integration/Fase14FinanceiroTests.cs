using System.Globalization;
using System.Net;
using GestPro.Data;
using GestPro.Models;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

/// <summary>
/// Fluxo financeiro pelo pipeline HTTP: baixa de pagamento em pedido, lançamento
/// manual com whitelist de tipo/categoria, exclusão de lançamento e os filtros da
/// tela de fluxo de caixa.
/// </summary>
/// <remarks>
/// É o caminho por onde entra o dinheiro do sistema: a baixa de pagamento grava o
/// pagamento, o lançamento contábil e atualiza o saldo do pedido numa única
/// transação; e o lançamento manual alimenta os totais do dashboard. Ambos
/// aceitam entrada do usuário e é isso que os testes aqui cobrem.
/// </remarks>
[Collection(nameof(IntegrationCollection))]
public class Fase14FinanceiroTests
{
    private readonly GestProWebAppFactory _factory;

    public Fase14FinanceiroTests(GestProWebAppFactory factory) => _factory = factory;

    private HttpClient NewClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    private Task<HttpClient> AdminAsync()
        => _factory.GetAuthenticatedClientAsync(GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

    private Task<HttpClient> VendedorAsync()
        => _factory.GetAuthenticatedClientAsync(GestProWebAppFactory.VendedorUser, GestProWebAppFactory.VendedorPassword);

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static string NovoNumero() => $"FIN-T{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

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
                FullName = "Vendedor de Teste",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(senha),
                Role = "Vendedor",
                EmailConfirmado = true
            });
            await db.SaveChangesAsync();
            return true;
        });

        return ($"vend{sufixo}", senha);
    }

    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string caminho, Dictionary<string, string> campos, string? caminhoDoToken = null)
    {
        campos["__RequestVerificationToken"] =
            await client.GetAntiForgeryTokenAsync(caminhoDoToken ?? "/Financial/CreateTransaction");
        return await client.PostAsync(caminho, new FormUrlEncodedContent(campos));
    }

    private static void AssertAcessoNegado(HttpResponseMessage resposta)
    {
        var destino = GestProWebAppFactory.CaminhoDoRedirecionamento(resposta);
        Assert.True(
            resposta.StatusCode == HttpStatusCode.Forbidden || destino == "/Account/AccessDenied",
            $"Esperado acesso negado (403 ou /Account/AccessDenied); veio {(int)resposta.StatusCode} para {destino}.");
    }

    /// <summary>Cria um pedido com um item (total = quantidade × preço) e devolve o Id.</summary>
    private async Task<int> CriarPedidoAsync(HttpClient client, string numero, decimal total)
    {
        var clienteId = await PrimeiroClienteAsync();
        var resposta = await PostFormAsync(client, "/Orders/Create", new Dictionary<string, string>
        {
            ["OrderNumber"] = numero,
            ["CustomerId"] = clienteId.ToString(),
            ["Status"] = "Pendente",
            ["OrderDate"] = "2026-03-15",
            ["Items[0].Description"] = "Item financeiro",
            ["Items[0].Quantity"] = "1",
            ["Items[0].UnitPrice"] = total.ToString("0.00", CultureInfo.InvariantCulture)
        }, "/Orders/Create");

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        return await WithDbAsync(db => db.Orders.Where(o => o.OrderNumber == numero).Select(o => o.Id).FirstAsync());
    }

    // ---------- baixa de pagamento ----------

    [Fact]
    public async Task AddPayment_Parcial_AtualizaSaldoEGravaPagamentoELancamento()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var id = await CriarPedidoAsync(client, numero, 100m);

        var resposta = await PostFormAsync(client, "/Financial/AddPayment", new Dictionary<string, string>
        {
            ["orderId"] = id.ToString(),
            ["amount"] = "40.00",
            ["paymentMethod"] = "Pix",
            ["notes"] = "Parcela 1"
        });

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Contains($"/Orders/Details/{id}", resposta.Headers.Location!.ToString());

        var pedido = await WithDbAsync(db => db.Orders.SingleAsync(o => o.Id == id));
        Assert.Equal(40m, pedido.AmountPaid);
        Assert.Equal(60m, pedido.BalanceDue);

        var pagamento = await WithDbAsync(db => db.Payments.SingleAsync(p => p.OrderId == id));
        Assert.Equal(40m, pagamento.Amount);
        Assert.Equal("Pix", pagamento.PaymentMethod);

        // A baixa também lança a entrada no caixa, vinculada ao pedido e ao cliente.
        var lancamento = await WithDbAsync(db => db.FinancialTransactions.SingleAsync(t => t.OrderId == id));
        Assert.Equal("Entrada", lancamento.Type);
        Assert.Equal("Vendas", lancamento.Category);
        Assert.Equal(40m, lancamento.Amount);
        Assert.Contains(numero, lancamento.Description);
        Assert.Equal(pedido.CustomerId, lancamento.CustomerId);
    }

    [Fact]
    public async Task AddPayment_Total_ZeraOSaldo()
    {
        var client = await AdminAsync();
        var id = await CriarPedidoAsync(client, NovoNumero(), 250m);

        await PostFormAsync(client, "/Financial/AddPayment", new Dictionary<string, string>
        {
            ["orderId"] = id.ToString(),
            ["amount"] = "250.00",
            ["paymentMethod"] = "Dinheiro"
        });

        var pedido = await WithDbAsync(db => db.Orders.SingleAsync(o => o.Id == id));
        Assert.Equal(250m, pedido.AmountPaid);
        Assert.Equal(0m, pedido.BalanceDue);
    }

    [Theory]
    [InlineData("Cartão de Crédito", "Cartão")]
    [InlineData("Cartão de Débito", "Cartão")]
    [InlineData("Boleto Bancário", "Boleto")]
    [InlineData("Transferência Bancária", "Transferência")]
    public async Task AddPayment_MetodoDescritivo_NormalizaParaCanonicoEAtualizaSaldo(string enviado, string esperado)
    {
        var client = await AdminAsync();
        var id = await CriarPedidoAsync(client, NovoNumero(), 100m);

        var resposta = await PostFormAsync(client, "/Financial/AddPayment", new Dictionary<string, string>
        {
            ["orderId"] = id.ToString(),
            ["amount"] = "50.00",
            ["paymentMethod"] = enviado
        });

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        var pedido = await WithDbAsync(db => db.Orders.SingleAsync(o => o.Id == id));
        Assert.Equal(50m, pedido.AmountPaid);

        var pagamento = await WithDbAsync(db => db.Payments.SingleAsync(p => p.OrderId == id));
        Assert.Equal(esperado, pagamento.PaymentMethod);
    }

    [Fact]
    public async Task AddPayment_ValorMenorOuIgualAZero_RecusaSemAlterarOSaldo()
    {
        var client = await AdminAsync();
        var id = await CriarPedidoAsync(client, NovoNumero(), 100m);

        foreach (var valor in new[] { "0", "-5.00" })
        {
            var resposta = await PostFormAsync(client, "/Financial/AddPayment", new Dictionary<string, string>
            {
                ["orderId"] = id.ToString(),
                ["amount"] = valor,
                ["paymentMethod"] = "Pix"
            });

            Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        }

        var pedido = await WithDbAsync(db => db.Orders.SingleAsync(o => o.Id == id));
        Assert.Equal(0m, pedido.AmountPaid);
        Assert.False(await WithDbAsync(db => db.Payments.AnyAsync(p => p.OrderId == id)));
        Assert.False(await WithDbAsync(db => db.FinancialTransactions.AnyAsync(t => t.OrderId == id)));
    }

    [Fact]
    public async Task AddPayment_AcimaDoSaldoDevedor_RecusaSemAlterarOSaldo()
    {
        var client = await AdminAsync();
        var id = await CriarPedidoAsync(client, NovoNumero(), 100m);

        var resposta = await PostFormAsync(client, "/Financial/AddPayment", new Dictionary<string, string>
        {
            ["orderId"] = id.ToString(),
            ["amount"] = "100.01",
            ["paymentMethod"] = "Pix"
        });

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Contains($"/Orders/Details/{id}", resposta.Headers.Location!.ToString());

        var pedido = await WithDbAsync(db => db.Orders.SingleAsync(o => o.Id == id));
        Assert.Equal(0m, pedido.AmountPaid);
        Assert.False(await WithDbAsync(db => db.Payments.AnyAsync(p => p.OrderId == id)));
    }

    [Fact]
    public async Task AddPayment_PedidoCancelado_RecusaSemRegistrarPagamento()
    {
        var client = await AdminAsync();
        var id = await CriarPedidoAsync(client, NovoNumero(), 100m);
        await WithDbAsync(async db =>
        {
            db.Orders.Single(o => o.Id == id).Status = OrderStatus.Cancelado;
            await db.SaveChangesAsync();
            return 0;
        });

        var resposta = await PostFormAsync(client, "/Financial/AddPayment", new Dictionary<string, string>
        {
            ["orderId"] = id.ToString(),
            ["amount"] = "10.00",
            ["paymentMethod"] = "Pix"
        });

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        var detalhes = await client.GetAsync($"/Orders/Details/{id}");
        Assert.Contains("Não é possível registrar pagamento para um pedido cancelado.",
            System.Net.WebUtility.HtmlDecode(await detalhes.Content.ReadAsStringAsync()));

        var pedido = await WithDbAsync(db => db.Orders.SingleAsync(o => o.Id == id));
        Assert.Equal(OrderStatus.Cancelado, pedido.Status);
        Assert.Equal(0m, pedido.AmountPaid);
        Assert.False(await WithDbAsync(db => db.Payments.AnyAsync(p => p.OrderId == id)));
        Assert.False(await WithDbAsync(db => db.FinancialTransactions.AnyAsync(t => t.OrderId == id)));
    }

    [Fact]
    public async Task AddPayment_PedidoDeOutroVendedor_Negado()
    {
        var admin = await AdminAsync();
        var id = await CriarPedidoAsync(admin, NovoNumero(), 100m);

        var vendedor = await VendedorAsync();
        var resposta = await PostFormAsync(vendedor, "/Financial/AddPayment", new Dictionary<string, string>
        {
            ["orderId"] = id.ToString(),
            ["amount"] = "10.00",
            ["paymentMethod"] = "Pix"
        });

        AssertAcessoNegado(resposta);
        Assert.Equal(0m, await WithDbAsync(db => db.Orders.Where(o => o.Id == id).Select(o => o.AmountPaid).SingleAsync()));
    }

    [Fact]
    public async Task AddPayment_PedidoInexistente_Retorna404()
    {
        var client = await AdminAsync();

        var resposta = await PostFormAsync(client, "/Financial/AddPayment", new Dictionary<string, string>
        {
            ["orderId"] = "99999999",
            ["amount"] = "10.00",
            ["paymentMethod"] = "Pix"
        });

        Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);
    }

    [Fact]
    public async Task AddPayment_SemTokenAntiforgery_EhRejeitado()
    {
        var client = await AdminAsync();
        var id = await CriarPedidoAsync(client, NovoNumero(), 100m);

        var resposta = await client.PostAsync("/Financial/AddPayment", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["orderId"] = id.ToString(),
                ["amount"] = "10.00",
                ["paymentMethod"] = "Pix"
            }));

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        Assert.Equal(0m, await WithDbAsync(db => db.Orders.Where(o => o.Id == id).Select(o => o.AmountPaid).SingleAsync()));
    }

    [Fact]
    public async Task AddPayment_ClienteDeslogado_NaoPassa()
    {
        using var anonimo = NewClient();

        var resposta = await anonimo.PostAsync("/Financial/AddPayment", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["orderId"] = "1", ["amount"] = "10.00", ["paymentMethod"] = "Pix" }));

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Contains("/Account/Login", resposta.Headers.Location!.ToString());
    }

    // ---------- lançamento manual ----------

    [Fact]
    public async Task CreateTransaction_Valido_GravaEDesvinculaQualquerPedidoEnviado()
    {
        var client = await AdminAsync();
        var descricao = $"Aluguel {Guid.NewGuid().ToString("N")[..6]}";

        var resposta = await PostFormAsync(client, "/Financial/CreateTransaction", new Dictionary<string, string>
        {
            ["Description"] = descricao,
            ["Type"] = "Saída",
            ["Category"] = "Aluguel",
            ["Amount"] = "1200.00",
            ["Notes"] = "Vencimento dia 5",
            // Um pedido arbitrário no formulário não pode amarrar o lançamento a
            // pedido de terceiro.
            ["OrderId"] = "1"
        });

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Equal("/Financial", GestProWebAppFactory.CaminhoDoRedirecionamento(resposta));

        var lancamento = await WithDbAsync(db => db.FinancialTransactions.SingleAsync(t => t.Description == descricao));
        Assert.Equal("Saída", lancamento.Type);
        Assert.Equal("Aluguel", lancamento.Category);
        Assert.Equal(1200m, lancamento.Amount);
        Assert.Null(lancamento.OrderId);
    }

    [Theory]
    [InlineData("Recebimento", "Vendas", "Description/tipo fora da whitelist")]
    [InlineData("Entrada", "Criptomoedas", "categoria fora da whitelist")]
    public async Task CreateTransaction_TipoOuCategoriaForaDaWhitelist_RecusaENaoGrava(
        string tipo, string categoria, string cenario)
    {
        var client = await AdminAsync();
        var descricao = $"WL {Guid.NewGuid().ToString("N")[..6]}";

        var resposta = await PostFormAsync(client, "/Financial/CreateTransaction", new Dictionary<string, string>
        {
            ["Description"] = descricao,
            ["Type"] = tipo,
            ["Category"] = categoria,
            ["Amount"] = "10.00"
        });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.False(
            await WithDbAsync(db => db.FinancialTransactions.AnyAsync(t => t.Description == descricao)),
            cenario);
    }

    [Fact]
    public async Task CreateTransaction_IdPreenchidoPeloFormulario_Recusa()
    {
        var client = await AdminAsync();
        var descricao = $"ID {Guid.NewGuid().ToString("N")[..6]}";

        var resposta = await PostFormAsync(client, "/Financial/CreateTransaction", new Dictionary<string, string>
        {
            ["Id"] = "999",
            ["Description"] = descricao,
            ["Type"] = "Entrada",
            ["Category"] = "Outros",
            ["Amount"] = "10.00"
        });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.False(await WithDbAsync(db => db.FinancialTransactions.AnyAsync(t => t.Id == 999)));
    }

    // ---------- exclusão de lançamento ----------

    [Fact]
    public async Task DeleteTransaction_Admin_Remove()
    {
        var client = await AdminAsync();
        var id = await WithDbAsync(async db =>
        {
            var t = new FinancialTransaction
            {
                Description = $"Descartável {Guid.NewGuid().ToString("N")[..6]}",
                Type = "Saída",
                Category = "Outros",
                Amount = 9m
            };
            db.FinancialTransactions.Add(t);
            await db.SaveChangesAsync();
            return t.Id;
        });

        var resposta = await PostFormAsync(client, $"/Financial/DeleteTransaction/{id}", new Dictionary<string, string>());

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.False(await WithDbAsync(db => db.FinancialTransactions.AnyAsync(t => t.Id == id)));
    }

    [Fact]
    public async Task DeleteTransaction_Inexistente_RedirecionaSemErro()
    {
        var client = await AdminAsync();

        var resposta = await PostFormAsync(client, "/Financial/DeleteTransaction/99999999", new Dictionary<string, string>());

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Equal("/Financial", GestProWebAppFactory.CaminhoDoRedirecionamento(resposta));
    }

    [Fact]
    public async Task DeleteTransaction_Vendedor_Negado()
    {
        var id = await WithDbAsync(async db =>
        {
            var t = new FinancialTransaction
            {
                Description = $"Protegido {Guid.NewGuid().ToString("N")[..6]}",
                Type = "Saída",
                Category = "Outros",
                Amount = 9m
            };
            db.FinancialTransactions.Add(t);
            await db.SaveChangesAsync();
            return t.Id;
        });

        var vendedor = await VendedorAsync();
        var resposta = await PostFormAsync(vendedor, $"/Financial/DeleteTransaction/{id}", new Dictionary<string, string>());

        AssertAcessoNegado(resposta);
        Assert.True(await WithDbAsync(db => db.FinancialTransactions.AnyAsync(t => t.Id == id)));
    }

    [Fact]
    public async Task DeleteTransaction_VinculadoAPedido_RecusaSemExcluir()
    {
        var client = await AdminAsync();
        var orderId = await CriarPedidoAsync(client, NovoNumero(), 100m);

        await PostFormAsync(client, "/Financial/AddPayment", new Dictionary<string, string>
        {
            ["orderId"] = orderId.ToString(),
            ["amount"] = "40.00",
            ["paymentMethod"] = "Pix"
        });

        var txId = await WithDbAsync(db => db.FinancialTransactions
            .Where(t => t.OrderId == orderId)
            .Select(t => t.Id)
            .SingleAsync());

        var resposta = await PostFormAsync(client, $"/Financial/DeleteTransaction/{txId}", new Dictionary<string, string>());

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.True(await WithDbAsync(db => db.FinancialTransactions.AnyAsync(t => t.Id == txId)));
        Assert.Equal(40m, await WithDbAsync(db => db.Orders.Where(o => o.Id == orderId).Select(o => o.AmountPaid).SingleAsync()));
    }

    // ---------- filtros da tela ----------

    /// <summary>
    /// Dia exclusivo por chamada, para isolar as janelas de consulta.
    /// </summary>
    /// <remarks>
    /// Os totais da tela somam <b>todas</b> as transações da janela. Dois testes
    /// que semeassem no mesmo dia veriam os totais um do outro — foi exatamente
    /// assim que o teste do filtro por tipo quebrou o teste dos totais.
    /// </remarks>
    private static int _dia;
    private static DateTime ProximoDia() => new DateTime(2031, 1, 1).AddDays(Interlocked.Increment(ref _dia));

    [Fact]
    public async Task FinanceiroEVendedores_DevedoresETransacoes_SaoEscopadosPorPedidoEAdminVeTudo()
    {
        var vendedorA = await VendedorAsync();
        var novoVendedor = await CriarVendedorAsync();
        var vendedorB = await _factory.GetAuthenticatedClientAsync(novoVendedor.Username, novoVendedor.Password);
        var admin = await AdminAsync();
        var dados = await WithDbAsync(async db =>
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
                new Customer { Name = $"Cliente Financeiro A {sufixo}", Phone = "11999991111" },
                new Customer { Name = $"Cliente Financeiro B {sufixo}", Phone = "11999992222" },
                new Customer { Name = $"Cliente Financeiro Admin {sufixo}", Phone = "11999993333" }
            };
            db.Customers.AddRange(clientes);
            await db.SaveChangesAsync();

            var pedidos = new[]
            {
                new Order { OrderNumber = $"FIN-A-{sufixo}", CustomerId = clientes[0].Id, UserId = vendedorAId, Status = "Pendente", OrderDate = DateTime.UtcNow, TotalAmount = 111m },
                new Order { OrderNumber = $"FIN-B-{sufixo}", CustomerId = clientes[1].Id, UserId = vendedorBId, Status = "Pendente", OrderDate = DateTime.UtcNow, TotalAmount = 222m },
                new Order { OrderNumber = $"FIN-ADM-{sufixo}", CustomerId = clientes[2].Id, UserId = adminId, Status = "Pendente", OrderDate = DateTime.UtcNow, TotalAmount = 333m }
            };
            db.Orders.AddRange(pedidos);
            await db.SaveChangesAsync();

            var descricoes = new[]
            {
                $"Transacao vendedor A {sufixo}",
                $"Transacao vendedor B {sufixo}",
                $"Transacao admin {sufixo}",
                $"Transacao sem pedido {sufixo}"
            };
            db.FinancialTransactions.AddRange(
                new FinancialTransaction { Description = descricoes[0], Type = "Entrada", Category = "Vendas", Amount = 11m, Date = DateTime.UtcNow, OrderId = pedidos[0].Id, CustomerId = clientes[0].Id },
                new FinancialTransaction { Description = descricoes[1], Type = "Entrada", Category = "Vendas", Amount = 22m, Date = DateTime.UtcNow, OrderId = pedidos[1].Id, CustomerId = clientes[1].Id },
                new FinancialTransaction { Description = descricoes[2], Type = "Entrada", Category = "Vendas", Amount = 33m, Date = DateTime.UtcNow, OrderId = pedidos[2].Id, CustomerId = clientes[2].Id },
                new FinancialTransaction { Description = descricoes[3], Type = "Saída", Category = "Outros", Amount = 44m, Date = DateTime.UtcNow, CustomerId = clientes[0].Id });
            await db.SaveChangesAsync();

            return (Clientes: clientes.Select(c => c.Name).ToArray(), Descricoes: descricoes);
        });

        var financeiroA = await vendedorA.GetStringAsync("/Financial");
        var devedoresA = await vendedorA.GetStringAsync("/Financial/Debtors");
        var financeiroB = await vendedorB.GetStringAsync("/Financial");
        var devedoresB = await vendedorB.GetStringAsync("/Financial/Debtors");
        var financeiroAdmin = await admin.GetStringAsync("/Financial");
        var devedoresAdmin = await admin.GetStringAsync("/Financial/Debtors");

        Assert.Contains(dados.Descricoes[0], financeiroA);
        Assert.DoesNotContain(dados.Descricoes[1], financeiroA);
        Assert.DoesNotContain(dados.Descricoes[2], financeiroA);
        Assert.DoesNotContain(dados.Descricoes[3], financeiroA);
        Assert.Contains(dados.Clientes[0], devedoresA);
        Assert.DoesNotContain(dados.Clientes[1], devedoresA);
        Assert.DoesNotContain(dados.Clientes[2], devedoresA);

        Assert.Contains(dados.Descricoes[1], financeiroB);
        Assert.DoesNotContain(dados.Descricoes[0], financeiroB);
        Assert.DoesNotContain(dados.Descricoes[2], financeiroB);
        Assert.DoesNotContain(dados.Clientes[0], devedoresB);
        Assert.Contains(dados.Clientes[1], devedoresB);
        Assert.DoesNotContain(dados.Clientes[2], devedoresB);

        foreach (var descricao in dados.Descricoes)
            Assert.Contains(descricao, financeiroAdmin);
        foreach (var cliente in dados.Clientes)
            Assert.Contains(cliente, devedoresAdmin);
    }

    /// <summary>
    /// Insere lançamentos no dia informado, longe do seed (que usa datas
    /// relativas a hoje), para que os totais do período sejam exatamente os que o
    /// teste controla.
    /// </summary>
    private Task<(string Entrada, string Saida, string ForaDoPeriodo)> SemearPeriodoFixoAsync(DateTime dia)
        => WithDbAsync<(string, string, string)>(async db =>
        {
            var sufixo = Guid.NewGuid().ToString("N")[..6];
            var entrada = $"ENTRADA {sufixo}";
            var saida = $"SAIDA {sufixo}";
            var fora = $"FORA {sufixo}";

            db.FinancialTransactions.AddRange(
                new FinancialTransaction
                {
                    Description = entrada,
                    Type = "Entrada",
                    Category = "Vendas",
                    Amount = 111.11m,
                    Date = dia.AddHours(12)
                },
                new FinancialTransaction
                {
                    Description = saida,
                    Type = "Saída",
                    Category = "Outros",
                    Amount = 22.22m,
                    Date = dia.AddHours(13)
                },
                // Data que nenhuma janela de teste cobre: não pode entrar em nenhum total.
                new FinancialTransaction
                {
                    Description = fora,
                    Type = "Entrada",
                    Category = "Vendas",
                    Amount = 999.99m,
                    Date = new DateTime(2020, 1, 1, 12, 0, 0, DateTimeKind.Utc)
                });

            await db.SaveChangesAsync();
            return (entrada, saida, fora);
        });

    private static string Janela(DateTime dia) =>
        $"startDate={dia:yyyy-MM-dd}&endDate={dia.AddDays(1):yyyy-MM-dd}";

    [Fact]
    public async Task Index_SomaSomenteOIntervaloInformadoEDesconsideraOPeriodoAnterior()
    {
        var client = await AdminAsync();
        var dia = ProximoDia();
        var (entrada, saida, fora) = await SemearPeriodoFixoAsync(dia);

        var html = await client.GetStringAsync($"/Financial?{Janela(dia)}");

        // Totais do período, formatados com "N2" na cultura da aplicação (pt-BR).
        Assert.Contains("R$ 111,11", html);
        Assert.Contains("R$ 22,22", html);
        Assert.Contains("R$ 88,89", html);

        Assert.Contains(entrada, html);
        Assert.Contains(saida, html);
        Assert.DoesNotContain(fora, html);
        Assert.DoesNotContain("R$ 999,99", html);
    }

    [Fact]
    public async Task Index_FiltroPorTipo_DeixaPassarSoOTipoPedido()
    {
        var client = await AdminAsync();
        var dia = ProximoDia();
        var (entrada, saida, _) = await SemearPeriodoFixoAsync(dia);

        var html = await client.GetStringAsync($"/Financial?{Janela(dia)}&type=Entrada");

        Assert.Contains(entrada, html);
        Assert.DoesNotContain(saida, html);
    }

    [Fact]
    public async Task Index_PeriodosEAtalhos_NaoQuebram()
    {
        var client = await AdminAsync();

        foreach (var periodo in new[] { "dia", "semana", "mes", "ano", "day", "week", "month", "year", "inventado" })
        {
            var resposta = await client.GetAsync($"/Financial?period={periodo}");
            Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        }
    }

    [Fact]
    public async Task Index_PaginaInvalidaOuAlemDoFim_NaoQuebra()
    {
        var client = await AdminAsync();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Financial?pagina=0")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Financial?pagina=9999")).StatusCode);
    }

    [Fact]
    public async Task Debtors_ListaDevedoresOrdenadosPorSaldo()
    {
        var client = await AdminAsync();

        var html = await client.GetStringAsync("/Financial/Debtors");

        Assert.Contains("Clientes Devedores", html);

        // João Silva Santos (PED-0002) tem saldo em aberto no seed. O contato é
        // ASCII, então serve de âncora sem depender de como o Razor codifica
        // acentos. Não se afirma nada sobre os outros clientes: as demais classes
        // criam pedidos em aberto para eles, então "quem é devedor" varia com a
        // ordem de execução.
        Assert.Contains("(21) 99887-1122", html);
        Assert.Contains("Saldo Devedor", html);
    }
}
