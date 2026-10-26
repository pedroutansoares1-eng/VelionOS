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
/// Defeitos que só aparecem quando o sistema é usado de verdade (ou por quem não
/// tem boa intenção): status de pedido fora da lista, valores que estouram o
/// <c>decimal</c>, falha de SMTP derrubando um cadastro já gravado e erro sem
/// página (404/400 de formulário expirado).
/// </summary>
/// <remarks>
/// Os defeitos foram reproduzidos antes da correção: um POST com
/// <c>Status=cancelado</c> (minúsculo) era aceito e entrava no faturamento, porque
/// a regra compara <c>!= "Cancelado"</c> de forma ordinal; <c>Quantity</c> com
/// <c>int.MaxValue</c> e um preço no teto do <c>decimal</c> estouravam a
/// multiplicação e devolviam 500; um envio de e-mail que falha derrubava o
/// cadastro depois de o usuário já estar no banco; e 404/400 chegavam ao navegador
/// como tela em branco.
/// </remarks>
[Collection(nameof(IntegrationCollection))]
public class Fase19ProducaoTests
{
    private const string SenhaPadrao = "Senha#Forte2026";

    private readonly GestProWebAppFactory _factory;

    public Fase19ProducaoTests(GestProWebAppFactory factory) => _factory = factory;

    private HttpClient NewClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    private Task<HttpClient> AdminAsync()
        => _factory.GetAuthenticatedClientAsync(GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

    private CapturingEmailSender Mail => _factory.Services.GetRequiredService<CapturingEmailSender>();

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
            ["OrderDate"] = "2026-03-15"
        };

        for (var i = 0; i < itens.Length; i++)
        {
            campos[$"Items[{i}].Description"] = itens[i].Descricao;
            campos[$"Items[{i}].Quantity"] = itens[i].Quantidade.ToString();
            campos[$"Items[{i}].UnitPrice"] = itens[i].Preco.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        }

