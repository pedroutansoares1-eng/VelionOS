using System.Diagnostics;
using System.Text.RegularExpressions;
using GestPro.Data;
using GestPro.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace GestPro.Controllers;

public partial class HomeController : Controller
{
    private static readonly HashSet<string> AllowedAreas = new(StringComparer.Ordinal)
    {
        "Gestão Financeira & Caixa",
        "Organização de Processos",
        "Planejamento Estratégico",
        "Outro / Desafio Misto"
    };

    /// <summary>
    /// Remove marcação HTML e caracteres de controle dos campos de texto do lead.
    /// </summary>
    /// <remarks>
    /// O Razor encodifica na saída, então hoje não há XSS executável — mas o lead é
    /// PII de terceiro guardada em banco e o próximo leitor (painel de leads,
    /// exportação CSV, integração com CRM) não é obrigado a saber disso. Foi
    /// reproduzido o armazenamento cru de <c>&lt;script&gt;</c>/<c>&lt;img onerror&gt;</c>
    /// antes desta sanitização; agora a gravação só guarda texto.
    /// NÃO é encodado em entidade (&amp;lt;): só as tags são removidas, para o texto
    /// legível no banco — "A &amp; B" continua "A & B".
    /// </remarks>
    private static string Sanitize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;

        var text = TagRegex().Replace(value, string.Empty);   // <script>, <img ...>, etc.
        text = ControlRegex().Replace(text, string.Empty);    // \0-\x1F exceto \t\n\r
        return text.Trim();
    }

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex TagRegex();

    [GeneratedRegex("[\u0000-\u0008\u000B\u000C\u000E-\u001F]")]
    private static partial Regex ControlRegex();

    private readonly AppDbContext _db;
    private readonly ILogger<HomeController> _logger;

    public HomeController(AppDbContext db, ILogger<HomeController> logger)
    {
        _db = db;
        _logger = logger;
    }

    public IActionResult Index()
    {
        return View();
    }

    [HttpGet]
    [Route("servicos")]
    public IActionResult Services()
    {
        return View();
    }

    [HttpGet]
    [Route("sobre")]
    public IActionResult About()
    {
        return View();
    }

    [HttpGet]
    [Route("casos")]
    public IActionResult Cases()
    {
        return View();
    }

    [HttpGet]
    [Route("contato")]
    public IActionResult Contact()
    {
        return View(new ContactRequest());
    }

    /// <summary>
    /// Recebe a solicitação de diagnóstico do site institucional.
    /// </summary>
    /// <remarks>
    /// O lead é persistido em <see cref="ContactLead"/> antes da confirmação: o
    /// transporte de e-mail corporativo é opcional e não pode ser o único lugar
    /// onde a solicitação existe. O log registra apenas identificador e segmento,
    /// sem e-mail/telefone, para não duplicar PII fora do banco.
    /// </remarks>
    [HttpPost]
    [Route("contato")]
    [EnableRateLimiting("contact")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Contact(ContactRequest model, CancellationToken cancellationToken)
    {
        // O formulário envia um conjunto fechado de áreas; não confiar apenas no
        // client para impedir valores arbitrários no banco.
        if (!AllowedAreas.Contains(model.Area ?? string.Empty))
        {
            ModelState.AddModelError(nameof(model.Area), "Selecione uma das áreas disponíveis");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var lead = new ContactLead
        {
            Name = Sanitize(model.Name),
            Email = Sanitize(model.Email),
            Phone = Sanitize(model.Phone),
            Company = Sanitize(model.Company),
            Area = Sanitize(model.Area),
            Message = string.IsNullOrWhiteSpace(model.Message) ? null : Sanitize(model.Message),
            CreatedAtUtc = DateTime.UtcNow,
            SourceIp = HttpContext.Connection.RemoteIpAddress?.ToString()
        };

        try
        {
            _db.ContactLeads.Add(lead);
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            // Sem este catch, banco indisponível (pool esgotado, plano suspenso,
            // timeout) respondia 500 e o visitante não tinha como saber que a
            // solicitação não foi gravada — justamente o que o comentário deste
            // método diz querer evitar. Mesmo padrão de Customers/Users.
            _logger.LogError(ex, "Falha ao persistir lead de contato ({Area}).", model.Area);
            ModelState.AddModelError(string.Empty,
                "Não foi possível enviar sua solicitação agora. Tente novamente em alguns minutos " +
                "ou ligue para (11) 3040-8800.");
            return View(model);
        }

        _logger.LogInformation(
            "Lead de contato {LeadId} registrado ({Area}).",
            lead.Id,
            lead.Area);

        TempData["ContactSuccess"] = true;
        return RedirectToAction(nameof(Contact));
    }

    [HttpGet]
    [Route("privacidade")]
    public IActionResult Privacy()
    {
        return View();
    }

    [HttpGet]
    [Route("Home/Privacy")]
    public IActionResult PrivacyLegacy()
    {
        return RedirectPermanent("/privacidade");
    }

    [HttpGet]
    [Route("termos")]
    public IActionResult Terms()
    {
        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }

    /// <summary>
    /// Página para os erros que não são exceção (404, 400 de formulário expirado).
    /// </summary>
    /// <remarks>
    /// Chamada pela re-execução configurada em <c>Program.cs</c>. O status original
    /// é reaplicado aqui para o corpo e o cabeçalho contarem a mesma história; um
    /// código fora da faixa 400-599 cai em 404 (ver <see cref="StatusCodeViewModel"/>).
    /// <see cref="IgnoreAntiforgeryTokenAttribute"/> é obrigatório aqui: a
    /// re-execução preserva o método da requisição original, e o antiforgery global
    /// (<c>AutoValidateAntiforgeryTokenAttribute</c>) recusava o POST que veio de um
    /// formulário vencido — a página do 400 era ela mesma um 400 sem corpo. A action
    /// só lê o código e renderiza; não altera estado.
    /// </remarks>
    [IgnoreAntiforgeryToken]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult StatusCode(int? code)
    {
        var modelo = new StatusCodeViewModel(code);
        Response.StatusCode = modelo.Codigo;
        return View(modelo);
    }
}
