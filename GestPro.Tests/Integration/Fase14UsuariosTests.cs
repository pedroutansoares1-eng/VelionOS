using System.Net;
using GestPro.Data;
using GestPro.Models;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

/// <summary>
/// Edição de usuário pelo pipeline HTTP: qual usuário é de fato alterado, a
/// unicidade de e-mail, a política de senha e o efeito colateral de trocar senha.
/// </summary>
/// <remarks>
/// Esta tela é a única porta para conceder acesso ao sistema, então interessa
/// tanto o caminho feliz quanto quem manda no alvo da edição.
/// </remarks>
[Collection(nameof(IntegrationCollection))]
public class Fase14UsuariosTests
{
    private const string SenhaPadrao = "Fase14#Teste2026";

    // Nome de pessoa não tem dígito — a regra da fase 18 recusa. A fixture usava
    // $"Usuario {username}", e o username é hexadecimal.
    private const string NomePadrao = "Usuario Teste Quatorze";

    private readonly GestProWebAppFactory _factory;

    public Fase14UsuariosTests(GestProWebAppFactory factory) => _factory = factory;

    private Task<HttpClient> AdminAsync()
        => _factory.GetAuthenticatedClientAsync(GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static string NovoUsername() => $"f14{Guid.NewGuid().ToString("N")[..6]}";

    private async Task<int> CriarUsuarioAsync(HttpClient client, string username, string role = "Vendedor")
    {
        var resposta = await PostFormAsync(client, "/Users/Create", new Dictionary<string, string>
        {
            ["Username"] = username,
            ["Email"] = $"{username}@gestpro.com",
            ["FullName"] = NomePadrao,
            ["Role"] = role,
            ["Password"] = SenhaPadrao,
            ["ConfirmPassword"] = SenhaPadrao
        }, "/Users/Create");

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        return await WithDbAsync(db => db.Users.Where(u => u.Username == username).Select(u => u.Id).SingleAsync());
    }

    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string caminho, Dictionary<string, string> campos, string? caminhoDoToken = null)
    {
        campos["__RequestVerificationToken"] =
            await client.GetAntiForgeryTokenAsync(caminhoDoToken ?? "/Users/Create");
        return await client.PostAsync(caminho, new FormUrlEncodedContent(campos));
    }

    private static Dictionary<string, string> CamposEdicao(string fullName, string email, string role = "Vendedor")
        => new()
        {
            ["fullName"] = fullName,
            ["email"] = email,
            ["role"] = role
        };

    /// <summary>
    /// O id da rota é que manda: o "Id" oculto do formulário não pode trocar o
    /// usuário sendo editado.
    /// </summary>
    /// <remarks>
    /// Regressão do bug encontrado no cadastro de clientes e reproduzido no de
    /// pedidos. Sem <c>[FromRoute]</c> no id, o campo "Id" do formulário sombreava
    /// o id da rota, porque o FormValueProvider vem antes do RouteValueProvider na
    /// composição dos provedores de valor. Um POST em <c>/Users/Edit/{a}</c> com
    /// <c>Id={b}</c> alterava o usuário <c>b</c> — inclusive o papel, o que é
    /// conceder acesso a quem não deveria.
    /// </remarks>
    [Fact]
    public async Task Edit_IdDoCorpoApontandoParaOutroUsuario_AlteraSoODaRota()
    {
        var client = await AdminAsync();
        var usernameAlvo = NovoUsername();
        var alvo = await CriarUsuarioAsync(client, usernameAlvo);
        var outro = await CriarUsuarioAsync(client, NovoUsername());

        var fullNameDoOutro = await WithDbAsync(db => db.Users.Where(u => u.Id == outro).Select(u => u.FullName).SingleAsync());

        var campos = CamposEdicao("Nome Aplicado Pela Rota", $"{usernameAlvo}@gestpro.com");
        campos["Id"] = outro.ToString();

        var resposta = await PostFormAsync(client, $"/Users/Edit/{alvo}", campos, "/Users/Create");

        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        // O alvo da URL recebeu a alteração...
        Assert.Equal("Nome Aplicado Pela Rota", await WithDbAsync(db =>
            db.Users.Where(u => u.Id == alvo).Select(u => u.FullName).SingleAsync()));

        // ...e o usuário citado no corpo ficou intacto.
        Assert.Equal(fullNameDoOutro, await WithDbAsync(db =>
            db.Users.Where(u => u.Id == outro).Select(u => u.FullName).SingleAsync()));
    }

    [Fact]
    public async Task Edit_EmailJaEmUso_RecusaEMantemOsDados()
    {
        var client = await AdminAsync();
        var username = NovoUsername();
        var id = await CriarUsuarioAsync(client, username);
        var emailDoOutro = await WithDbAsync(db => db.Users
            .Where(u => u.Username == GestProWebAppFactory.VendedorUser)
            .Select(u => u.Email)
            .SingleAsync());

        var campos = CamposEdicao("Nome Que Nao Deve Ficar", emailDoOutro);
        campos["Id"] = id.ToString();

        var resposta = await PostFormAsync(client, $"/Users/Edit/{id}", campos, "/Users/Create");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Contains("em uso", await resposta.Content.ReadAsStringAsync());

        var usuario = await WithDbAsync(db => db.Users.SingleAsync(u => u.Id == id));
        Assert.Equal(NomePadrao, usuario.FullName);
        Assert.Equal($"{username}@gestpro.com", usuario.Email);
    }

