using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL;
using Microsoft.AspNetCore.HttpOverrides;
using GestPro.Data;
using GestPro.ModelBinding;
using GestPro.Services;
using Microsoft.EntityFrameworkCore.Diagnostics;
using QuestPDF.Infrastructure;
using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Logging;
using System.Globalization;

// Cultura fixada explicitamente. Sem isto o processo herda o locale do host e o
// mesmo formulário passa a gravar valores diferentes: sob pt-BR o texto "10.25"
// enviado pelo navegador era lido como 1025 (ponto = separador de milhar) e todo
// valor em dinheiro saía 100x maior; no container (sem LANG) a leitura acertava,
// mas a exibição mudava para o formato en-US ("R$ 10.25"). A leitura dos campos
// fica em Formatting/Moeda, que não depende da cultura — aqui só se define o
// idioma e a formatação de saída, que são pt-BR.
try
{
    var culturaBr = new CultureInfo("pt-BR");
    CultureInfo.DefaultThreadCurrentCulture = culturaBr;
    CultureInfo.DefaultThreadCurrentUICulture = culturaBr;
    CultureInfo.CurrentCulture = culturaBr;
    CultureInfo.CurrentUICulture = culturaBr;
}
catch (CultureNotFoundException)
{
    // Host sem os dados da cultura (imagem com ICU reduzido): seguir com o
    // locale disponível é melhor do que derrubar o boot do sistema inteiro.
}

var builder = WebApplication.CreateBuilder(args);

var appMode = AppModeOptions.Resolve(args, builder.Configuration);
builder.Services.AddSingleton(appMode);

static bool IsTestHostAssemblyLoaded() =>
    AppDomain.CurrentDomain.GetAssemblies().Any(a =>
        string.Equals(a.GetName().Name, "Microsoft.AspNetCore.TestHost", StringComparison.OrdinalIgnoreCase));

if (appMode.IsLocal && !IsTestHostAssemblyLoaded())
{
    if (appMode.RequestedPort.HasValue)
    {
        builder.WebHost.UseUrls($"http://127.0.0.1:{appMode.RequestedPort.Value}");
    }
    else if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS"))
        && string.IsNullOrWhiteSpace(builder.Configuration["urls"])
        && !args.Any(a => a.StartsWith("--urls", StringComparison.OrdinalIgnoreCase)))
    {
        static string ResolveLocalListenUrl()
        {
            try
            {
                using var probe = new TcpListener(IPAddress.Loopback, 5255);
                probe.Start();
                probe.Stop();
                return "http://127.0.0.1:5255";
            }
            catch (SocketException)
            {
                return "http://127.0.0.1:0";
            }
        }

        builder.WebHost.UseUrls(ResolveLocalListenUrl());
    }
}

if (appMode.IsLocal && string.IsNullOrWhiteSpace(builder.Configuration[PoliticaDeCadastro.ChaveDeConfiguracao]))
{
    var provedorLocal = EmailSenderSelector.Escolher(builder.Configuration);
    var emailConfiguradoLocal = provedorLocal == ProvedorDeEmail.Brevo
        ? !string.IsNullOrWhiteSpace(builder.Configuration["Brevo:ApiKey"] ?? Environment.GetEnvironmentVariable("Brevo__ApiKey"))
        : !string.IsNullOrWhiteSpace(builder.Configuration["Smtp:Host"] ?? Environment.GetEnvironmentVariable("Smtp__Host"));
    if (!emailConfiguradoLocal)
    {
        builder.Configuration[PoliticaDeCadastro.ChaveDeConfiguracao] = "aprovacaoadmin";
    }
}

// Licença do QuestPDF configurada uma única vez (antes ficava em dois controllers).
QuestPDF.Settings.License = LicenseType.Community;

// Em produção, App:PublicUrl define o host usado nos links de e-mail
// (confirmação/reset). Sem ele os links viriam do header Host do cliente — um
// atacante poderia apontá-los para o próprio domínio e roubar o token na query
// string (host header injection).
//
// A ausência NÃO derruba o boot: seria uma parada total do sistema (clientes,
// pedidos, financeiro) por causa de um recurso de e-mail, e a variável é
// documentada como recomendada, não obrigatória. Em vez disso registramos um
// alerta crítico e os fluxos de e-mail falham fechados, nunca montando o link
// a partir do request (ver AccountController.TryBuildAbsoluteLink).
var publicUrlConfigured = Uri.TryCreate(builder.Configuration["App:PublicUrl"], UriKind.Absolute, out _);

