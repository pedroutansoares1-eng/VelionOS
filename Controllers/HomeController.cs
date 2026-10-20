using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using GestPro.Models;

namespace GestPro.Controllers;

public class HomeController : Controller
{
    public IActionResult Index()
    {
        return View();
    }

    public IActionResult Privacy()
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
