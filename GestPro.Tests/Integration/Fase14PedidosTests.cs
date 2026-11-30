using System.Net;
using GestPro.Data;
using GestPro.Models;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

/// <summary>
/// Fluxo de pedidos pelo pipeline HTTP: criação, edição, troca de status,
/// exclusão e as regras de acesso por dono.
/// </summary>
/// <remarks>
/// É o núcleo de faturamento do sistema e estava quase todo descoberto. Cada
/// teste usa o seu próprio número de pedido para não depender do que as outras
/// classes deixaram na base compartilhada.
/// </remarks>
[Collection(nameof(IntegrationCollection))]
public class Fase14PedidosTests
{
    private readonly GestProWebAppFactory _factory;

    public Fase14PedidosTests(GestProWebAppFactory factory) => _factory = factory;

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

    private static string NovoNumero() => $"PED-T{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

    private Task<int> PrimeiroClienteAsync()
        => WithDbAsync(db => db.Customers.OrderBy(c => c.Id).Select(c => c.Id).FirstAsync());

    private static Dictionary<string, string> CamposPedido(
        string numero, int clienteId, string status, params (string Descricao, int Quantidade, decimal Preco)[] itens)
    {
        var campos = new Dictionary<string, string>
        {
            ["OrderNumber"] = numero,
            ["CustomerId"] = clienteId.ToString(),
            ["Status"] = status,
            ["OrderDate"] = "2026-03-15",
            ["Observations"] = "Pedido de teste"
        };

        for (var i = 0; i < itens.Length; i++)
        {
            campos[$"Items[{i}].Description"] = itens[i].Descricao;
            campos[$"Items[{i}].Quantity"] = itens[i].Quantidade.ToString();
            campos[$"Items[{i}].UnitPrice"] = itens[i].Preco.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        }

        return campos;
    }