// Add services to the container.
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());

    // Antes do binder padrão: valores em dinheiro são lidos por
    // ModelBinding/MoedaModelBinder (o padrão lê com a cultura do host e
    // multiplicava por 100 o formato enviado pelo navegador).
    options.ModelBinderProviders.Insert(0, new MoedaModelBinderProvider());
});
builder.Services.AddMemoryCache();

// O rate limiter precisa ser particionado por cliente: sem partição, TODAS as
// requisições compartilham um único contador global e 10 logins por minuto
// travariam o sistema inteiro em vez de limitar cada atacante.
// Chave do particionamento: IP real do cliente (o ForwardedHeaders abaixo
// precisa estar correto para que atrás do proxy do provedor cada usuário tenha a
// sua própria partição em vez do IP do proxy).
static RateLimitPartition<string> FixedPerClient(HttpContext context, int permitLimit, TimeSpan window)
{
    var key = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
    {
        PermitLimit = permitLimit,
        Window = window,
        QueueLimit = 0
    });
}

// Login: partição por (IP + username, normalizado). Só IP é frágil atrás de
// proxy sem KnownProxies — todos os clientes compartilham o RemoteIpAddress do
// proxy e um único atacante trava o login de todos. Com o nome na chave cada
// cada (IP, usuário) tem a própria partição. Se o corpo ainda não puder ser
// lido (buffering indisponível), cai para IP-only: o 429 precisa continuar
// respondendo com o Retry-After do OnRejected abaixo.
static string LoginPartitionKey(HttpContext context)
{
    var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    string? username = null;
    try
    {
        if (context.Request.HasFormContentType)
            username = context.Request.Form["Username"].FirstOrDefault();
    }
    catch
    {
        // corpo indisponível: partição fica só no IP, sem derrubar o request.
    }
    return $"{ip}|{Normalization.Key(username ?? string.Empty)}";
}

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        LoginPartitionKey(ctx), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
    options.AddPolicy("document-validation", ctx => FixedPerClient(ctx, 30, TimeSpan.FromMinutes(1)));
    options.AddPolicy("register", ctx => FixedPerClient(ctx, 5, TimeSpan.FromMinutes(1)));
    options.AddPolicy("resend-confirmation", ctx => FixedPerClient(ctx, 1, TimeSpan.FromMinutes(2)));
    // Recuperação de senha: evita spam de e-mails de reset na caixa de entrada
    // de um usuário alvo (enumeração + bombardeio de e-mail).
    options.AddPolicy("password-recovery", ctx => FixedPerClient(ctx, 5, TimeSpan.FromMinutes(10)));
    // CheckAvailability responde se username/email já existem (necessário no
    // register, mas é um oracle de enumeração): limitamos a 30 req/min por IP.
    options.AddPolicy("availability", ctx => FixedPerClient(ctx, 30, TimeSpan.FromMinutes(1)));
    // Endpoint de relatório de CSP é anônimo e pode ser bombardeado por um
    // atacante para inundar os logs: limitamos a 60 req/min por IP.
    options.AddPolicy("csp-report", ctx => FixedPerClient(ctx, 60, TimeSpan.FromMinutes(1)));
    // Retry-After em toda rejeição: sem ele o 429 não informa quando tentar de
    // novo e o UseStatusCodePagesWithReExecute caía no texto genérico do 429.
    // O middleware do ASP.NET já acrescenta o header quando a política declara
    // RetryAfter; aqui só garantimos o fallback e um corpo legível.
    options.OnRejected = async (context, cancellationToken) =>
    {
        if (!context.HttpContext.Response.Headers.ContainsKey("Retry-After"))
        {
            context.HttpContext.Response.Headers["Retry-After"] = "60";
        }
        await context.HttpContext.Response.WriteAsync(
            "Limite de tentativas excedido. Aguarde alguns instantes e tente novamente.",
            cancellationToken);
    };
});
// Chaves de criptografia (cookies + antiforgery) persistidas no banco:
// sem isso, cada restart/deploy do container em produção gera chaves novas e
// derruba a sessão de todos os usuários. SetApplicationName garante que
// múltiplas instâncias troquem tokens entre si.
var dataProtection = builder.Services.AddDataProtection()
    .SetApplicationName("GestPro")
    .PersistKeysToDbContext<AppDbContext>();

