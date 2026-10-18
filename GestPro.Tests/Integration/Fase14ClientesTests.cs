using System.Net;
using System.Text.Json;
using GestPro.Data;
using GestPro.Models;
using GestPro.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

/// <summary>
/// Cadastro de clientes pelo pipeline HTTP: criação com normalização e consulta
/// à Receita, edição com revalidação de duplicidade, exclusão condicionada a
/// histórico e as telas de busca/checagem de disponibilidade.
/// </summary>
/// <remarks>
/// A duplicidade de documento/e-mail é o ponto sensível: o banco garante
/// unicidade sobre as colunas normalizadas (Fase 13) e o controller precisa
/// devolver isso como erro de negócio, não como 500. Aqui a normalização é
/// verificada ponta a ponta — o que entra formatado sai em dígitos/minúsculas.
/// </remarks>
[Collection(nameof(IntegrationCollection))]
public class Fase14ClientesTests
{
    private const string CpfValido = "111.444.777-35";
    private const string CnpjValido = "11.222.333/0001-81";

    private readonly GestProWebAppFactory _factory;

    public Fase14ClientesTests(GestProWebAppFactory factory) => _factory = factory;

    /// <summary>CPF válido e inédito, com máscara.</summary>
    /// <remarks>
    /// Os documentos do seed não servem de referência aqui: o CPF "123.456.789-00"
    /// do cliente semeado é matematicamente inválido (passa só porque o seed
    /// grava direto no banco, sem validação). Um teste com documento fixo também
    /// esbarraria no índice único quando outra classe já usasse o mesmo valor.
    /// </remarks>
    private static string NovoCpfValido()
    {
        var d = new int[11];
        for (var i = 0; i < 9; i++) d[i] = Random.Shared.Next(0, 10);
        if (d.Take(9).Distinct().Count() == 1) d[0] = (d[0] + 1) % 10;

        d[9] = DigitoVerificador(d, 10);
        d[10] = DigitoVerificador(d, 11);

        var digitos = string.Concat(d);
        return $"{digitos[..3]}.{digitos[3..6]}.{digitos[6..9]}-{digitos[9..]}";
    }

    /// <summary>CNPJ válido e inédito, com máscara.</summary>
    private static string NovoCnpjValido()
    {
        var d = new int[14];
        for (var i = 0; i < 8; i++) d[i] = Random.Shared.Next(0, 10);
        d[11] = 1; // filial 0001

        var pesos1 = new[] { 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2 };
        var soma = pesos1.Select((peso, i) => peso * d[i]).Sum();
        d[12] = soma % 11 < 2 ? 0 : 11 - soma % 11;

        var pesos2 = new[] { 6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2 };
        soma = pesos2.Select((peso, i) => peso * d[i]).Sum();
        d[13] = soma % 11 < 2 ? 0 : 11 - soma % 11;

        var digitos = string.Concat(d);
        return $"{digitos[..2]}.{digitos[2..5]}.{digitos[5..8]}/{digitos[8..12]}-{digitos[12..]}";
    }

    /// <summary>Dígito verificador de CPF para a posição <paramref name="posicao"/> (9 ou 10).</summary>
    private static int DigitoVerificador(int[] digitos, int pesoInicial)
    {
        var soma = 0;
        for (var i = 0; i < pesoInicial - 1; i++) soma += digitos[i] * (pesoInicial - i);
        var resto = soma % 11;
        return resto < 2 ? 0 : 11 - resto;
    }

    private static string ApenasDigitos(string documento) => new(documento.Where(char.IsDigit).ToArray());

    private FakeReceitaService Receita => _factory.Services.GetRequiredService<FakeReceitaService>();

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

