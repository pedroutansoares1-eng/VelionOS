using System.Net;
using GestPro.Data;
using GestPro.Services;
using GestPro.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

/// <summary>
/// Fase 16: os dados de demonstração e o formulário de cliente passam a respeitar
/// as regras da própria aplicação.
/// </summary>
/// <remarks>
/// Três camadas discordavam entre si e nada denunciava, porque o seed grava direto
/// no banco (sem passar pelo ModelState) e o formulário corrigia a entrada no
/// cliente:
/// <list type="bullet">
/// <item>o seed guardava documento com dígito verificador inválido e nome com
/// hífen que a regra do próprio campo recusava — os dois só "passavam" por não
/// haver validação no caminho;</item>
/// <item>um script apagava em silêncio tudo que não fosse letra do nome: quem
/// digitava "Empresa 3M Ltda" via o campo virar "Empresa M Ltda" e o cliente era
/// gravado mutilado, sem nenhum aviso;</item>
/// <item>o atributo <c>data-check-document</c> ficava no HTML sem nenhum leitor —
/// o formulário anunciava uma conferência de CPF/CNPJ que nunca acontecia.</item>
/// </list>
/// </remarks>
[Collection(nameof(IntegrationCollection))]
public class Fase16DadosERegrasTests
{
    /// <summary>Clientes de demonstração: os únicos dados de produto do banco de teste.</summary>
    /// <remarks>
    /// Diferente das fixtures que os testes gravam direto no banco, estes vêm do
    /// <c>DbInitializer</c> e representam o que o sistema entrega em produção — por
    /// isso são eles que precisam obedecer às regras dos próprios campos.
    /// </remarks>
    private static readonly string[] EmailsDoSemente =
    {
        "contato@abc.com", "joao.silva@gmail.com", "maria@solucoestech.com.br"
    };

    private readonly GestProWebAppFactory _factory;

    public Fase16DadosERegrasTests(GestProWebAppFactory factory) => _factory = factory;

    private Task<HttpClient> AdminAsync()
        => _factory.GetAuthenticatedClientAsync(GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    // ---------- (b) dados de demonstração ----------

    [Fact]
    public async Task Seed_RespeitaAsRegrasDeNomeEDocumentoDoProprioCadastro()
    {
        // Antes da correção o seed violava as duas: o CPF "123.456.789-00" e os
        // CNPJs "12.345.678/0001-90" e "98.765.432/0001-10" reprovam no dígito
        // verificador, e "Maria Oliveira - Soluções Tech" tem hífen, que a regra
        // antiga do nome (só letras e espaços) recusava. Como o seed grava direto
        // no banco, nem o ModelState nem o endpoint de validação viam a diferença:
        // o sistema abria com clientes que ele próprio não aceitaria cadastrar.
        var clientes = await WithDbAsync(db => db.Customers
            .Where(c => EmailsDoSemente.Contains(c.Email!))
            .Select(c => new { c.Name, c.CpfCnpj })
            .ToListAsync());

        Assert.Equal(EmailsDoSemente.Length, clientes.Count);

        var regraDeNome = new CustomerNameAttribute();
        foreach (var cliente in clientes)
        {
            var digitos = ValidadorDocumento.ApenasDigitos(cliente.CpfCnpj);
            var documentoValido = digitos.Length == 11
                ? ValidadorDocumento.ValidarCpf(cliente.CpfCnpj!)
                : ValidadorDocumento.ValidarCnpj(cliente.CpfCnpj!);

            Assert.True(documentoValido, $"Seed com documento inválido: {cliente.Name} / {cliente.CpfCnpj}");
            Assert.True(regraDeNome.IsValid(cliente.Name), $"Seed com nome recusado pela regra do campo: {cliente.Name}");
        }
    }

    // ---------- (c) o nome do cliente ----------

    [Fact]
    public async Task Create_RazaoSocialComNumero_ChegaAoBancoComoFoiDigitada()
    {
        // "Empresa 3M Ltda" era gravado como "Empresa M Ltda": o script do
        // formulário apagava o dígito e a action ainda reescrevia o resto em Title
        // Case ("3m"). O cliente só descobria o nome errado depois de salvar.
        var client = await AdminAsync();
        var nome = $"Empresa 3M {Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()} Ltda";

        var resposta = await PostFormAsync(client, nome);

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        var gravado = await WithDbAsync(db => db.Customers
            .Where(c => c.Name == nome)
            .Select(c => c.Name)
            .SingleAsync());

        Assert.Equal(nome, gravado);
    }

    [Fact]
    public async Task Create_NomeSemTresLetras_RecusaComErroVisivelEmVezDeMutarOValor()
    {
        // O formulário recortava o que achava que não era nome, então o servidor
        // nunca via "12345" e gravava o resto sem reclamar. Agora quem recusa é o
        // servidor, e a mensagem aparece na tela.
        var client = await AdminAsync();

        var resposta = await PostFormAsync(client, "12345");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);

        var html = await resposta.Content.ReadAsStringAsync();
        Assert.Contains("Informe um nome com pelo menos 3 letras", html);
        Assert.False(await WithDbAsync(db => db.Customers.AnyAsync(c => c.Name == "12345")));
    }

    // ---------- (d) ganchos de JavaScript do formulário ----------

    [Fact]
    public async Task FormularioDeCliente_NaoTemGanchoDeJavaScriptSemConsumidor()
    {
        // "data-check-document" existia no HTML sem leitor: o formulário anunciava
        // uma conferência de CPF/CNPJ que nunca acontecia. O contrato agora é o
        // inverso — o gancho está lá e o site.js o consome —, e o
        // "data-name-field" some junto com o script que mutilava o nome.
        // "data-preview-form" era o último sem leitor na página (removido na fase
        // 17): um atributo que promete um comportamento que ninguém implementou.
        var client = await AdminAsync();

        var html = await client.GetStringAsync("/Customers/Create");

        Assert.Contains("data-check-document", html);
        Assert.DoesNotContain("data-name-field", html);
        Assert.DoesNotContain("data-preview-form", html);
    }

    /// <summary>POST de criação de cliente com o mesmo conjunto de campos do formulário.</summary>
    private static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string nome)
    {
        var campos = new Dictionary<string, string>
        {
            ["Name"] = nome,
            ["Phone"] = "(41) 99999-0000",
            ["Email"] = $"cliente{Guid.NewGuid().ToString("N")[..8]}@exemplo.com",
            ["CpfCnpj"] = "",
            ["Address"] = "Rua de Teste, 100",
            ["Notes"] = "Cliente criado pela suíte",
            ["__RequestVerificationToken"] = await client.GetAntiForgeryTokenAsync("/Customers/Create")
        };

        return await client.PostAsync("/Customers/Create", new FormUrlEncodedContent(campos));
    }
}
