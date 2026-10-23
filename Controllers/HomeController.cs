using System.Diagnostics;
using GestPro.Data;
using GestPro.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace GestPro.Controllers;

public class HomeController : Controller
{
    private static readonly HashSet<string> AllowedAreas = new(StringComparer.Ordinal)
    {
        "Gestão Financeira & Caixa",
        "Organização de Processos",
        "Planejamento Estratégico",
        "Outro / Desafio Misto"
    };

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
            Name = model.Name.Trim(),
            Email = model.Email.Trim(),
            Phone = model.Phone.Trim(),
            Company = model.Company.Trim(),
            Area = model.Area.Trim(),
            Message = string.IsNullOrWhiteSpace(model.Message) ? null : model.Message.Trim(),
            CreatedAtUtc = DateTime.UtcNow,
            SourceIp = HttpContext.Connection.RemoteIpAddress?.ToString()
        };

        _db.ContactLeads.Add(lead);
        await _db.SaveChangesAsync(cancellationToken);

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
