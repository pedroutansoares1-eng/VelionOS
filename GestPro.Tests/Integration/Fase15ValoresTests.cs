using System.Globalization;
using System.Net;
using GestPro.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

/// <summary>
/// Valores em dinheiro que chegam do formulário.
/// </summary>
/// <remarks>
/// O navegador manda o formato dele, não o do servidor: um
/// <c>&lt;input type="number"&gt;</c> sempre envia "10.25" (o ponto é o separador
/// decimal na especificação HTML) e a máscara de moeda normaliza "R$ 1.234,56"
/// para "1234.56" antes do submit.
///
/// Enquanto o app herdava o locale do host, sob pt-BR o ponto era lido como
/// separador de milhar e todo valor digitado era gravado 100x maior: o item de
/// R$ 10,25 virava R$ 1.025,00, o pagamento de R$ 50,00 virava R$ 5.000,00 (com
/// a tela confirmando o valor errado) e o lançamento de R$ 1.025,00 virava
/// R$ 102.500,00. No runner do CI (en-US) e no container sem LANG a leitura
/// acertava — ou seja, o valor gravado dependia da máquina. Estes testes fixam o
/// formato do navegador, que é o contrato real e não muda com o host.
/// </remarks>
[Collection(nameof(IntegrationCollection))]
public class Fase15ValoresTests
{
    private readonly GestProWebAppFactory _factory;

    public Fase15ValoresTests(GestProWebAppFactory factory) => _factory = factory;

    private HttpClient NewClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    private Task<HttpClient> AdminAsync()
        => _factory.GetAuthenticatedClientAsync(GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static string NovoNumero() => $"PED-V{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

    private Task<int> PrimeiroClienteAsync()
        => WithDbAsync(db => db.Customers.OrderBy(c => c.Id).Select(c => c.Id).FirstAsync());

    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string caminho, Dictionary<string, string> campos, string? caminhoDoToken = null)
    {
        campos["__RequestVerificationToken"] =
            await client.GetAntiForgeryTokenAsync(caminhoDoToken ?? "/Orders/Create");
        return await client.PostAsync(caminho, new FormUrlEncodedContent(campos));
    }

    /// <summary>
    /// Cria um pedido com um item e devolve o Id.
    /// </summary>
    /// <remarks>
    /// O preço sai no formato do navegador (<c>ToString("0.00", Invariant)</c>) —
    /// exatamente o que o formulário envia quando o usuário digita "100,00".
    /// </remarks>
    private async Task<int> CriarPedidoAsync(HttpClient client, string numero, decimal preco)
    {
        var clienteId = await PrimeiroClienteAsync();
        var resposta = await PostFormAsync(client, "/Orders/Create", new Dictionary<string, string>
        {
            ["OrderNumber"] = numero,
            ["CustomerId"] = clienteId.ToString(),
            ["OrderDate"] = "2026-03-15",
            ["Status"] = "Pendente",
            ["Items[0].Description"] = "Item de teste",
            ["Items[0].Quantity"] = "1",
            ["Items[0].UnitPrice"] = preco.ToString("0.00", CultureInfo.InvariantCulture)
        });

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        return await WithDbAsync(db => db.Orders.Where(o => o.OrderNumber == numero).Select(o => o.Id).FirstAsync());
    }

    private static decimal ParaDecimal(string texto) => decimal.Parse(texto, CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("10.25", "10.25")]
    [InlineData("1025.00", "1025.00")]
    [InlineData("0.01", "0.01")]
    public async Task CriarPedido_PrecoNoFormatoDoNavegador_GravaOValorDigitado(string enviado, string esperado)
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var clienteId = await PrimeiroClienteAsync();

        var resposta = await PostFormAsync(client, "/Orders/Create", new Dictionary<string, string>
        {
            ["OrderNumber"] = numero,
            ["CustomerId"] = clienteId.ToString(),
            ["OrderDate"] = "2026-03-15",
            ["Status"] = "Pendente",
            ["Items[0].Description"] = "Item formato do navegador",
            ["Items[0].Quantity"] = "1",
            ["Items[0].UnitPrice"] = enviado
        });

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        var (preco, total) = await WithDbAsync(async db =>
        {
            var pedido = await db.Orders.SingleAsync(o => o.OrderNumber == numero);
            var item = await db.OrderItems.SingleAsync(i => i.OrderId == pedido.Id);
            return (item.UnitPrice, pedido.TotalAmount);
        });