    [Fact]
    public async Task Edit_SenhaFraca_RecusaEMantemOHash()
    {
        var client = await AdminAsync();
        var username = NovoUsername();
        var id = await CriarUsuarioAsync(client, username);
        var hashOriginal = await WithDbAsync(db => db.Users.Where(u => u.Id == id).Select(u => u.PasswordHash).SingleAsync());

        var campos = CamposEdicao(NomePadrao, $"{username}@gestpro.com");
        campos["Id"] = id.ToString();
        campos["newPassword"] = "senha123";

        var resposta = await PostFormAsync(client, $"/Users/Edit/{id}", campos, "/Users/Create");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);

        // A recusa precisa aparecer: a tela de edição de usuário era a única sem
        // resumo de validação, então a política de senha reprovava o salvamento em
        // silêncio.
        // A frase vem da constante: a fase 17 tirou o número da mensagem publicada e
        // deixou uma cópia no controller dizendo "8" (exatos); a fase 18 acabou com a
        // cópia, então o que a tela mostra é "pelo menos 8".
        Assert.Contains("deve ter pelo menos 8 caracteres", await resposta.Content.ReadAsStringAsync());
        Assert.Equal(hashOriginal, await WithDbAsync(db => db.Users.Where(u => u.Id == id).Select(u => u.PasswordHash).SingleAsync()));
    }

    [Fact]
    public async Task Edit_SenhaForte_TrocaOHashERenovaOSecurityStamp()
    {
        var client = await AdminAsync();
        var username = NovoUsername();
        var id = await CriarUsuarioAsync(client, username);
        var antes = await WithDbAsync(db => db.Users.Where(u => u.Id == id).Select(u => new { u.PasswordHash, u.SecurityStamp }).SingleAsync());

        var campos = CamposEdicao(NomePadrao, $"{username}@gestpro.com");
        campos["Id"] = id.ToString();
        campos["newPassword"] = "Outra#Senha2026";

        var resposta = await PostFormAsync(client, $"/Users/Edit/{id}", campos, "/Users/Create");
        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);

        var depois = await WithDbAsync(db => db.Users.Where(u => u.Id == id).Select(u => new { u.PasswordHash, u.SecurityStamp }).SingleAsync());

        Assert.NotEqual(antes.PasswordHash, depois.PasswordHash);
        Assert.True(BCrypt.Net.BCrypt.Verify("Outra#Senha2026", depois.PasswordHash));

        // Trocar a senha derruba as sessões abertas: é o security stamp que o
        // validador de cookie compara.
        Assert.NotEqual(antes.SecurityStamp, depois.SecurityStamp);
    }

    [Fact]
    public async Task Edit_PapelInvalidaSessaoAbertaSemAlterarSenha()
    {
        var admin = await AdminAsync();
        var username = NovoUsername();
        var id = await CriarUsuarioAsync(admin, username);

        using var usuario = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        var token = await usuario.GetAntiForgeryTokenAsync("/Account/Login");
        var login = await usuario.PostAsync("/Account/Login", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["Username"] = username,
                ["Password"] = SenhaPadrao,
                ["__RequestVerificationToken"] = token
            }));

        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal("/Dashboard", GestProWebAppFactory.CaminhoDoRedirecionamento(login));
        Assert.Equal(HttpStatusCode.OK, (await usuario.GetAsync("/Orders")).StatusCode);

        var stampAntes = await WithDbAsync(db => db.Users
            .Where(u => u.Id == id)
            .Select(u => u.SecurityStamp)
            .SingleAsync());

        var campos = CamposEdicao(NomePadrao, $"{username}@gestpro.com", "Admin");
        var alteracao = await PostFormAsync(admin, $"/Users/Edit/{id}", campos, "/Users/Create");

        Assert.Equal(HttpStatusCode.Redirect, alteracao.StatusCode);
        var stampDepois = await WithDbAsync(db => db.Users
            .Where(u => u.Id == id)
            .Select(u => u.SecurityStamp)
            .SingleAsync());
        Assert.NotEqual(stampAntes, stampDepois);

        var acessoComSessaoAntiga = await usuario.GetAsync("/Orders");
        Assert.Equal(HttpStatusCode.Redirect, acessoComSessaoAntiga.StatusCode);
        Assert.Equal("/Account/Login", GestProWebAppFactory.CaminhoDoRedirecionamento(acessoComSessaoAntiga));
    }

    [Fact]
    public async Task Edit_UsuarioInexistente_Retorna404()
    {
        var client = await AdminAsync();

        var campos = CamposEdicao("Fantasma", "fantasma@gestpro.com");
        campos["Id"] = "99999999";

        Assert.Equal(HttpStatusCode.NotFound,
            (await PostFormAsync(client, "/Users/Edit/99999999", campos, "/Users/Create")).StatusCode);
    }

    [Fact]
    public async Task Edit_Vendedor_NaoAcessa()
    {
        var username = NovoUsername();
        var id = await CriarUsuarioAsync(await AdminAsync(), username);

        var vendedor = await _factory.GetAuthenticatedClientAsync(
            GestProWebAppFactory.VendedorUser, GestProWebAppFactory.VendedorPassword);

        var campos = CamposEdicao("Invadido", $"{username}@gestpro.com");
        campos["Id"] = id.ToString();

        var resposta = await PostFormAsync(vendedor, $"/Users/Edit/{id}", campos, "/Orders/Create");

        var destino = GestProWebAppFactory.CaminhoDoRedirecionamento(resposta);
        Assert.True(
            resposta.StatusCode == HttpStatusCode.Forbidden || destino == "/Account/AccessDenied",
            $"Esperado acesso negado; veio {(int)resposta.StatusCode} para {destino}.");

        Assert.Equal(NomePadrao, await WithDbAsync(db =>
            db.Users.Where(u => u.Id == id).Select(u => u.FullName).SingleAsync()));
    }
}