// IHttpContextAccessor: base do IUserContext transversal dos controllers.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IUserContext, HttpUserContext>();

// Chaves no banco são criptografadas em repouso quando um certificado é
// fornecido (.NET 10 removeu ProtectKeysWithPassphrase; restou a via
// X509). Sem o cert correspondente, um vazamento do banco não permite
// forjar cookies de sessão. Configuração via env vars:
//   GESTPRO_DATAPROTECTION_CERT_PATH=/caminho/cert.pfx
//   GESTPRO_DATAPROTECTION_CERT_PASSWORD=...
//   GESTPRO_DATAPROTECTION_CERT_BASE64=... (o pfx em base64 — hosts sem disco
//       persistente, como Render Free, regeneram o FS a cada deploy; aí é
//       entregue via env e materializado em arquivo temporário no boot)
var dataProtectionCertPath = builder.Configuration["DataProtection:CertPath"]
    ?? Environment.GetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_PATH");
var dataProtectionCertBase64 = Environment.GetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_BASE64");
if (!string.IsNullOrWhiteSpace(dataProtectionCertBase64) && string.IsNullOrWhiteSpace(dataProtectionCertPath))
{
    // Arquivo temporário de ciclo do boot: só precisa existir até o LoadPkcs12.
    dataProtectionCertPath = Path.Combine(Path.GetTempPath(), $"gestpro-dp-{Guid.NewGuid():N}.pfx");
    File.WriteAllBytes(dataProtectionCertPath, Convert.FromBase64String(dataProtectionCertBase64));
}
if (!string.IsNullOrWhiteSpace(dataProtectionCertPath))
{
    var certPassword = builder.Configuration["DataProtection:CertPassword"]
        ?? Environment.GetEnvironmentVariable("GESTPRO_DATAPROTECTION_CERT_PASSWORD");
    // X509CertificateLoader substitui o construtor obsoleto (SYSLIB0057) e
    // carrega o PFX sem os problemas de vazamento de handle do construtor antigo.
    var certificate = X509CertificateLoader.LoadPkcs12FromFile(dataProtectionCertPath, certPassword);
    dataProtection.ProtectKeysWithCertificate(certificate);
}
// Fail-fast Produção (somente modo Web/Server): chaves no banco sem cifra permitem que
// um vazamento do banco forje cookies de sessão. Mesma semântica do fail-fast do DATABASE_URL.
else if (!appMode.IsLocal && builder.Environment.IsProduction())
{
    throw new InvalidOperationException(
        "GESTPRO_DATAPROTECTION_CERT_BASE64 (ou CERT_PATH) não configurado em produção. A Data Protection "
        + "exige um certificado .pfx para cifrar as chaves de sessão em repouso no banco; "
        + "sem ele, um vazamento do banco permite forjar cookies de sessão.");
}

builder.Services.AddHttpClient<IReceitaService, ReceitaService>();
// API HTTP do Brevo: 10 s é folga suficiente para o envio. O timeout padrão de
// 100 s prenderia a requisição de cadastro por tempo demais se a API travar.
builder.Services.AddHttpClient<BrevoEmailSender>(client => client.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddScoped<SmtpEmailSender>();
// Transporte escolhido por Email__Provider (ou pela presença de Brevo__ApiKey).
builder.Services.AddScoped<IEmailSender>(sp =>
    EmailSenderSelector.Escolher(sp.GetRequiredService<IConfiguration>()) == ProvedorDeEmail.Brevo
        ? sp.GetRequiredService<BrevoEmailSender>()
        : sp.GetRequiredService<SmtpEmailSender>());
builder.Services.AddScoped<INotaFiscalEmissorService, NotaFiscalEmissorService>();
builder.Services.AddScoped<ISignInService, SignInService>();

// Health check: /health responde 200 quando o banco está acessível, 503 caso
// contrário. É o que o readiness probe do provedor consulta para decidir se o
// container recebe tráfego.
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);