        Assert.Equal(ParaDecimal(esperado), preco);
        Assert.Equal(ParaDecimal(esperado), total);
    }

    [Fact]
    public async Task Pagamento_ValorNoFormatoDoNavegador_GravaOValorDigitado()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var pedidoId = await CriarPedidoAsync(client, numero, 100.00m);

        var resposta = await PostFormAsync(client, "/Financial/AddPayment", new Dictionary<string, string>
        {
            ["orderId"] = pedidoId.ToString(),
            ["amount"] = "50.00",
            ["paymentMethod"] = "Pix",
            ["notes"] = string.Empty
        }, $"/Orders/Details/{pedidoId}");

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        var (pago, pagamento, lancamento) = await WithDbAsync(async db =>
        {
            var pedido = await db.Orders.SingleAsync(o => o.Id == pedidoId);
            var pagamento = await db.Payments.SingleAsync(p => p.OrderId == pedidoId);
            var lancamento = await db.FinancialTransactions
                .Where(t => t.OrderId == pedidoId && t.Category == "Vendas")
                .OrderByDescending(t => t.Id)
                .FirstAsync();
            return (pedido.AmountPaid, pagamento.Amount, lancamento.Amount);
        });

        Assert.Equal(50.00m, pagamento);
        Assert.Equal(50.00m, pago);
        Assert.Equal(50.00m, lancamento);
    }

    [Fact]
    public async Task Pagamento_MaiorQueOSaldo_RecusaUsandoOValorDigitado()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var pedidoId = await CriarPedidoAsync(client, numero, 10.00m);

        // 50.00 é 5x o saldo de 10.00 — se o valor fosse lido com o ponto como
        // milhar (5000), a recusa seria por outro motivo e o saldo outro.
        var resposta = await PostFormAsync(client, "/Financial/AddPayment", new Dictionary<string, string>
        {
            ["orderId"] = pedidoId.ToString(),
            ["amount"] = "50.00",
            ["paymentMethod"] = "Pix",
            ["notes"] = string.Empty
        }, $"/Orders/Details/{pedidoId}");

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        var (pago, pagamentos) = await WithDbAsync(async db =>
        {
            var pedido = await db.Orders.SingleAsync(o => o.Id == pedidoId);
            return (pedido.AmountPaid, await db.Payments.CountAsync(p => p.OrderId == pedidoId));
        });

        Assert.Equal(0m, pago);
        Assert.Equal(0, pagamentos);
    }

    [Theory]
    [InlineData("1200.00", "1200.00")]      // formato do navegador
    [InlineData("R$ 1.234,56", "1234.56")]  // texto pt-BR (formulário sem JavaScript)
    [InlineData("10,25", "10.25")]
    public async Task Lancamento_ValorAceito_GravaOValorDigitado(string enviado, string esperado)
    {
        var client = await AdminAsync();
        var descricao = $"Lancamento {Guid.NewGuid().ToString("N")[..8]}";

        var resposta = await PostFormAsync(client, "/Financial/CreateTransaction", new Dictionary<string, string>
        {
            ["Description"] = descricao,
            ["Type"] = "Entrada",
            ["Category"] = "Serviços",
            ["Amount"] = enviado,
            ["Notes"] = string.Empty
        }, "/Financial/CreateTransaction");

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        var gravado = await WithDbAsync(db => db.FinancialTransactions
            .Where(t => t.Description == descricao)
            .Select(t => t.Amount)
            .SingleAsync());

        Assert.Equal(ParaDecimal(esperado), gravado);
    }

    /// <summary>
    /// Texto sem valor não pode virar zero silencioso.
    /// </summary>
    /// <remarks>
    /// "abc" era recusado pelo binder padrão e precisa continuar recusado: um
    /// lançamento de valor ilegível não pode entrar como R$ 0,00.
    /// </remarks>
    [Fact]
    public async Task Lancamento_ValorIlegivel_RecusaSemGravar()
    {
        var client = await AdminAsync();
        var descricao = $"Lancamento {Guid.NewGuid().ToString("N")[..8]}";

        var resposta = await PostFormAsync(client, "/Financial/CreateTransaction", new Dictionary<string, string>
        {
            ["Description"] = descricao,
            ["Type"] = "Entrada",
            ["Category"] = "Serviços",
            ["Amount"] = "abc"
        }, "/Financial/CreateTransaction");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);

        var gravados = await WithDbAsync(db => db.FinancialTransactions.CountAsync(t => t.Description == descricao));
        Assert.Equal(0, gravados);
    }

    /// <summary>
    /// O campo de pagamento é um <c>type="number"</c>: só aceita ponto decimal.
    /// </summary>
    /// <remarks>
    /// A tela mostra o saldo em pt-BR ("R$ 10,25"), mas o atributo do campo
    /// precisa sair no formato do navegador — com "10,25" o navegador descarta o
    /// valor e o campo abre vazio para o usuário.
    /// </remarks>
    [Fact]
    public async Task Detalhes_SaldoEmPtBrNoTextoEMFormatoDoNavegadorNoCampo()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var pedidoId = await CriarPedidoAsync(client, numero, 10.25m);

        var html = await client.GetStringAsync($"/Orders/Details/{pedidoId}");

        Assert.Contains("R$ 10,25", html);
        Assert.Contains("value=\"10.25\"", html);
        Assert.Contains("max=\"10.25\"", html);
        Assert.DoesNotContain("value=\"10,25\"", html);
    }
}
