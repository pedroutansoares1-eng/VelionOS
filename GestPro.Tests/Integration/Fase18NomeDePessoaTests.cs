using System.Net;
using GestPro.Data;
using GestPro.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

/// <summary>
/// Fase 18: "Nome Completo" passa a ter regra nos três caminhos que gravam.
/// </summary>
/// <remarks>
/// O campo era o único do cadastro sem regra de conteúdo — a única anotação era
/// <c>[Required]</c> —, então "12345" era aceito como nome de pessoa. Na edição o
/// efeito era pior do que aceitar: o valor adulterado era gravado por cima do nome
/// real do usuário, sem erro e sem aviso. Nome de pessoa é regra diferente da de
/// cliente de propósito: razão social tem número ("Empresa 3M Ltda"), pessoa não.
/// </remarks>
[Collection(nameof(IntegrationCollection))]
public class Fase18NomeDePessoaTests
{
    private const string SenhaPadrao = "Senha#Forte2026";

    private readonly GestProWebAppFactory _factory;

    public Fase18NomeDePessoaTests(GestProWebAppFactory factory) => _factory = factory;

    private Task<HttpClient> AdminAsync()
        => _factory.GetAuthenticatedClientAsync(GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static string NovoUsername() => $"f18{Guid.NewGuid().ToString("N")[..6]}";

    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string caminho, Dictionary<string, string> campos, string? caminhoDoToken = null)
    {
        campos["__RequestVerificationToken"] =
            await client.GetAntiForgeryTokenAsync(caminhoDoToken ?? caminho);
        return await client.PostAsync(caminho, new FormUrlEncodedContent(campos));
    }

    private async Task<int> CriarUsuarioAsync(HttpClient client, string username)
    {
        var resposta = await PostFormAsync(client, "/Users/Create", new Dictionary<string, string>
        {
            ["Username"] = username,
            ["Email"] = $"{username}@gestpro.com",
            ["FullName"] = "Usuario Teste Fase Dezoito",
            ["Role"] = "Vendedor",
            ["Password"] = SenhaPadrao,
            ["ConfirmPassword"] = SenhaPadrao
        });

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        return await WithDbAsync(db => db.Users.Where(u => u.Username == username).Select(u => u.Id).SingleAsync());
    }

    [Fact]
    public async Task CriarUsuario_NomeSemLetras_RecusaComErroVisivelENaoCria()
    {
        var client = await AdminAsync();
        var username = NovoUsername();

        var resposta = await PostFormAsync(client, "/Users/Create", new Dictionary<string, string>
        {
            ["Username"] = username,
            ["Email"] = $"{username}@gestpro.com",
            ["FullName"] = "12345",
            ["Role"] = "Vendedor",
            ["Password"] = SenhaPadrao,
            ["ConfirmPassword"] = SenhaPadrao
        });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);

        // O HtmlEncoder do Razor grava o acento como entidade ("n&#xFA;meros"), então a
        // comparação com a mensagem publicada precisa do texto decodificado.
        var html = WebUtility.HtmlDecode(await resposta.Content.ReadAsStringAsync());
        Assert.Contains(ValidationRules.MensagemNomeDePessoa, html);
        Assert.False(await WithDbAsync(db => db.Users.AnyAsync(u => u.Username == username)));
    }

    [Fact]
    public async Task CriarUsuario_NomeDePessoa_CriaEGuardaAparado()
    {
        // "Ana-Maria D'Ávila" junta as duas coisas que a regra precisa aceitar e que
        // uma regra só de letras recusaria. E o nome é guardado como digitado, só sem
        // os espaços das pontas: este era o único dos três caminhos que gravava o nome
        // cru (registro e edição já aparavam).
        var client = await AdminAsync();
        var username = NovoUsername();

        var resposta = await PostFormAsync(client, "/Users/Create", new Dictionary<string, string>
        {
            ["Username"] = username,
            ["Email"] = $"{username}@gestpro.com",
            ["FullName"] = "  Ana-Maria D'Ávila  ",
            ["Role"] = "Vendedor",
            ["Password"] = SenhaPadrao,
            ["ConfirmPassword"] = SenhaPadrao
        });

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        var gravado = await WithDbAsync(db => db.Users
            .Where(u => u.Username == username)
            .Select(u => u.FullName)
            .SingleAsync());

        Assert.Equal("Ana-Maria D'Ávila", gravado);
    }

    [Fact]
    public async Task EditarUsuario_NomeSemLetras_RecusaEnaoApagaONomeAtual()
    {
        var client = await AdminAsync();
        var username = NovoUsername();
        var id = await CriarUsuarioAsync(client, username);

        var nomeAntes = await WithDbAsync(db => db.Users.Where(u => u.Id == id).Select(u => u.FullName).SingleAsync());

        var resposta = await PostFormAsync(client, $"/Users/Edit/{id}", new Dictionary<string, string>
        {
            ["FullName"] = "12345",
            ["Email"] = $"{username}@gestpro.com",
            ["Role"] = "Vendedor",
            ["newPassword"] = string.Empty
        }, $"/Users/Edit/{id}");

        // O nome de verdade continua lá: antes a edição aceitava "12345" e gravava por
        // cima. Esta é a asserção mais importante da tela — vem primeiro de propósito,
        // para a falha (se voltar) denunciar a troca do nome, e não só o status.
        Assert.Equal(nomeAntes, await WithDbAsync(db => db.Users.Where(u => u.Id == id).Select(u => u.FullName).SingleAsync()));

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var html = WebUtility.HtmlDecode(await resposta.Content.ReadAsStringAsync());
        Assert.Contains(ValidationRules.MensagemNomeDePessoa, html);
    }

    [Fact]
    public async Task EditarUsuario_NomeDePessoa_Grava()
    {
        var client = await AdminAsync();
        var username = NovoUsername();
        var id = await CriarUsuarioAsync(client, username);

        var resposta = await PostFormAsync(client, $"/Users/Edit/{id}", new Dictionary<string, string>
        {
            ["FullName"] = "João Jr.",
            ["Email"] = $"{username}@gestpro.com",
            ["Role"] = "Vendedor",
            ["newPassword"] = string.Empty
        }, $"/Users/Edit/{id}");

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Equal("João Jr.", await WithDbAsync(db => db.Users.Where(u => u.Id == id).Select(u => u.FullName).SingleAsync()));
    }

    [Fact]
    public async Task Registrar_NomeSemLetras_RecusaENaoCriaConta()
    {
        var client = _factory.CreateClientWithIp("10.99.18.1");
        var email = $"f18{Guid.NewGuid().ToString("N")[..6]}@gestpro.com";

        var resposta = await PostFormAsync(client, "/Account/Register", new Dictionary<string, string>
        {
            ["FullName"] = "12345",
            ["Email"] = email,
            ["Password"] = SenhaPadrao,
            ["ConfirmPassword"] = SenhaPadrao
        });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);

        var html = WebUtility.HtmlDecode(await resposta.Content.ReadAsStringAsync());
        Assert.Contains(ValidationRules.MensagemNomeDePessoa, html);
        Assert.False(await WithDbAsync(db => db.Users.AnyAsync(u => u.Email == email)));
    }
}