// Detecta o provedor pelo formato da connection string. Centralizado porque o
// valor é usado no fail-fast de produção, no registro do DbContext e no log de
// inicialização.
static bool UsesPostgres(string? connectionString) =>
    connectionString?.Contains("Host=", StringComparison.OrdinalIgnoreCase) == true
    || connectionString?.Contains("postgres", StringComparison.OrdinalIgnoreCase) == true
    || connectionString?.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) == true
    || connectionString?.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase) == true;

// Leitura "de boot": neste ponto só os provedores já registrados (variáveis de
// ambiente e args) estão disponíveis. É o suficiente para o fail-fast abaixo.
var bootConnectionStringBruto = builder.Configuration.GetConnectionString("Default")
    ?? Environment.GetEnvironmentVariable("DATABASE_URL");
// Neon/Render/Heroku entregam DATABASE_URL como postgresql://...; o Npgsql só
// aceita chave=valor. A conversão acontece antes de qualquer uso.
var bootConnectionString = ConexaoPostgres.Normalizar(bootConnectionStringBruto);

// Sem nenhuma connection string em produção (modo Web/Server) o app cairia num
// arquivo SQLite local/efêmero, gravaria tudo nele e o /health ainda responderia
// "healthy" — perdendo os dados no próximo deploy. Melhor falhar o boot explicitamente.
if (!appMode.IsLocal && builder.Environment.IsProduction() && string.IsNullOrWhiteSpace(bootConnectionString))
{
    throw new InvalidOperationException(
        "Nenhuma connection string configurada em produção (ConnectionStrings:Default ou DATABASE_URL).");
}

builder.Services.AddDbContext<AppDbContext>((serviceProvider, options) =>
{
    // Resolvida aqui, e não no topo do arquivo: a configuração só fica completa
    // depois que o host é construído. Lendo cedo demais, fontes registradas
    // depois — como a sobreposição de configuração usada pelos testes de
    // integração — eram ignoradas e o processo caía no SQLite padrão
    // ("gestpro.db" no diretório de trabalho), compartilhando estado entre
    // execuções em vez de usar o banco isolado.
    var configuration = serviceProvider.GetRequiredService<IConfiguration>();
    var connectionString = ConexaoPostgres.Normalizar(
        configuration.GetConnectionString("Default")
        ?? Environment.GetEnvironmentVariable("DATABASE_URL"));

    if (UsesPostgres(connectionString))
    {
        options.UseNpgsql(connectionString);
    }
    else
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            if (appMode.IsLocal)
            {
                Directory.CreateDirectory(appMode.DataDirectory);
                connectionString = $"Data Source={appMode.DbPath}";
            }
            else
            {
                connectionString = "Data Source=gestpro.db";
            }
        }

        options.UseSqlite(connectionString)
            .AddInterceptors(SqlitePragmaConnectionInterceptor.Instance);

        // As migrations do repositório são scaffoldeadas contra o PostgreSQL,
        // então o snapshot carrega tipos de store do Npgsql ("character varying",
        // "timestamp with time zone"). Ao rodar em SQLite o modelo local usa
        // "TEXT"/"INTEGER" e o EF Core interpreta essa diferença de dialeto como
        // "PendingModelChanges", lançando exceção no startup — o que derrubava a
        // aplicação inteira no caminho de desenvolvimento/local.
        //
        // Não é drift real de schema: o schema é o mesmo. Drift real continua
        // sendo detectado no CI pelo comando `dotnet ef migrations
        // has-pending-model-changes` (executado contra o factory do Postgres).
        options.ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning));
    }

    if (builder.Environment.IsDevelopment())
        options.LogTo(Console.WriteLine, LogLevel.Information, DbContextLoggerOptions.DefaultWithLocalTime);
});

// Authentication

