using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GestPro.Controllers;

/// <summary>
/// Portal do cliente: visão executiva, projetos, documentos, consultoria e dossiê.
/// </summary>
/// <remarks>
/// Camada aditiva sobre o Vélion OS. Não substitui o <see cref="DashboardController"/>:
/// o painel operacional (clientes, pedidos, financeiro) continua em <c>/Dashboard</c>
/// e este portal entrega a leitura de governança do cliente.
/// </remarks>
[Authorize]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public class PortalController : Controller
{
    [HttpGet]
    [Route("portal")]
    public IActionResult Index()
    {
        ViewData["Title"] = "Visão Geral";
        ViewData["PortalNav"] = "overview";
        return View();
    }

    [HttpGet]
    [Route("portal/projetos")]
    public IActionResult Projects()
    {
        ViewData["Title"] = "Projetos & Ações";
        ViewData["PortalNav"] = "projects";
        return View();
    }

    [HttpGet]
    [Route("portal/documentos")]
    public IActionResult Documents()
    {
        ViewData["Title"] = "Relatórios & Documentos";
        ViewData["PortalNav"] = "documents";
        return View();
    }

    [HttpGet]
    [Route("portal/consultoria")]
    public IActionResult Consulting()
    {
        ViewData["Title"] = "Consultoria Direta";
        ViewData["PortalNav"] = "consulting";
        return View();
    }

    [HttpGet]
    [Route("portal/dossie")]
    public IActionResult Dossier()
    {
        ViewData["Title"] = "Dossiê Executivo";
        ViewData["PortalNav"] = "dossier";
        return View();
    }
}