    /// <summary>
    /// Nome de cliente em Title Case e só com letras.
    /// </summary>
    /// <remarks>
    /// Dois detalhes que já quebraram estes testes: o <c>[PersonName]</c> recusa
    /// dígitos (então o sufixo aleatório não pode ser hexa) e a action normaliza
    /// o nome para Title Case — o valor esperado precisa já estar nesse formato
    /// para a comparação com o que foi gravado bater.
    /// </remarks>
    private static string NovoNome()
    {
        var sufixo = Guid.NewGuid().ToString("N")[..6];
        var letras = new string(sufixo
            .Select(c => char.IsDigit(c) ? (char)('a' + (c - '0')) : c)
            .ToArray());

        return $"Cliente Teste {char.ToUpperInvariant(letras[0])}{letras[1..]}";
    }

    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string caminho, Dictionary<string, string> campos, string? caminhoDoToken = null)
    {
        campos["__RequestVerificationToken"] =
            await client.GetAntiForgeryTokenAsync(caminhoDoToken ?? "/Customers/Create");
        return await client.PostAsync(caminho, new FormUrlEncodedContent(campos));
    }

    private static void AssertAcessoNegado(HttpResponseMessage resposta)
    {
        var destino = GestProWebAppFactory.CaminhoDoRedirecionamento(resposta);
        Assert.True(
            resposta.StatusCode == HttpStatusCode.Forbidden || destino == "/Account/AccessDenied",
            $"Esperado acesso negado (403 ou /Account/AccessDenied); veio {(int)resposta.StatusCode} para {destino}.");
    }

    private static Dictionary<string, string> CamposCliente(
        string nome, string? telefone = "(41) 99999-0000", string? email = null, string? documento = null)
    {
        var campos = new Dictionary<string, string>
        {
            ["Name"] = nome,
            ["Phone"] = telefone ?? "",
            ["Email"] = email ?? "",
            ["CpfCnpj"] = documento ?? "",
            ["Address"] = "Rua de Teste, 100",
            ["Notes"] = "Cliente criado pela suíte"
        };

        return campos;
    }

    /// <summary>Cliente descartável gravado direto no banco, para os testes de edição/exclusão.</summary>
    private Task<int> CriarClienteAsync(string nome, string? documento = null)
        => WithDbAsync(async db =>
        {
            var cliente = new Customer
            {
                Name = nome,
                Phone = "(41) 98888-7777",
                Email = $"{Guid.NewGuid():N}@teste.com",
                CpfCnpj = documento,
                Address = "Rua de Teste, 200"
            };
            db.Customers.Add(cliente);
            await db.SaveChangesAsync();
            return cliente.Id;
        });

    // ---------- criação ----------

    [Fact]
    public async Task Create_NormalizaNomeDocumentoEEmailEPersisteAsChaves()
    {
        var client = await AdminAsync();
        var nome = NovoNome();
        var cpf = NovoCpfValido();

        var resposta = await PostFormAsync(client, "/Customers/Create", CamposCliente(
            nome.ToLowerInvariant(), email: "Novo.Cliente@Exemplo.COM", documento: cpf));

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Equal("/Customers", GestProWebAppFactory.CaminhoDoRedirecionamento(resposta));

        var cliente = await WithDbAsync(db => db.Customers.SingleAsync(c => c.Name == nome));

        // O nome é gravado em Title Case; documento e e-mail viram as chaves de
        // unicidade (só dígitos / minúsculo) usadas pelo índice do banco.
        Assert.Equal(ApenasDigitos(cpf), cliente.CpfCnpj);
        Assert.Equal(ApenasDigitos(cpf), cliente.CpfCnpjNormalized);
        Assert.Equal("novo.cliente@exemplo.com", cliente.EmailNormalized);

        // O documento foi consultado na Receita antes de gravar.
        Assert.Contains($"CPF:{ApenasDigitos(cpf)}", Receita.Consultas);
    }

    [Fact]
    public async Task Create_CnpjValido_Cadastra()
    {
        var client = await AdminAsync();
        var nome = NovoNome();
        var cnpj = NovoCnpjValido();

        var resposta = await PostFormAsync(client, "/Customers/Create", CamposCliente(nome, documento: cnpj));

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Equal(ApenasDigitos(cnpj), await WithDbAsync(db =>
            db.Customers.Where(c => c.Name == nome).Select(c => c.CpfCnpjNormalized).SingleAsync()));
    }

    [Fact]
    public async Task Create_DocumentoJaCadastrado_RecusaENaoGrava()
    {
        var client = await AdminAsync();
        var nome = NovoNome();
        var cpf = NovoCpfValido();
        await CriarClienteAsync(NovoNome(), ApenasDigitos(cpf));

        // Mesmo documento em outra máscara: o que decide é a chave normalizada.
        var resposta = await PostFormAsync(client, "/Customers/Create", CamposCliente(nome, documento: cpf));

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var html = await resposta.Content.ReadAsStringAsync();
        // O Razor codifica acento ("cadastrado" é ASCII, "já está" não), então a
        // âncora é a parte sem acento da mensagem.
        Assert.Contains("cadastrado", html, StringComparison.OrdinalIgnoreCase);
        Assert.False(await WithDbAsync(db => db.Customers.AnyAsync(c => c.Name == nome)));
    }

    [Fact]
    public async Task Create_EmailJaCadastrado_RecusaENaoGrava()
    {
        var client = await AdminAsync();
        var nome = NovoNome();

        var resposta = await PostFormAsync(client, "/Customers/Create", CamposCliente(nome, email: "contato@abc.com"));

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.False(await WithDbAsync(db => db.Customers.AnyAsync(c => c.Name == nome)));
    }

    [Fact]
    public async Task Create_EmailDeDominioDescartavel_Recusa()
    {
        var client = await AdminAsync();
        var nome = NovoNome();

        var resposta = await PostFormAsync(client, "/Customers/Create", CamposCliente(nome, email: "qualquer@mailinator.com"));

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Contains("verifique o dom", await resposta.Content.ReadAsStringAsync());
        Assert.False(await WithDbAsync(db => db.Customers.AnyAsync(c => c.Name == nome)));
    }

    [Fact]
    public async Task Create_DocumentoInvalido_Recusa()
    {
        var client = await AdminAsync();
        var nome = NovoNome();

        var resposta = await PostFormAsync(client, "/Customers/Create", CamposCliente(nome, documento: "111.111.111-11"));

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.False(await WithDbAsync(db => db.Customers.AnyAsync(c => c.Name == nome)));
    }

    [Fact]
    public async Task Create_TelefoneInvalido_Recusa()
    {
        var client = await AdminAsync();
        var nome = NovoNome();

        var resposta = await PostFormAsync(client, "/Customers/Create", CamposCliente(nome, telefone: "123"));

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.False(await WithDbAsync(db => db.Customers.AnyAsync(c => c.Name == nome)));
    }

    /// <summary>
    /// POST sem o campo de nome: o <c>required</c> do HTML não vale para quem
    /// posta fora do browser.
    /// </summary>
    /// <remarks>
    /// Este é um teste de regressão: a normalização do nome rodava antes da
    /// checagem de ModelState e, como o binder converte string vazia em null, a
    /// action estourava NullReferenceException — 500 no lugar do erro de
    /// validação.
    /// </remarks>
    [Fact]
    public async Task Create_SemNome_RecusaComErroDeValidacaoEmVezDe500()
    {
        var client = await AdminAsync();

        var campos = CamposCliente("");
        campos["Email"] = $"sem-nome-{Guid.NewGuid():N}@teste.com";

        var resposta = await PostFormAsync(client, "/Customers/Create", campos);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Contains("obrigat", await resposta.Content.ReadAsStringAsync());

        var emailKey = campos["Email"].ToLowerInvariant();
        Assert.False(await WithDbAsync(db => db.Customers.AnyAsync(c => c.EmailNormalized == emailKey)));
    }

    [Fact]
    public async Task Create_SemTokenAntiforgery_EhRejeitado()
    {
        var client = await AdminAsync();
        var nome = NovoNome();

        var resposta = await client.PostAsync("/Customers/Create", new FormUrlEncodedContent(CamposCliente(nome)));

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        Assert.False(await WithDbAsync(db => db.Customers.AnyAsync(c => c.Name == nome)));
    }

    // ---------- edição ----------

    [Fact]
    public async Task Edit_Admin_AtualizaOsCamposEditaveis()
    {
        var client = await AdminAsync();
        var nome = NovoNome();
        var id = await CriarClienteAsync(nome);

        var campos = CamposCliente($"{nome} Editado", telefone: "(51) 91234-5678", email: "editado@exemplo.com");
        campos["Id"] = id.ToString();

        var resposta = await PostFormAsync(client, $"/Customers/Edit/{id}", campos, "/Customers/Create");

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        var cliente = await WithDbAsync(db => db.Customers.SingleAsync(c => c.Id == id));
        Assert.Equal($"{nome} Editado", cliente.Name);
        Assert.Equal("(51) 91234-5678", cliente.Phone);
        Assert.Equal("editado@exemplo.com", cliente.Email);
        Assert.Equal("editado@exemplo.com", cliente.EmailNormalized);
    }

    [Fact]
    public async Task Edit_SemNome_RecusaComErroDeValidacaoEmVezDe500()
    {
        var client = await AdminAsync();
        var nome = NovoNome();
        var id = await CriarClienteAsync(nome);

        var campos = CamposCliente("");
        campos["Id"] = id.ToString();

        var resposta = await PostFormAsync(client, $"/Customers/Edit/{id}", campos, "/Customers/Create");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Contains("obrigat", await resposta.Content.ReadAsStringAsync());

        // E o nome já gravado continua intacto.
        Assert.Equal(nome, await WithDbAsync(db => db.Customers.Where(c => c.Id == id).Select(c => c.Name).SingleAsync()));
    }

    [Fact]
    public async Task Edit_IdDoCorpoDiferenteDaRota_Retorna404()
    {
        var client = await AdminAsync();
        var nome = NovoNome();
        var id = await CriarClienteAsync(nome);

        var campos = CamposCliente($"{nome} Outro", documento: CpfValido);
        campos["Id"] = (id + 1000).ToString();

        var resposta = await PostFormAsync(client, $"/Customers/Edit/{id}", campos, "/Customers/Create");

        Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);
        Assert.Equal(nome, await WithDbAsync(db => db.Customers.Where(c => c.Id == id).Select(c => c.Name).SingleAsync()));
    }

    /// <summary>
    /// O id da rota é que manda: um corpo apontando para outro cliente existente
    /// não pode alterar esse outro cliente.
    /// </summary>
    /// <remarks>
    /// Regressão de um bug real. Sem <c>[FromRoute]</c> no id, o campo "Id" do
    /// formulário sombreava o valor da rota — o FormValueProvider vem antes do
    /// RouteValueProvider — então o guarda <c>id != customer.Id</c> comparava o
    /// valor do corpo com ele mesmo e sempre passava. O efeito era
    /// <c>POST /Customers/Edit/{a}</c> com <c>Id={b}</c> renomear o cliente
    /// <c>b</c> e devolver sucesso, ignorando a URL.
    /// </remarks>
    [Fact]
    public async Task Edit_IdDoCorpoApontandoParaOutroCliente_NaoAlteraNinguem()
    {
        var client = await AdminAsync();
        var alvo = await CriarClienteAsync(NovoNome());
        var outro = await CriarClienteAsync(NovoNome());
        var nomeDoAlvo = await WithDbAsync(db => db.Customers.Where(c => c.Id == alvo).Select(c => c.Name).SingleAsync());
        var nomeDoOutro = await WithDbAsync(db => db.Customers.Where(c => c.Id == outro).Select(c => c.Name).SingleAsync());

        var campos = CamposCliente("Renomeado Pelo Corpo", documento: NovoCpfValido());
        campos["Id"] = outro.ToString();

        var resposta = await PostFormAsync(client, $"/Customers/Edit/{alvo}", campos, "/Customers/Create");

        Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);
        Assert.Equal(nomeDoAlvo, await WithDbAsync(db => db.Customers.Where(c => c.Id == alvo).Select(c => c.Name).SingleAsync()));
        Assert.Equal(nomeDoOutro, await WithDbAsync(db => db.Customers.Where(c => c.Id == outro).Select(c => c.Name).SingleAsync()));
    }

    [Fact]
    public async Task Edit_NaoPermiteMassAssignmentDoCreatedAt()
    {
        var client = await AdminAsync();
        var nome = NovoNome();
        var id = await CriarClienteAsync(nome);
        var createdAtOriginal = await WithDbAsync(db => db.Customers.Where(c => c.Id == id).Select(c => c.CreatedAt).SingleAsync());

        var campos = CamposCliente($"{nome} Editado");
        campos["Id"] = id.ToString();
        campos["CreatedAt"] = "1990-01-01";

        await PostFormAsync(client, $"/Customers/Edit/{id}", campos, "/Customers/Create");

        // O mapeamento campo a campo ignora o que o formulário não pode editar.
        Assert.Equal(createdAtOriginal, await WithDbAsync(db => db.Customers.Where(c => c.Id == id).Select(c => c.CreatedAt).SingleAsync()));
    }

    [Fact]
    public async Task Edit_DocumentoDeOutroCliente_Recusa()
    {
        var client = await AdminAsync();
        var nome = NovoNome();
        var id = await CriarClienteAsync(nome);
        var documentoDoOutro = NovoCpfValido();
        await CriarClienteAsync(NovoNome(), ApenasDigitos(documentoDoOutro));

        var campos = CamposCliente(nome, documento: documentoDoOutro);
        campos["Id"] = id.ToString();

        var resposta = await PostFormAsync(client, $"/Customers/Edit/{id}", campos, "/Customers/Create");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Null(await WithDbAsync(db => db.Customers.Where(c => c.Id == id).Select(c => c.CpfCnpjNormalized).SingleAsync()));
    }

    [Fact]
    public async Task Edit_MantendoOProprioDocumento_NaoAcusaDuplicidade()
    {
        var client = await AdminAsync();
        var nome = NovoNome();
        var cpf = NovoCpfValido();
        var id = await CriarClienteAsync(nome, ApenasDigitos(cpf));

        var campos = CamposCliente($"{nome} Editado", documento: cpf);
        campos["Id"] = id.ToString();

        var resposta = await PostFormAsync(client, $"/Customers/Edit/{id}", campos, "/Customers/Create");

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Equal($"{nome} Editado", await WithDbAsync(db => db.Customers.Where(c => c.Id == id).Select(c => c.Name).SingleAsync()));
    }

    [Fact]
    public async Task Edit_Vendedor_Negado()
    {
        var nome = NovoNome();
        var id = await CriarClienteAsync(nome);

        var vendedor = await VendedorAsync();
        var campos = CamposCliente($"{nome} Invadido");
        campos["Id"] = id.ToString();

        var resposta = await PostFormAsync(vendedor, $"/Customers/Edit/{id}", campos, "/Orders/Create");

        AssertAcessoNegado(resposta);
        Assert.Equal(nome, await WithDbAsync(db => db.Customers.Where(c => c.Id == id).Select(c => c.Name).SingleAsync()));
    }

    [Fact]
    public async Task Edit_ClienteInexistente_Retorna404()
    {
        var client = await AdminAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Customers/Edit/99999999")).StatusCode);
    }

    // ---------- exclusão ----------

    [Fact]
    public async Task Delete_ClienteComPedidos_EhBloqueado()
    {
        var client = await AdminAsync();
        var comPedido = await WithDbAsync(db => db.Orders.Select(o => o.CustomerId).FirstAsync());

        var resposta = await PostFormAsync(client, "/Customers/Delete", new Dictionary<string, string>
        {
            ["id"] = comPedido.ToString()
        });

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.True(await WithDbAsync(db => db.Customers.AnyAsync(c => c.Id == comPedido)));
    }

    [Fact]
    public async Task Delete_ClienteSemPedidos_Remove()
    {
        var client = await AdminAsync();
        var id = await CriarClienteAsync(NovoNome());

        var resposta = await PostFormAsync(client, "/Customers/Delete", new Dictionary<string, string>
        {
            ["id"] = id.ToString()
        });

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.False(await WithDbAsync(db => db.Customers.AnyAsync(c => c.Id == id)));
    }

    [Fact]
    public async Task Delete_Inexistente_Retorna404()
    {
        var client = await AdminAsync();

        var resposta = await PostFormAsync(client, "/Customers/Delete", new Dictionary<string, string>
        {
            ["id"] = "99999999"
        });

        Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);
    }

    // ---------- checagem de disponibilidade ----------

    private async Task<JsonElement> JsonAsync(HttpClient client, string url)
    {
        var resposta = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        return JsonDocument.Parse(await resposta.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    [Fact]
    public async Task CheckAvailability_SinalizaDocumentoEEmailJaUsados()
    {
        var client = await AdminAsync();

        var json = await JsonAsync(client, "/Customers/CheckAvailability?cpfCnpj=123.456.789-00&email=contato@abc.com");

        Assert.True(json.GetProperty("documentTaken").GetBoolean());
        Assert.True(json.GetProperty("emailTaken").GetBoolean());
    }

    [Fact]
    public async Task CheckAvailability_AoEditarOProprioCliente_NaoAcusaODocumento()
    {
        var client = await AdminAsync();
        var cpf = NovoCpfValido();
        var id = await CriarClienteAsync(NovoNome(), ApenasDigitos(cpf));

        var json = await JsonAsync(client, $"/Customers/CheckAvailability?cpfCnpj={cpf}&id={id}");

        Assert.False(json.GetProperty("documentTaken").GetBoolean());
    }

    [Fact]
    public async Task CheckAvailability_ValoresNovos_NaoAcusaNada()
    {
        var client = await AdminAsync();

        var json = await JsonAsync(client, "/Customers/CheckAvailability?cpfCnpj=&email=");

        Assert.False(json.GetProperty("documentTaken").GetBoolean());
        Assert.False(json.GetProperty("emailTaken").GetBoolean());
    }

    // ---------- validação de documento (endpoint do formulário) ----------

    [Fact]
    public async Task ValidarDocumento_DistingueCpfCnpjEInvalido()
    {
        var client = await AdminAsync();

        var cpf = await JsonAsync(client, $"/Customers/ValidarDocumento?doc={CpfValido}");
        Assert.Equal("CPF", cpf.GetProperty("tipo").GetString());
        Assert.True(cpf.GetProperty("valido").GetBoolean());

        var cnpj = await JsonAsync(client, $"/Customers/ValidarDocumento?doc={CnpjValido}");
        Assert.Equal("CNPJ", cnpj.GetProperty("tipo").GetString());
        Assert.True(cnpj.GetProperty("valido").GetBoolean());

        var curto = await JsonAsync(client, "/Customers/ValidarDocumento?doc=123");
        Assert.Equal(JsonValueKind.Null, curto.GetProperty("tipo").ValueKind);
        Assert.False(curto.GetProperty("valido").GetBoolean());
    }

    // ---------- listagem ----------

    [Fact]
    public async Task Index_BuscaPorNomeEmailETelefone()
    {
        var client = await AdminAsync();

        Assert.Contains("Empresa ABC Ltda", await client.GetStringAsync("/Customers?search=abc"));
        Assert.Contains("joao.silva@gmail.com", await client.GetStringAsync("/Customers?search=joao.silva"));
        Assert.Contains("98765-4321", await client.GetStringAsync("/Customers?search=98765"));
    }

    [Fact]
    public async Task Index_BuscaSemResultadoEPaginaInvalida_NaoQuebram()
    {
        var client = await AdminAsync();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Customers?search=zzzz-nao-existe")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Customers?pagina=0")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Customers?pagina=9999")).StatusCode);
    }

    // ---------- detalhes ----------

    [Fact]
    public async Task Details_Vendedor_NaoVePedidoDeOutroVendedor()
    {
        var clienteComPedidoDoAdmin = await WithDbAsync(db => db.Orders
            .Where(o => o.OrderNumber == "PED-0001")
            .Select(o => o.CustomerId)
            .FirstAsync());

        var vendedor = await VendedorAsync();
        var html = await vendedor.GetStringAsync($"/Customers/Details/{clienteComPedidoDoAdmin}");

        // O filtro no Include mantém o isolamento por dono também nesta tela.
        Assert.DoesNotContain("PED-0001", html);
    }

    [Fact]
    public async Task Details_ClienteInexistente_Retorna404()
    {
        var client = await AdminAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Customers/Details/99999999")).StatusCode);
    }

    [Fact]
    public async Task ClientDeslogado_NaoAcessaCadastroDeClientes()
    {
        using var anonimo = NewClient();

        var resposta = await anonimo.GetAsync("/Customers");

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Contains("/Account/Login", resposta.Headers.Location!.ToString());
    }
}