// Timeout de sessão configurável por ambiente (horas). Padrão 8h; fora de
// 1..720 cai para o padrão. Fonte única: Services/SessaoConfig (Login e
// ChangePassword consomem o mesmo valor).
var sessionExpiry = TimeSpan.FromHours(SessaoConfig.LerHoras(builder.Configuration));

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.LogoutPath = "/Account/Logout";
        options.AccessDeniedPath = "/Account/AccessDenied";
        options.ExpireTimeSpan = sessionExpiry;
        options.SlidingExpiration = true;
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = appMode.IsLocal
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Lax;

        // Security stamp: a cada requisição o claim "SecurityStamp" é comparado
        // com o valor atual no banco. Quando a senha muda (reset ou edição pelo
        // admin), o stamp é rotacionado e TODAS as sessões abertas são derrubadas
        // imediatamente, em vez de esperar o cookie expirar.
        //
        // Consulta ao Users em janela de 30s por usuário (SecurityStampCache);
        // quem rotaciona o stamp invalida a chave, então a troca de senha
        // continua rejeitando as demais sessões na hora.
        options.Events = new CookieAuthenticationEvents
        {
            OnValidatePrincipal = async context =>
            {
                var stampClaim = context.Principal?.FindFirstValue("SecurityStamp");
                if (string.IsNullOrEmpty(stampClaim))
                {
                    context.RejectPrincipal();
                    return;
                }

                var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                // Parse seguro: cookie sem NameIdentifier válido (forjado ou
                // legado) é rejeitado como anônimo, não explode em 500.
                if (!int.TryParse(context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
                {
                    context.RejectPrincipal();
                    return;
                }
                if (SecurityStampCache.Valido(userId, stampClaim)) return;

                var user = await db.Users.FindAsync(userId);
                if (user == null || !string.Equals(user.SecurityStamp, stampClaim, StringComparison.Ordinal))
                {
                    SecurityStampCache.Invalidar(userId);
                    context.RejectPrincipal();
                }
            }
        };
    });

var app = builder.Build();

if (ConexaoPostgres.EhUri(bootConnectionStringBruto))
{
    app.Logger.LogInformation(
        "DATABASE_URL veio em formato URI (postgres://) e foi convertida para chave=valor do Npgsql.");
}

// Registrado no boot: em produção, "por que o cadastro não entra?" tem resposta
// no log, e não numa investigação de código.
app.Logger.LogInformation("Modo de cadastro: {Modo}", PoliticaDeCadastro.Ler(app.Configuration));

var provedorDeEmail = EmailSenderSelector.Escolher(app.Configuration);
var emailConfigurado = provedorDeEmail == ProvedorDeEmail.Brevo
    ? !string.IsNullOrWhiteSpace(app.Configuration["Brevo:ApiKey"])
    : !string.IsNullOrWhiteSpace(app.Configuration["Smtp:Host"]);
app.Logger.LogInformation("Envio de e-mail: {Provedor} ({Estado})", provedorDeEmail,
    emailConfigurado ? "configurado" : "não configurado — em Development o link vai para o log");

app.Logger.LogInformation("Banco de dados configurado: {Provider}",
    UsesPostgres(app.Configuration.GetConnectionString("Default")
        ?? Environment.GetEnvironmentVariable("DATABASE_URL")) ? "PostgreSQL" : "SQLite");

if (!appMode.IsLocal && builder.Environment.IsProduction() && !publicUrlConfigured)
{
    app.Logger.LogCritical(
        "App:PublicUrl (App__PublicUrl) não está configurado. Os links de confirmação de e-mail e "
        + "recuperação de senha NÃO serão gerados (falha fechada, para não usar o host enviado pelo "
        + "cliente). Configure App__PublicUrl=https://seu-dominio.com para reativá-los.");
}

// Seed Database
using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var dbLogger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DbInitializer");

    var hasSeedPasswords =
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GESTPRO_ADMIN_PASSWORD"))
        && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GESTPRO_VENDEDOR_PASSWORD"));

    if (appMode.IsLocal && !hasSeedPasswords)
    {
        await DbInitializer.MigrateAndPrepareAsync(context, dbLogger);
    }
    else
    {
        // Base de demonstracao (clientes, pedidos e lancamentos de exemplo) fora de Producao,
        // a menos que seja habilitada de proposito com GESTPRO_SEED_DEMO=true.
        var includeDemoData = app.Environment.IsDevelopment()
            || string.Equals(Environment.GetEnvironmentVariable("GESTPRO_SEED_DEMO"), "true", StringComparison.OrdinalIgnoreCase);

        DbInitializer.Initialize(context, includeDemoData, dbLogger);
    }
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    if (!appMode.IsLocal)
    {
        app.UseHsts();
    }
}

