using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL;
using Microsoft.AspNetCore.HttpOverrides;
using GestPro.Data;
using GestPro.Services;
using Microsoft.EntityFrameworkCore.Diagnostics;
using QuestPDF.Infrastructure;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Licença do QuestPDF configurada uma única vez (antes ficava em dois controllers).
QuestPDF.Settings.License = LicenseType.Community;

// Add services to the container.
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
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

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.AddPolicy("login", ctx => FixedPerClient(ctx, 10, TimeSpan.FromMinutes(1)));
    options.AddPolicy("document-validation", ctx => FixedPerClient(ctx, 30, TimeSpan.FromMinutes(1)));
    options.AddPolicy("register", ctx => FixedPerClient(ctx, 5, TimeSpan.FromMinutes(1)));
    options.AddPolicy("resend-confirmation", ctx => FixedPerClient(ctx, 1, TimeSpan.FromMinutes(2)));
});
// Chaves de criptografia (cookies + antiforgery) persistidas no banco:
// sem isso, cada restart/deploy do container em produção gera chaves novas e
// derruba a sessão de todos os usuários. SetApplicationName garante que
// múltiplas instâncias troquem tokens entre si.
builder.Services.AddDataProtection()
    .SetApplicationName("GestPro")
    .PersistKeysToDbContext<AppDbContext>();

builder.Services.AddHttpClient<IReceitaService, ReceitaService>();
builder.Services.AddScoped<IEmailSender, SmtpEmailSender>();
builder.Services.AddScoped<INotaFiscalEmissorService, NotaFiscalEmissorService>();

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? Environment.GetEnvironmentVariable("DATABASE_URL");

builder.Services.AddDbContext<AppDbContext>(options =>
{
    if (connectionString?.Contains("Host=", StringComparison.OrdinalIgnoreCase) == true || connectionString?.Contains("postgres", StringComparison.OrdinalIgnoreCase) == true)
    {
        options.UseNpgsql(connectionString);
    }
    else
    {
        options.UseSqlite(connectionString ?? "Data Source=gestpro.db");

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
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.LogoutPath = "/Account/Logout";
        options.AccessDeniedPath = "/Account/AccessDenied";
         options.ExpireTimeSpan = TimeSpan.FromHours(8);
         options.SlidingExpiration = true;
         options.Cookie.HttpOnly = true;
         options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
         options.Cookie.SameSite = SameSiteMode.Lax;
    });

var app = builder.Build();

// Seed Database
using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    DbInitializer.Initialize(context);
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

// Confiar no proxy do provedor de hospedagem. Sem limpar KnownNetworks/KnownProxies, apenas
// loopback é aceito, o X-Forwarded-For é ignorado e o RemoteIpAddress vira o
// IP do proxy — o que reagruparia todos os usuários na mesma partição de
// rate limiting e quebraria o redirect HTTPS.
var forwardedHeadersOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost
};
forwardedHeadersOptions.KnownIPNetworks.Clear();
forwardedHeadersOptions.KnownProxies.Clear();
app.UseForwardedHeaders(forwardedHeadersOptions);
app.UseHttpsRedirection();
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next();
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

app.Run();
