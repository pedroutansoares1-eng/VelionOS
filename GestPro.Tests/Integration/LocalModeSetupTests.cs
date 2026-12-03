using System.Net;
using GestPro.Data;
using GestPro.Models;
using GestPro.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

/// <summary>
/// Testes do modo Local-First: resolução de opções/URL, configuração inicial em
/// <c>/Setup</c>, ocultação de rotas institucionais/portal e boot em Production
/// sem certificado <c>.pfx</c> nem senhas de seed.
/// </summary>
[Collection(nameof(IntegrationCollection))]
public class LocalModeSetupTests
{
    private readonly GestProWebAppFactory _webFactory;

    public LocalModeSetupTests(GestProWebAppFactory webFactory) => _webFactory = webFactory;

    private sealed class LocalAppFactory : WebApplicationFactory<Program>
    {
        private readonly string _environmentName;
        private readonly string _dataDir =
            Path.Combine(Path.GetTempPath(), $"velion-local-test-{Guid.NewGuid():N}");
        private int _clientCounter;

        private readonly string? _prevAdminPwd = Environment.GetEnvironmentVariable("GESTPRO_ADMIN_PASSWORD");
        private readonly string? _prevVendPwd = Environment.GetEnvironmentVariable("GESTPRO_VENDEDOR_PASSWORD");
        private readonly string? _prevSeedDemo = Environment.GetEnvironmentVariable("GESTPRO_SEED_DEMO");
        private readonly string? _prevDpPath = Environment.GetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_PATH");
        private readonly string? _prevDpPass = Environment.GetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_PASSWORD");
        private readonly string? _prevDpB64 = Environment.GetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_BASE64");
        private readonly string? _prevConn = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        private readonly string? _prevDbUrl = Environment.GetEnvironmentVariable("DATABASE_URL");
        private readonly string? _prevPublicUrl = Environment.GetEnvironmentVariable("App__PublicUrl");

        public LocalAppFactory(string environmentName = "Development")
        {
            _environmentName = environmentName;
            Environment.SetEnvironmentVariable("GESTPRO_ADMIN_PASSWORD", null);
            Environment.SetEnvironmentVariable("GESTPRO_VENDEDOR_PASSWORD", null);
            Environment.SetEnvironmentVariable("GESTPRO_SEED_DEMO", null);
            Environment.SetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_PATH", null);
            Environment.SetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_PASSWORD", null);
            Environment.SetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_BASE64", null);
            Environment.SetEnvironmentVariable("ConnectionStrings__Default", null);
            Environment.SetEnvironmentVariable("DATABASE_URL", null);
            Environment.SetEnvironmentVariable("App__PublicUrl", null);
        }