// Resposta sem corpo não é resposta: rota inexistente, o NotFound() de um pedido
// que foi apagado e o 400 de um formulário sem token válido (sessão expirada ou
// aba aberta por muito tempo) chegavam ao navegador como tela em branco. A
// re-execução serve só para produzir o corpo — o status HTTP original é mantido,
// porque quem consome a API precisa continuar vendo 404/400, e não 200.
app.UseStatusCodePagesWithReExecute("/Home/StatusCode", "?code={0}");

// Confiar no proxy do provedor de hospedagem. Sem limpar KnownNetworks/KnownProxies, apenas
// loopback é aceito, o X-Forwarded-For é ignorado e o RemoteIpAddress vira o
// IP do proxy — o que reagruparia todos os usuários na mesma partição de
// rate limiting e quebraria o redirect HTTPS.
//
// FALHA FECHADA: a confiança ampla ("confie em qualquer origem") é opcional e
// explícita. Antes ela era o padrão incondicional — e qualquer cliente podia
// enviar X-Forwarded-For com IP rotativo para (a) furar o rate limit (login,
// contact, password-recovery ficavam sem limite efetivo) e (b) forjar o
// ContactLeads.SourceIp, destruindo o valor de auditoria do campo.
// Ambos os vetores foram reproduzidos antes desta mudança.
//
// Em PaaS, onde o proxy do provedor tem IPs dinâmicos e não há como listá-los,
// ligue a opção explicitamente:  Trust__ProxyHeaders=true
// Semela, o app exige que o proxy esteja em KnownProxies/KnownNetworks.
var trustProxyHeaders = builder.Configuration.GetValue("Trust:ProxyHeaders", false);
var forwardedHeadersOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost
};
if (trustProxyHeaders)
{
    forwardedHeadersOptions.KnownIPNetworks.Clear();
    forwardedHeadersOptions.KnownProxies.Clear();
    app.Logger.LogWarning(
        "Trust:ProxyHeaders=true — X-Forwarded-For é aceito de qualquer origem. " +
        "Só use atrás de um proxy do provedor; a chave do rate limiter e o " +
        "IP registrado nos logs passam a ser controláveis pelo cliente.");
}
app.UseForwardedHeaders(forwardedHeadersOptions);
if (!appMode.IsLocal)
{
    app.UseHttpsRedirection();
}
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";

    // CSP com nonce por requisição: os <script> inline do layout/views usam o
    // nonce (Context.Items["CspNonce"]) e todo o resto é bloqueado. 'unsafe-inline'
    // em style-src é necessário pelos atributos style= gerados pelo Razor, mas
    // script-src estrito com nonce já neutraliza XSS via injeção de script.
    var cspNonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
    context.Items["CspNonce"] = cspNonce;

    // og:url/canônicas nunca refletem o header Host: controlável pelo cliente
    // (Open Graph spoofing, cache poisoning). Só existe quando App:PublicUrl
    // está configurada; caso contrário a tag sai vazia em vez de ecoar o request.
    if (publicUrlConfigured && Uri.TryCreate(builder.Configuration["App:PublicUrl"], UriKind.Absolute, out var publicUri))
    {
        context.Items["OgUrl"] = publicUri.GetLeftPart(UriPartial.Authority) + context.Request.Path;
    }

    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; " +
        // Nenhuma origem externa em nenhuma diretiva: scripts (bootstrap, imask),
        // estilos e fontes são vendorizados. As fontes saíram do Google no mesmo
        // commit que removeu o CLS de swap: a entrega do woff2 de terceiro
        // remediava as métricas do fallback e deslocava o layout (medido 0,30 em
        // /portal e /portal/projetos).
        $"script-src 'self' 'nonce-{cspNonce}'; " +
        "style-src 'self' 'unsafe-inline'; " +
        "font-src 'self'; " +
        "img-src 'self' data:; " +
        "connect-src 'self'; " +
        "frame-ancestors 'none'; " +
        "object-src 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self'; " +
        "report-uri /CspReport";

    // Reporting-Endpoints (Reporting API moderna) permite que o navegador
    // envie violações de CSP estruturadas para o endpoint acima, ajudando a
    // detectar tentativas de XSS em produção.
    context.Response.Headers["Reporting-Endpoints"] = "csp-endpoint=\"/CspReport\"";
    context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";

    // COOP isola a janela do navegador (impede atacantes de manipular
    // window.opener) e CORP restringe quem pode carregar os recursos como
    // cross-origin — camadas extras contra side-channel e embedding malicioso.
    context.Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
    context.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";

    await next();
});