        return campos;
    }

    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string caminho, Dictionary<string, string> campos)
    {
        campos["__RequestVerificationToken"] = await client.GetAntiForgeryTokenAsync("/Orders/Create");
        return await client.PostAsync(caminho, new FormUrlEncodedContent(campos));
    }

    /// <summary>
    /// Corpo da resposta com as entidades HTML decodificadas: o Razor codifica
    /// acentos como <c>&amp;#xE1;</c>, então comparar texto acentuado no HTML cru
    /// falha sem que haja erro de verdade.
    /// </summary>
    private static async Task<string> TextoAsync(HttpResponseMessage resposta) =>
        WebUtility.HtmlDecode(await resposta.Content.ReadAsStringAsync());

    // ---------- leitura de <select> no HTML ----------

    /// <summary>Devolve o conteúdo (as opções) do select com o name indicado.</summary>
    private static string OpcoesDoSelect(string html, string campo)
    {
        var match = Regex.Match(
            html,
            $"<select[^>]*name=\"{Regex.Escape(campo)}\"[^>]*>(?<opcoes>.*?)</select>",
            RegexOptions.Singleline);
        Assert.True(match.Success, $"Select '{campo}' não encontrado na página.");
        return match.Groups["opcoes"].Value;
    }

    /// <summary>Valores das opções, na ordem publicada (decodificados).</summary>
    private static List<string> ValoresDasOpcoes(string opcoes) =>
        Regex.Matches(opcoes, "<option value=\"(?<valor>[^\"]*)\"")
            .Select(m => WebUtility.HtmlDecode(m.Groups["valor"].Value))
            .ToList();

    /// <summary>Valor da opção que a página marca como selecionada.</summary>
    private static string OpcaoSelecionada(string opcoes)
    {
        var match = Regex.Match(opcoes, "<option value=\"(?<valor>[^\"]*)\"[^>]*\\bselected\\b");
        Assert.True(match.Success, "Nenhuma opção do select aparece selecionada.");
        return WebUtility.HtmlDecode(match.Groups["valor"].Value);
    }

    // ---------- status fora da lista ----------

    [Fact]
    public async Task Create_StatusForaDaLista_RecusaENaoGrava()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var clienteId = await PrimeiroClienteAsync();

        // "cancelado" em minúsculo: passa no [Required] e, como a regra de
        // faturamento compara com "Cancelado", o pedido cancelado entrava na
        // receita. Qualquer outro texto ("xyz") também era gravado.
        var resposta = await PostFormAsync(client, "/Orders/Create", CamposPedido(
            numero, clienteId, "cancelado", ("Consultoria", 1, 100m)));

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.False(await WithDbAsync(db => db.Orders.AnyAsync(o => o.OrderNumber == numero)));
    }

    [Fact]
    public async Task Editar_StatusForaDaLista_RecusaEMantemOAnterior()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var clienteId = await PrimeiroClienteAsync();

        await PostFormAsync(client, "/Orders/Create", CamposPedido(numero, clienteId, "Pendente", ("Item", 1, 10m)));
        var id = await WithDbAsync(db => db.Orders.Where(o => o.OrderNumber == numero).Select(o => o.Id).FirstAsync());

        var campos = CamposPedido(numero, clienteId, "cancelado", ("Item", 1, 10m));
        var resposta = await PostFormAsync(client, $"/Orders/Edit/{id}", campos);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal("Pendente", await WithDbAsync(db => db.Orders.Where(o => o.Id == id).Select(o => o.Status).FirstAsync()));
    }

    // ---------- catálogo de status ----------

    public static TheoryData<string> StatusDoCatalogo()
    {
        var dados = new TheoryData<string>();
        foreach (var status in OrderStatus.Todos)
        {
            dados.Add(status);
        }

        return dados;
    }

    [Theory]
    [MemberData(nameof(StatusDoCatalogo))]
    public async Task Create_AceitaCadaStatusDoCatalogo(string status)
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var clienteId = await PrimeiroClienteAsync();

        var resposta = await PostFormAsync(client, "/Orders/Create", CamposPedido(numero, clienteId, status, ("Item", 1, 10m)));

        // Os seis são válidos de propósito: restringir a gravação a cinco impediria
        // salvar a edição de um pedido concluído (era o que acontecia antes).
        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Equal(status, await WithDbAsync(db => db.Orders.Where(o => o.OrderNumber == numero).Select(o => o.Status).FirstAsync()));
    }

    [Fact]
    public async Task FormularioDePedido_PublicaExatamenteOsStatusDoCatalogo()
    {
        var client = await AdminAsync();

        var opcoes = ValoresDasOpcoes(OpcoesDoSelect(await client.GetStringAsync("/Orders/Create"), "Status"));

        Assert.Equal(OrderStatus.Todos, opcoes);
    }

    [Fact]
    public async Task FiltroDePedidos_PublicaExatamenteOsStatusDoCatalogo()
    {
        var client = await AdminAsync();

        var opcoes = ValoresDasOpcoes(OpcoesDoSelect(await client.GetStringAsync("/Orders"), "status"));

        // A primeira opção do filtro é o "todos" (valor vazio).
        Assert.Equal(string.Empty, opcoes[0]);
        Assert.Equal(OrderStatus.Todos, opcoes.Skip(1).ToList());
    }

    [Fact]
    public async Task Editar_PedidoConcluido_MostraOStatusAtualSelecionado()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var clienteId = await PrimeiroClienteAsync();

        await PostFormAsync(client, "/Orders/Create", CamposPedido(numero, clienteId, OrderStatus.Concluido, ("Item", 1, 10m)));
        var id = await WithDbAsync(db => db.Orders.Where(o => o.OrderNumber == numero).Select(o => o.Id).FirstAsync());

        var opcoes = OpcoesDoSelect(await client.GetStringAsync($"/Orders/Edit/{id}"), "Status");

        Assert.Equal(OrderStatus.Concluido, OpcaoSelecionada(opcoes));
    }

    [Fact]
    public async Task Editar_PedidoConcluido_SalvarSemMexerNoStatusMantemOStatus()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var clienteId = await PrimeiroClienteAsync();

        await PostFormAsync(client, "/Orders/Create", CamposPedido(numero, clienteId, OrderStatus.Concluido, ("Item", 1, 10m)));
        var id = await WithDbAsync(db => db.Orders.Where(o => o.OrderNumber == numero).Select(o => o.Id).FirstAsync());

        // O caminho real de quem abre a edição e clica em salvar: o navegador manda
        // de volta o status que a tela mostrou. Antes da correção a tela mostrava
        // "Pendente" (o select não tinha a opção "Concluído") e o salvamento
        // revertia o pedido sem aviso.
        var exibido = OpcaoSelecionada(OpcoesDoSelect(await client.GetStringAsync($"/Orders/Edit/{id}"), "Status"));
        var resposta = await PostFormAsync(client, $"/Orders/Edit/{id}", CamposPedido(numero, clienteId, exibido, ("Item", 1, 10m)));

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Equal(OrderStatus.Concluido, await WithDbAsync(db => db.Orders.Where(o => o.Id == id).Select(o => o.Status).FirstAsync()));
    }

    [Fact]
    public async Task Create_ComErroDeValidacao_MantemOStatusEscolhido()
    {
        var client = await AdminAsync();
        var clienteId = await PrimeiroClienteAsync();

        // Descrição vazia derruba a validação; o status já escolhido não pode voltar
        // para a primeira opção no formulário reexibido.
        var campos = CamposPedido(NovoNumero(), clienteId, OrderStatus.Pronto, (string.Empty, 1, 10m));
        var resposta = await PostFormAsync(client, "/Orders/Create", campos);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var opcoes = OpcoesDoSelect(await resposta.Content.ReadAsStringAsync(), "Status");
        Assert.Equal(OrderStatus.Pronto, OpcaoSelecionada(opcoes));
    }

    [Fact]
    public async Task Painel_PublicaTodosOsStatusNoGrafico()
    {
        var client = await AdminAsync();

        var html = await client.GetStringAsync("/Dashboard");
        // A série agora é publicada em <script type="application/json"> (antes,
        // interpolada numa string JS) — o comportamento é o mesmo, só o
        // transporte no HTML mudou.
        var match = Regex.Match(html, @"id=""orders-data"">\s*(?<json>\[.*?\])\s*</script>", RegexOptions.Singleline);
        Assert.True(match.Success, "Série do gráfico de status não encontrada no painel.");

        using var serie = JsonDocument.Parse(match.Groups["json"].Value);
        var rotulos = serie.RootElement
            .EnumerateArray()
            .Select(item => item.GetProperty("rotulo").GetString() ?? string.Empty)
            .ToList();

        // O gráfico tinha cinco rótulos escritos à mão e "Concluído" não estava
        // entre eles: pedido concluído simplesmente desaparecia do painel.
        Assert.Equal(OrderStatus.Todos, rotulos);
    }

    [Fact]
    public async Task Detalhes_StatusAtualApareceSelecionadoNoFormularioDeTroca()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var clienteId = await PrimeiroClienteAsync();

        await PostFormAsync(client, "/Orders/Create", CamposPedido(numero, clienteId, OrderStatus.Entregue, ("Item", 1, 10m)));
        var id = await WithDbAsync(db => db.Orders.Where(o => o.OrderNumber == numero).Select(o => o.Id).FirstAsync());

        var opcoes = OpcoesDoSelect(await client.GetStringAsync($"/Orders/Details/{id}"), "status");

        Assert.Equal(OrderStatus.Todos, ValoresDasOpcoes(opcoes));
        Assert.Equal(OrderStatus.Entregue, OpcaoSelecionada(opcoes));
    }

    // ---------- valores que estouram o decimal ----------

    [Fact]
    public async Task Create_TotalQueEstouraDecimal_RecusaSemErro500()
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var clienteId = await PrimeiroClienteAsync();

        // int.MaxValue x teto do decimal estourava a multiplicação e o controller
        // devolvia 500. Hoje a recusa acontece na validação de cada item; a soma do
        // total continua com a própria guarda, como segunda linha de defesa.
        var campos = CamposPedido(numero, clienteId, "Pendente");
        campos["Items[0].Description"] = "Item absurdo";
        campos["Items[0].Quantity"] = int.MaxValue.ToString();
        campos["Items[0].UnitPrice"] = decimal.MaxValue.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

        var resposta = await PostFormAsync(client, "/Orders/Create", campos);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Contains("O total do pedido não pode passar de", await TextoAsync(resposta));
        Assert.False(await WithDbAsync(db => db.Orders.AnyAsync(o => o.OrderNumber == numero)));
    }

    [Theory]
    [InlineData("1000001", "10.00", "A quantidade deve estar entre 1 e 1.000.000")]
    [InlineData("1", "10000000000000000.00", "O valor unitário deve estar entre R$ 0,00 e R$ 9.999.999.999.999.999,99")]
    public async Task Create_ItemAcimaDoTeto_RecusaComMensagemEmPortugues(
        string quantidade, string preco, string mensagem)
    {
        var client = await AdminAsync();
        var numero = NovoNumero();
        var clienteId = await PrimeiroClienteAsync();

        var campos = CamposPedido(numero, clienteId, "Pendente");
        campos["Items[0].Description"] = "Item no limite";
        campos["Items[0].Quantity"] = quantidade;
        campos["Items[0].UnitPrice"] = preco;

        var resposta = await PostFormAsync(client, "/Orders/Create", campos);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Contains(mensagem, await TextoAsync(resposta));
        Assert.False(await WithDbAsync(db => db.Orders.AnyAsync(o => o.OrderNumber == numero)));
    }

    // ---------- erro sem página ----------

    [Fact]
    public async Task RotaInexistente_MostraPaginaDeErro404EmPortugues()
    {
        var client = await AdminAsync();

        var resposta = await client.GetAsync("/rota-que-nao-existe");

        Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);
        var html = await TextoAsync(resposta);
        Assert.Contains("Página não encontrada", html);
        Assert.Contains("Página inicial", html);
    }

    [Fact]
    public async Task PedidoInexistente_MostraPaginaDeErro404EmPortugues()
    {
        var client = await AdminAsync();

        // NotFound() de um pedido apagado: o status estava certo, o corpo era vazio.
        var resposta = await client.GetAsync("/Orders/Details/999999");

        Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);
        Assert.Contains("Página não encontrada", await TextoAsync(resposta));
    }

    [Fact]
    public async Task PostSemTokenAntiforgery_MostraPaginaDeSessaoExpirada()
    {
        var client = await AdminAsync();

        // Sessão expirada ou formulário aberto por muito tempo: o antiforgery
        // devolve 400 e, antes, a tela ficava em branco.
        var resposta = await client.PostAsync("/Orders/Create", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["OrderNumber"] = NovoNumero() }));

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        Assert.Contains("Não foi possível concluir a ação", await TextoAsync(resposta));
    }

    // ---------- colisão de numeração de pedido ----------

    [Fact]
    public async Task Create_NumeroColideEmTodasAsTentativas_DevolveErroNaTelaSem500()
    {
        var numero = NovoNumero();
        var clienteId = await PrimeiroClienteAsync();

        // Ocupa o número solicitado e os sufixos "-2".." -5" que o retry usaria:
        // assim as 5 tentativas do loop colidem no índice único, é o único jeito
        // limpo de exercitar o esgotamento por HTTP.
        await WithDbAsync<int>(async db =>
        {
            var adminId = await db.Users
                .Where(u => u.Username == GestProWebAppFactory.AdminUser)
                .Select(u => u.Id).FirstAsync();
            for (var i = 0; i <= 4; i++)
            {
                db.Orders.Add(new Order
                {
                    OrderNumber = i == 0 ? numero : $"{numero}-{i + 1}",
                    CustomerId = clienteId,
                    UserId = adminId,
                    Status = OrderStatus.Pendente,
                    OrderDate = DateTime.UtcNow,
                    TotalAmount = 10m,
                    AmountPaid = 0
                });
            }
            await db.SaveChangesAsync();
            return 0;
        });

        var client = await AdminAsync();
        var resposta = await PostFormAsync(client, "/Orders/Create",
            CamposPedido(numero, clienteId, OrderStatus.Pendente, ("Item", 1, 10m)));

        // Antes da correção a última colisão escapava como exceção (500).
        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Contains("número de pedido único", await TextoAsync(resposta));
    }

    // ---------- e-mail indisponível ----------

    [Fact]
    public async Task Register_SmtpIndisponivel_CadastroConcluiSemErro()
    {
        using var client = NewClient();
        var sufixo = Guid.NewGuid().ToString("N")[..8];
        var email = $"smtp{sufixo}@exemplo.com";

        Mail.FalharNoEnvio = true;
        try
        {
            var token = await client.GetAntiForgeryTokenAsync("/Account/Register");
            var resposta = await client.PostAsync("/Account/Register", new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["FullName"] = "Usuario Sem Email",
                    ["Email"] = email,
                    ["Password"] = SenhaPadrao,
                    ["ConfirmPassword"] = SenhaPadrao,
                    ["__RequestVerificationToken"] = token
                }));

            // O usuário já foi gravado quando o envio acontece: falhar no envio não
            // pode transformar um cadastro feito em página de erro — e o reenvio de
            // confirmação existe justamente para este caso.
            Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
            Assert.True(await WithDbAsync(db => db.Users.AnyAsync(u => u.EmailNormalized == email)));

            // A mensagem não pode prometer um e-mail que não saiu: ela diz o que
            // aconteceu e manda usar o reenvio de confirmação.
            var login = await client.GetAsync(resposta.Headers.Location!);
            Assert.Contains("não pôde ser enviado", await TextoAsync(login));
        }
        finally
        {
            Mail.FalharNoEnvio = false;
        }
    }
}