        public string DataDir => _dataDir;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(_environmentName);
            builder.UseSetting("App:Modo", "Local");
            builder.UseSetting("VELION_DATA_DIR", _dataDir);

            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<CapturingEmailSender>();
                services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<CapturingEmailSender>());
                services.AddSingleton<FakeReceitaService>();
                services.AddSingleton<IReceitaService>(sp => sp.GetRequiredService<FakeReceitaService>());
                services.AddSingleton<IStartupFilter, TestClientIpStartupFilter>();
            });
        }

        protected override void ConfigureClient(HttpClient client)
        {
            base.ConfigureClient(client);
            var seq = Interlocked.Increment(ref _clientCounter);
            client.DefaultRequestHeaders.Add(
                TestClientIpStartupFilter.HeaderName,
                $"10.88.{seq / 250}.{(seq % 250) + 1}");
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;

            Environment.SetEnvironmentVariable("GESTPRO_ADMIN_PASSWORD", _prevAdminPwd);
            Environment.SetEnvironmentVariable("GESTPRO_VENDEDOR_PASSWORD", _prevVendPwd);
            Environment.SetEnvironmentVariable("GESTPRO_SEED_DEMO", _prevSeedDemo);
            Environment.SetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_PATH", _prevDpPath);
            Environment.SetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_PASSWORD", _prevDpPass);
            Environment.SetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_BASE64", _prevDpB64);
            Environment.SetEnvironmentVariable("ConnectionStrings__Default", _prevConn);
            Environment.SetEnvironmentVariable("DATABASE_URL", _prevDbUrl);
            Environment.SetEnvironmentVariable("App__PublicUrl", _prevPublicUrl);

            try
            {
                if (Directory.Exists(_dataDir))
                {
                    Directory.Delete(_dataDir, recursive: true);
                }
            }
            catch
            {
                // Melhor esforço para limpeza do diretório temporário.
            }
        }
    }

    private static HttpClient NewClient(LocalAppFactory factory) => factory.CreateClient(
        new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://localhost"),
            AllowAutoRedirect = false
        });

    [Fact]
    public void AppModeOptions_Resolve_CobreFlagsEVariaveisDeAmbiente()
    {
        var emptyConfig = new ConfigurationBuilder().Build();

        var local = AppModeOptions.Resolve(["--local"], emptyConfig);
        Assert.True(local.IsLocal);
        Assert.True(local.OpenBrowser);
        Assert.EndsWith("velion.db", local.DbPath);

        var serverOverride = AppModeOptions.Resolve(["--local", "--server"], emptyConfig);
        Assert.False(serverOverride.IsLocal);
        Assert.False(serverOverride.OpenBrowser);

        var portSpace = AppModeOptions.Resolve(["--local", "--no-browser", "--port", "5288"], emptyConfig);
        Assert.True(portSpace.IsLocal);
        Assert.False(portSpace.OpenBrowser);
        Assert.Equal(5288, portSpace.RequestedPort);

        var portEquals = AppModeOptions.Resolve(["--local", "--port=6001"], emptyConfig);
        Assert.Equal(6001, portEquals.RequestedPort);

        var viaConfig = AppModeOptions.Resolve([], new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["App:Modo"] = "Local" })
            .Build());
        Assert.True(viaConfig.IsLocal);

        var customDir = Path.Combine(Path.GetTempPath(), "velion-opt-test");
        var viaEnvKeys = AppModeOptions.Resolve([], new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["VELION_LOCAL"] = "1",
                ["VELION_DATA_DIR"] = customDir
            })
            .Build());
        Assert.True(viaEnvKeys.IsLocal);
        Assert.Equal(Path.GetFullPath(customDir), viaEnvKeys.DataDirectory);
        Assert.Equal(Path.Combine(Path.GetFullPath(customDir), "velion.db"), viaEnvKeys.DbPath);
    }

    [Fact]
    public void LocalBrowserLauncher_ResolvePreferredUrl_NormalizaHostsLocalhost()
    {
        Assert.Null(LocalBrowserLauncher.ResolvePreferredUrl(null));
        Assert.Null(LocalBrowserLauncher.ResolvePreferredUrl(Array.Empty<string>()));

        Assert.Equal("http://localhost:5255",
            LocalBrowserLauncher.ResolvePreferredUrl(["https://127.0.0.1:5256", "http://127.0.0.1:5255"]));
        Assert.Equal("http://localhost:5288",
            LocalBrowserLauncher.ResolvePreferredUrl(["http://[::]:5288"]));
        Assert.Equal("http://localhost:8080",
            LocalBrowserLauncher.ResolvePreferredUrl(["http://0.0.0.0:8080"]));
    }

    [Fact]
    public async Task ModoLocal_ProductionSemPfxESemSenhasDeSeed_RedirecionaParaSetupEConcluiComDemo()
    {
        using var factory = new LocalAppFactory("Production");
        using var client = NewClient(factory);

        // Sem usuários no banco, /, /Account/Login e /Account/Register levam ao /Setup.
        foreach (var path in new[] { "/", "/Account/Login", "/Account/Register" })
        {
            var resp = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
            Assert.Equal("/Setup", GestProWebAppFactory.CaminhoDoRedirecionamento(resp));
        }

        // Rotas de marketing e portal removidas retornam 404.
        foreach (var removedPath in new[] { "/servicos", "/sobre", "/casos", "/contato", "/portal" })
        {
            var resp = await client.GetAsync(removedPath);
            Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
        }

        // GET /Setup renderiza o formulário com todos os campos esperados.
        var setupGet = await client.GetAsync("/Setup");
        Assert.Equal(HttpStatusCode.OK, setupGet.StatusCode);
        var setupHtml = await setupGet.Content.ReadAsStringAsync();
        foreach (var field in new[] { "FullName", "Username", "Email", "Password", "ConfirmPassword", "LoadDemoData" })
        {
            Assert.Contains($"name=\"{field}\"", setupHtml);
        }

        // Senha fraca / divergente mantém 200 com erros de validação e cria 0 usuários.
        var token = HttpTestExtensions.GetInputValue(setupHtml, "__RequestVerificationToken");
        var invalidPost = await client.PostAsync("/Setup", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["FullName"] = "Gestor Local",
            ["Username"] = "admin",
            ["Email"] = "admin@empresa.local",
            ["Password"] = "fraca",
            ["ConfirmPassword"] = "outra",
            ["LoadDemoData"] = "true",
            ["__RequestVerificationToken"] = token
        }));
        Assert.Equal(HttpStatusCode.OK, invalidPost.StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(0, await db.Users.CountAsync());
        }

        // POST válido com LoadDemoData=true cria 1 Admin confirmado, semeia demo, autentica e redireciona para /Dashboard.
        var validPost = await client.PostAsync("/Setup", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["FullName"] = "Gestor Local",
            ["Username"] = "admin",
            ["Email"] = "admin@empresa.local",
            ["Password"] = "LocalAdmin!2026",
            ["ConfirmPassword"] = "LocalAdmin!2026",
            ["LoadDemoData"] = "true",
            ["__RequestVerificationToken"] = token
        }));
        Assert.Equal(HttpStatusCode.Redirect, validPost.StatusCode);
        Assert.Equal("/Dashboard", GestProWebAppFactory.CaminhoDoRedirecionamento(validPost));

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var admin = await db.Users.SingleAsync();
            Assert.Equal("admin", admin.Username);
            Assert.Equal(Roles.Admin, admin.Role);
            Assert.True(admin.EmailConfirmado);
            Assert.True(await db.Customers.CountAsync() > 0);
            Assert.True(await db.Orders.CountAsync() > 0);
        }

        // Já autenticado: /Dashboard responde 200 e oculta links do Portal e Site institucional.
        var dashboard = await client.GetAsync("/Dashboard");
        Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);
        var dashHtml = await dashboard.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Portal do Cliente", dashHtml);
        Assert.DoesNotContain("Site institucional", dashHtml);

        // /servicos e /portal continuam 404 mesmo autenticado.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/servicos")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/portal")).StatusCode);

        // GET / autenticado redireciona para /Dashboard.
        var homeAuthed = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, homeAuthed.StatusCode);
        Assert.Equal("/Dashboard", GestProWebAppFactory.CaminhoDoRedirecionamento(homeAuthed));

        // Após existir Admin, GET/POST /Setup redirecionam para /Account/Login sem criar segundo Admin.
        var setupAgainGet = await client.GetAsync("/Setup");
        Assert.Equal(HttpStatusCode.Redirect, setupAgainGet.StatusCode);
        Assert.Equal("/Account/Login", GestProWebAppFactory.CaminhoDoRedirecionamento(setupAgainGet));

        // Cliente não autenticado após setup: GET / redireciona para /Account/Login, e POST /Setup com token válido também redireciona sem criar segundo Admin.
        using var anonClient = NewClient(factory);
        var homeAnon = await anonClient.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, homeAnon.StatusCode);
        Assert.Equal("/Account/Login", GestProWebAppFactory.CaminhoDoRedirecionamento(homeAnon));

        var anonToken = await anonClient.GetAntiForgeryTokenAsync("/Account/Login");
        var setupAgainPost = await anonClient.PostAsync("/Setup", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["FullName"] = "Segundo Admin",
            ["Username"] = "admin2",
            ["Email"] = "admin2@empresa.local",
            ["Password"] = "LocalAdmin!2026",
            ["ConfirmPassword"] = "LocalAdmin!2026",
            ["LoadDemoData"] = "false",
            ["__RequestVerificationToken"] = anonToken
        }));
        Assert.Equal(HttpStatusCode.Redirect, setupAgainPost.StatusCode);
        Assert.Equal("/Account/Login", GestProWebAppFactory.CaminhoDoRedirecionamento(setupAgainPost));

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.Users.CountAsync());
        }
    }

    [Fact]
    public async Task ModoLocal_SetupSemDadosDemo_CriaAdminComBaseLimpa()
    {
        using var factory = new LocalAppFactory();
        using var client = NewClient(factory);

        var token = await client.GetAntiForgeryTokenAsync("/Setup");
        var post = await client.PostAsync("/Setup", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["FullName"] = "Gestor Base Limpa",
            ["Username"] = "gestor",
            ["Email"] = "gestor@empresa.local",
            ["Password"] = "LocalAdmin!2026",
            ["ConfirmPassword"] = "LocalAdmin!2026",
            ["LoadDemoData"] = "false",
            ["__RequestVerificationToken"] = token
        }));
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
        Assert.Equal("/Dashboard", GestProWebAppFactory.CaminhoDoRedirecionamento(post));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Users.CountAsync());
        Assert.Equal(0, await db.Customers.CountAsync());
        Assert.Equal(0, await db.Orders.CountAsync());
        Assert.True(File.Exists(Path.Combine(factory.DataDir, "velion.db")));
    }

    [Fact]
    public async Task ModoPadrao_HomeEError_RedirecionamCorretamenteERemovidasRetornam404()
    {
        using var anon = _webFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        var rootAnon = await anon.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, rootAnon.StatusCode);
        Assert.Equal("/Account/Login", GestProWebAppFactory.CaminhoDoRedirecionamento(rootAnon));

        Assert.Equal(HttpStatusCode.OK, (await anon.GetAsync("/Home/Error")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync("/servicos")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync("/portal")).StatusCode);

        var authed = await _webFactory.GetAuthenticatedClientAsync(
            GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);
        var rootAuthed = await authed.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, rootAuthed.StatusCode);
        Assert.Equal("/Dashboard", GestProWebAppFactory.CaminhoDoRedirecionamento(rootAuthed));
    }
}