// Logging estruturado de requisições: em produção os logs do console são a
// fonte persistente (drenada pelo provedor). Cada request gera uma linha
// consultável com método, rota, status, duração e usuário — trilha de
// auditoria operacional e base para detectar anomalias (picos de 4xx/5xx,
// latência, tentativas de acesso).
app.Use(async (context, next) =>
{
    var stopwatch = System.Diagnostics.Stopwatch.StartNew();
    try
    {
        await next();
    }
    finally
    {
        stopwatch.Stop();
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger("HttpRequest");
        var userId = context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        var level = context.Response.StatusCode >= 500 ? LogLevel.Warning
            : context.Response.StatusCode >= 400 ? LogLevel.Information
            : LogLevel.Information;

        logger.Log(level,
            "HTTP {Method} {Path} -> {StatusCode} em {Duration}ms{User}",
            context.Request.Method,
            context.Request.Path.Value,
            context.Response.StatusCode,
            stopwatch.ElapsedMilliseconds,
            userId != null ? $" (usuário {userId})" : "");
    }
});
app.UseStaticFiles();

app.UseRouting();

// UseRateLimiter precisa vir DEPOIS de UseRouting: [EnableRateLimiting] é
// metadata de endpoint e só é resolvida quando o endpoint já está atribuído ao
// HttpContext. Antes do UseRouting a política nunca era encontrada e o rate
// limiting ficava silenciosamente desligado.
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

// Health check para o readiness probe do provedor/monitoramento: 200 quando o
// banco responde, 503 quando não. O filtro "ready" inclui apenas a checagem de
// banco (tags: ["ready"] no registro). Corpo em JSON para leitura fácil.
// Liveness: responde enquanto o processo está de pé, sem tocar no banco. O Render
// usa o health check para decidir reiniciar a instância; consultando o banco, um
// Neon suspenso (plano free) pode passar dos 5 s do probe e gerar reinício em
// loop. O readiness (/health) continua sendo o que atesta o banco.
app.MapGet("/health/live", () => Results.Json(new { status = "live" })).AllowAnonymous();

app.MapHealthChecks("/health", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    ResponseWriter = async (context, report) =>
    {
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new
        {
            status = report.Status.ToString(),
            checks = report.Entries.Select(e => new
            {
                name = e.Key,
                status = e.Value.Status.ToString(),
                description = e.Value.Description
            }),
            totalDuration = report.TotalDuration.TotalMilliseconds
        });
    }
});

app.Lifetime.ApplicationStarted.Register(() =>
{
    var server = app.Services.GetService<IServer>();
    var isTestServer = IsTestHostAssemblyLoaded()
        || server?.GetType().Name.Contains("TestServer", StringComparison.OrdinalIgnoreCase) == true;
    if (!appMode.IsLocal || !appMode.OpenBrowser || isTestServer)
    {
        return;
    }

    var addresses = server?.Features.Get<IServerAddressesFeature>()?.Addresses;
    var url = LocalBrowserLauncher.ResolvePreferredUrl(addresses);
    if (!string.IsNullOrWhiteSpace(url))
    {
        LocalBrowserLauncher.TryOpen(url, app.Logger);
    }
});

app.Run();

// Exposta para os testes de integração: WebApplicationFactory<Program> precisa
// de um tipo Program acessível para subir a aplicação em memória (TestServer).
public partial class Program { }