    /// <summary>
    /// Posta um formulário pegando o token antiforgery de uma tela de GET.
    /// </summary>
    /// <remarks>
    /// O token pertence à sessão, não à página, então pode ser lido de qualquer
    /// formulário. Isso importa porque <c>UpdateStatus</c> e <c>Delete</c> só
    /// respondem a POST: pedir o token na própria URL devolvia 405.
    /// </remarks>
    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string caminho, Dictionary<string, string> campos, string? caminhoDoToken = null)
    {
        campos["__RequestVerificationToken"] =
            await client.GetAntiForgeryTokenAsync(caminhoDoToken ?? "/Orders/Create");
        return await client.PostAsync(caminho, new FormUrlEncodedContent(campos));
    }

    private async Task<int> CriarPedidoAsync(HttpClient client, string numero, params (string, int, decimal)[] itens)
    {
        var clienteId = await PrimeiroClienteAsync();
        var resposta = await PostFormAsync(client, "/Orders/Create", CamposPedido(numero, clienteId, "Pendente", itens));

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        return await WithDbAsync(db => db.Orders.Where(o => o.OrderNumber == numero).Select(o => o.Id).FirstAsync());
    }

    /// <summary>
    /// Confere que a requisição foi recusada por falta de permissão.
    /// </summary>
    /// <remarks>
    /// A recusa não chega como 403 puro: com <c>AccessDeniedPath</c> configurado,
    /// o handler de cookie converte o <c>Forbid()</c> em redirecionamento para
    /// /Account/AccessDenied. O que precisa valer é que o vendedor não recebeu o
    /// pedido de outro — e não a forma exata da recusa.
    /// </remarks>
    private static void AssertAcessoNegado(HttpResponseMessage resposta)
    {
        var destino = GestProWebAppFactory.CaminhoDoRedirecionamento(resposta);
        Assert.True(
            resposta.StatusCode == HttpStatusCode.Forbidden || destino == "/Account/AccessDenied",
            $"Esperado acesso negado (403 ou /Account/AccessDenied); veio {(int)resposta.StatusCode} para {destino}.");
    }

    // ---------- criação ----------

    [Fact]
    public async Task Create_PersisteItensECalculaTotal()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var clienteId = await PrimeiroClienteAsync();

        var resposta = await PostFormAsync(client, "/Orders/Create", CamposPedido(
            numero, clienteId, "Em produção",
            ("Consultoria", 2, 100.00m),
            ("Suporte", 1, 50.50m)));

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Contains("/Orders/Details", resposta.Headers.Location!.ToString());

        var pedido = await WithDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync(o => o.OrderNumber == numero));

        Assert.Equal("Em produção", pedido.Status);
        Assert.Equal(clienteId, pedido.CustomerId);
        Assert.Equal(2, pedido.Items.Count);
        Assert.Equal(250.50m, pedido.TotalAmount);
        Assert.Equal(0m, pedido.AmountPaid);
        Assert.Equal(250.50m, pedido.BalanceDue);
    }

    [Fact]
    public async Task Create_SemItem_RecusaENaoGrava()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var clienteId = await PrimeiroClienteAsync();

        var resposta = await PostFormAsync(client, "/Orders/Create", CamposPedido(numero, clienteId, "Pendente"));

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.False(await WithDbAsync(db => db.Orders.AnyAsync(o => o.OrderNumber == numero)));
    }

    [Fact]
    public async Task Create_NumeroJaUsado_SalvaComSufixoEmVezDeFalhar()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();

        await CriarPedidoAsync(client, numero, ("Item A", 1, 10m));

        // Mesmo número de novo: é a colisão que o índice único detecta. O controller
        // tenta o próximo sufixo, em vez de devolver 500.
        await CriarPedidoAsync(client, numero, ("Item B", 1, 20m));

        var numeros = await WithDbAsync(db => db.Orders
            .Where(o => o.OrderNumber.StartsWith(numero))
            .Select(o => o.OrderNumber)
            .OrderBy(n => n)
            .ToListAsync());

        Assert.Equal(new[] { numero, $"{numero}-2" }, numeros);
    }

    // ---------- edição ----------

    [Fact]
    public async Task Edit_ReconciliaItensPreservandoOsIds()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var id = await CriarPedidoAsync(client, numero,
            ("Item 1", 1, 100m), ("Item 2", 1, 200m), ("Item 3", 1, 300m));

        var idsAntes = await WithDbAsync(db => db.OrderItems
            .Where(i => i.OrderId == id).OrderBy(i => i.Id).Select(i => i.Id).ToListAsync());

        var clienteId = await PrimeiroClienteAsync();
        var campos = CamposPedido(numero, clienteId, "Pendente", ("Item 1 alterado", 3, 50m), ("Item 2", 1, 200m));
        campos["Id"] = id.ToString();

        var resposta = await PostFormAsync(client, $"/Orders/Edit/{id}", campos);

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        var itens = await WithDbAsync(db => db.OrderItems
            .Where(i => i.OrderId == id).OrderBy(i => i.Id).ToListAsync());

        // Reconciliação, não remove+recria: os dois primeiros mantêm o Id.
        Assert.Equal(2, itens.Count);
        Assert.Equal(idsAntes[0], itens[0].Id);
        Assert.Equal(idsAntes[1], itens[1].Id);
        Assert.Equal("Item 1 alterado", itens[0].Description);

        var pedido = await WithDbAsync(db => db.Orders.SingleAsync(o => o.Id == id));
        Assert.Equal(350m, pedido.TotalAmount);
    }

    [Fact]
    public async Task Edit_AdicionaItensNovos()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var id = await CriarPedidoAsync(client, numero, ("Único", 1, 100m));

        var clienteId = await PrimeiroClienteAsync();
        var campos = CamposPedido(numero, clienteId, "Pendente",
            ("Único", 1, 100m), ("Novo 1", 2, 25m), ("Novo 2", 1, 10m));
        campos["Id"] = id.ToString();

        await PostFormAsync(client, $"/Orders/Edit/{id}", campos);

        var pedido = await WithDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync(o => o.Id == id));

        Assert.Equal(3, pedido.Items.Count);
        Assert.Equal(160m, pedido.TotalAmount);
    }

    [Fact]
    public async Task Edit_NaoPermiteReduzirTotalAbaixoDosPagamentosRegistrados()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var id = await CriarPedidoAsync(client, numero, ("Item original", 1, 100m));

        await WithDbAsync(async db =>
        {
            db.Orders.Single(o => o.Id == id).AmountPaid = 75m;
            db.Payments.Add(new Payment
            {
                OrderId = id,
                Amount = 75m,
                PaymentMethod = "Pix"
            });
            await db.SaveChangesAsync();
            return 0;
        });

        var clienteId = await PrimeiroClienteAsync();
        var campos = CamposPedido(numero, clienteId, "Pendente", ("Item editado", 1, 50m));
        campos["Id"] = id.ToString();

        var resposta = await PostFormAsync(client, $"/Orders/Edit/{id}", campos);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Contains("não pode ser menor que o valor já pago",
            System.Net.WebUtility.HtmlDecode(await resposta.Content.ReadAsStringAsync()));

        var pedido = await WithDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync(o => o.Id == id));
        Assert.Equal(100m, pedido.TotalAmount);
        Assert.Equal(75m, pedido.AmountPaid);
        Assert.Equal("Item original", pedido.Items.Single().Description);

        var pagamento = await WithDbAsync(db => db.Payments.SingleAsync(p => p.OrderId == id));
        Assert.Equal(75m, pagamento.Amount);
    }

    [Fact]
    public async Task Edit_SemItens_RecusaEMantemOsExistentes()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var id = await CriarPedidoAsync(client, numero, ("Original", 1, 100m));

        var clienteId = await PrimeiroClienteAsync();
        var campos = CamposPedido(numero, clienteId, "Pendente");
        campos["Id"] = id.ToString();

        var resposta = await PostFormAsync(client, $"/Orders/Edit/{id}", campos);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);

        var pedido = await WithDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync(o => o.Id == id));
        Assert.Single(pedido.Items);
        Assert.Equal(100m, pedido.TotalAmount);
    }

    /// <summary>
    /// O id da rota é que manda: um corpo apontando para outro pedido existente
    /// não pode alterar esse outro pedido.
    /// </summary>
    /// <remarks>
    /// Regressão do mesmo bug encontrado no cadastro de clientes: sem
    /// <c>[FromRoute]</c> no id, o campo "Id" do view model sombreava o id da rota
    /// (FormValueProvider antes de RouteValueProvider), o guarda
    /// <c>id != model.Id</c> virava inócuo e um POST em <c>/Orders/Edit/{a}</c>
    /// com <c>Id={b}</c> alterava o pedido <c>b</c> — inclusive os itens e o total.
    /// </remarks>
    [Fact]
    public async Task Edit_IdDoCorpoApontandoParaOutroPedido_NaoAlteraNinguem()
    {
        var client = await AdminAsync();
        var numeroAlvo = NovoNumero();
        var numeroOutro = NovoNumero();
        var alvo = await CriarPedidoAsync(client, numeroAlvo, ("Item alvo", 1, 100m));
        var outro = await CriarPedidoAsync(client, numeroOutro, ("Item outro", 1, 200m));

        var clienteId = await PrimeiroClienteAsync();
        var campos = CamposPedido(numeroAlvo, clienteId, "Pendente", ("Invadido", 5, 999m));
        campos["Id"] = outro.ToString();

        var resposta = await PostFormAsync(client, $"/Orders/Edit/{alvo}", campos);

        Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);

        var pedidoOutro = await WithDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync(o => o.Id == outro));
        Assert.Equal(200m, pedidoOutro.TotalAmount);
        Assert.Equal("Item outro", Assert.Single(pedidoOutro.Items).Description);

        var pedidoAlvo = await WithDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync(o => o.Id == alvo));
        Assert.Equal(100m, pedidoAlvo.TotalAmount);
    }

    // ---------- status ----------

    [Fact]
    public async Task UpdateStatus_Valido_Altera()
    {
        var client = await AdminAsync();
        var id = await CriarPedidoAsync(client, NovoNumero(), ("Item", 1, 10m));

        var resposta = await PostFormAsync(client, "/Orders/UpdateStatus", new Dictionary<string, string>
        {
            ["id"] = id.ToString(),
            ["status"] = "Concluído"
        });

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Equal("Concluído", await WithDbAsync(db => db.Orders.Where(o => o.Id == id).Select(o => o.Status).SingleAsync()));
    }

    [Fact]
    public async Task UpdateStatus_Invalido_RecusaEMantem()
    {
        var client = await AdminAsync();
        var id = await CriarPedidoAsync(client, NovoNumero(), ("Item", 1, 10m));

        var resposta = await PostFormAsync(client, "/Orders/UpdateStatus", new Dictionary<string, string>
        {
            ["id"] = id.ToString(),
            ["status"] = "StatusInventado"
        });

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Equal("Pendente", await WithDbAsync(db => db.Orders.Where(o => o.Id == id).Select(o => o.Status).SingleAsync()));
    }

    // ---------- controle de acesso ----------

    [Fact]
    public async Task Details_PedidoDeOutroVendedor_Negado()
    {
        var admin = await AdminAsync();
        var id = await CriarPedidoAsync(admin, NovoNumero(), ("Item", 1, 10m));

        var vendedor = await VendedorAsync();
        var resposta = await vendedor.GetAsync($"/Orders/Details/{id}");

        AssertAcessoNegado(resposta);
    }

    [Fact]
    public async Task Edit_PedidoDeOutroVendedor_Negado()
    {
        var admin = await AdminAsync();
        var numero = NovoNumero();
        var id = await CriarPedidoAsync(admin, numero, ("Item", 1, 10m));

        var vendedor = await VendedorAsync();
        var clienteId = await PrimeiroClienteAsync();
        var campos = CamposPedido(numero, clienteId, "Pendente", ("Invadido", 1, 1m));
        campos["Id"] = id.ToString();

        var resposta = await PostFormAsync(vendedor, $"/Orders/Edit/{id}", campos);

        AssertAcessoNegado(resposta);

        // E o pedido continua intacto.
        var pedido = await WithDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync(o => o.Id == id));
        Assert.Equal("Item", pedido.Items.Single().Description);
    }

    [Fact]
    public async Task UpdateStatus_PedidoDeOutroVendedor_Negado()
    {
        var admin = await AdminAsync();
        var id = await CriarPedidoAsync(admin, NovoNumero(), ("Item", 1, 10m));

        var vendedor = await VendedorAsync();
        var resposta = await PostFormAsync(vendedor, "/Orders/UpdateStatus", new Dictionary<string, string>
        {
            ["id"] = id.ToString(),
            ["status"] = "Cancelado"
        });

        AssertAcessoNegado(resposta);
        Assert.Equal("Pendente", await WithDbAsync(db => db.Orders.Where(o => o.Id == id).Select(o => o.Status).SingleAsync()));
    }

    // ---------- exclusão ----------

    [Fact]
    public async Task Delete_RemoveItensPagamentosELancamentos()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var id = await CriarPedidoAsync(client, numero, ("Item", 1, 100m));

        await WithDbAsync(async db =>
        {
            db.Payments.Add(new Payment { OrderId = id, Amount = 100m, PaymentMethod = "Pix" });
            db.FinancialTransactions.Add(new FinancialTransaction
            {
                Description = $"Pagamento recebido - {numero} (Pix)",
                Type = "Entrada",
                Category = "Vendas",
                Amount = 100m,
                OrderId = id
            });
            return await db.SaveChangesAsync();
        });

        var resposta = await PostFormAsync(client, "/Orders/Delete", new Dictionary<string, string> { ["id"] = id.ToString() });

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        // Sem os filhos pendurados, a exclusão do pedido violaria a FK.
        Assert.False(await WithDbAsync(db => db.Orders.AnyAsync(o => o.Id == id)));
        Assert.False(await WithDbAsync(db => db.Payments.AnyAsync(p => p.OrderId == id)));
        Assert.False(await WithDbAsync(db => db.FinancialTransactions.AnyAsync(t => t.OrderId == id)));
        Assert.False(await WithDbAsync(db => db.OrderItems.AnyAsync(i => i.OrderId == id)));
    }

    [Fact]
    public async Task Delete_PedidoComNotaFiscal_EhBloqueadoSemExcecao()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var id = await CriarPedidoAsync(client, numero, ("Item", 1, 100m));

        await WithDbAsync(async db =>
        {
            var pedido = await db.Orders.SingleAsync(o => o.Id == id);
            db.NotasFiscais.Add(new NotaFiscal
            {
                Numero = Random.Shared.Next(1, int.MaxValue),
                Serie = "1",
                ClienteId = pedido.CustomerId,
                PedidoId = id,
                ValorTotal = 100m,
                ChaveAcesso = new string('9', 44),
                Status = "Emitida"
            });
            return await db.SaveChangesAsync();
        });

        var resposta = await PostFormAsync(client, "/Orders/Delete", new Dictionary<string, string> { ["id"] = id.ToString() });

        // Redireciona para os detalhes com aviso, em vez de estourar a FK RESTRICT.
        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Contains($"/Orders/Details/{id}", resposta.Headers.Location!.ToString());
        Assert.True(await WithDbAsync(db => db.Orders.AnyAsync(o => o.Id == id)));
    }

    // ---------- listagem ----------

    [Fact]
    public async Task Index_BuscaPorNumeroEStatus()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        await CriarPedidoAsync(client, numero, ("Item", 1, 10m));

        var porNumero = await client.GetStringAsync($"/Orders?search={numero}");
        Assert.Contains(numero, porNumero);

        var porStatus = await client.GetStringAsync($"/Orders?status=StatusInexistente");
        Assert.DoesNotContain(numero, porStatus);
    }

    [Fact]
    public async Task Index_PaginaInvalidaOuAlémDoFim_NaoQuebra()
    {
        var client = await AdminAsync();

        var zero = await client.GetAsync("/Orders?pagina=0");
        var distante = await client.GetAsync("/Orders?pagina=9999");

        Assert.Equal(HttpStatusCode.OK, zero.StatusCode);
        Assert.Equal(HttpStatusCode.OK, distante.StatusCode);
    }

    [Fact]
    public async Task Details_PedidoInexistente_Retorna404()
    {
        var client = await AdminAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Orders/Details/99999999")).StatusCode);
    }

    [Fact]
    public async Task ClientDeslogado_NaoAcessaPedidos()
    {
        using var anonimo = NewClient();
        var resposta = await anonimo.GetAsync("/Orders");

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Contains("/Account/Login", resposta.Headers.Location!.ToString());
    }
}
