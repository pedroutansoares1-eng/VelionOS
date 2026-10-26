using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using System.Security.Claims;
using GestPro.Data;
using GestPro.Extensions;
using GestPro.Models;
using GestPro.Services;

namespace GestPro.Controllers
{
    [Authorize]
    public class NotasFiscaisController : Controller
    {
        private readonly AppDbContext _context;
        private readonly INotaFiscalEmissorService _emissor;
        private readonly ILogger<NotasFiscaisController> _logger;
        public NotasFiscaisController(AppDbContext context, INotaFiscalEmissorService emissor, ILogger<NotasFiscaisController> logger)
        { _context = context; _emissor = emissor; _logger = logger; }

        private int? CurrentUserId => User.GetUserId();
        private bool IsVendedor => User.IsInRole("Vendedor");

        /// <summary>
        /// Vendedor só enxerga notas emitidas a partir dos próprios pedidos.
        /// Admin enxerga todas. Mantido em um único ponto para Index/Details/Danfe.
        /// </summary>
        private IQueryable<NotaFiscal> ScopedNotas()
        {
            var query = _context.NotasFiscais.AsQueryable();
            if (IsVendedor)
            {
                var userId = CurrentUserId;
                query = query.Where(n => n.Pedido != null && n.Pedido.UserId == userId);
            }
            return query;
        }

        public async Task<IActionResult> Index(string? numero, string? cliente, DateTime? inicio, DateTime? fim, string? status, int pagina = 1)
        {
            if (CurrentUserId is null) return RedirectToAction("Login", "Account");
            var query = ScopedNotas().Include(n => n.Cliente).AsQueryable();
            if (int.TryParse(numero, out var n)) query = query.Where(x => x.Numero == n);
            if (!string.IsNullOrWhiteSpace(cliente)) query = query.Where(x => x.Cliente.Name.Contains(cliente));
            if (inicio.HasValue) query = query.Where(x => x.DataEmissao >= inicio.Value.ToUniversalTime());
            if (fim.HasValue) query = query.Where(x => x.DataEmissao < fim.Value.Date.AddDays(1).ToUniversalTime());
            if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
            if (pagina < 1) pagina = 1;
            const int tamanho = 20;
            ViewBag.Pagina = pagina;
            ViewBag.Total = await query.CountAsync();
            return View(await query.OrderByDescending(x => x.DataEmissao).Skip((pagina - 1) * tamanho).Take(tamanho).ToListAsync());
        }

        public async Task<IActionResult> Details(int id)
        {
            if (CurrentUserId is null) return RedirectToAction("Login", "Account");
            var nf = await ScopedNotas()
                .Include(n => n.Cliente)
                .Include(n => n.Pedido).ThenInclude(o => o!.Items)
                .SingleOrDefaultAsync(n => n.Id == id);
            if (nf == null) return NotFound();
            return View(nf);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Admin,Vendedor")]
        public async Task<IActionResult> Emitir(int pedidoId)
        {
            try
            {
                // Um vendedor não pode faturar pedido de outro vendedor.
                if (CurrentUserId is null) return RedirectToAction("Login", "Account");
                if (IsVendedor)
                {
                    var owned = await _context.Orders.AnyAsync(o => o.Id == pedidoId && o.UserId == CurrentUserId);
                    if (!owned)
                    {
                        TempData["ErrorMessage"] = "Você não tem permissão para emitir nota fiscal deste pedido.";
                        return RedirectToAction(nameof(Index));
                    }
                }

                await _emissor.EmitirAsync(pedidoId);
                _logger.LogInformation("Nota fiscal emitida para o pedido {PedidoId} por {UserId}", pedidoId, CurrentUserId);
                TempData["SuccessMessage"] = "Nota fiscal emitida com sucesso.";
            }
            catch (InvalidOperationException ex)
            {
                TempData["ErrorMessage"] = ex.Message;
            }
            catch (Exception ex)
            {
                // Loga a exceção completa (com stack trace): antes o catch genérico
                // registrava só o id do pedido e o incidente ficava indiagnosticável.
                _logger.LogError(ex, "Falha ao emitir NF para o pedido {PedidoId}", pedidoId);
                TempData["ErrorMessage"] = "Não foi possível emitir a nota fiscal. Tente novamente.";
            }
            return RedirectToAction(nameof(Index));
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Admin")]
        public async Task<IActionResult> Cancelar(int id, string justificativa)
        {
            if (CurrentUserId is null) return RedirectToAction("Login", "Account");
            var nf = await _context.NotasFiscais.FindAsync(id);
            if (nf == null) return NotFound();
            if (nf.Status == "Cancelada") { TempData["ErrorMessage"] = "A nota já está cancelada."; return RedirectToAction(nameof(Details), new { id }); }
            if (string.IsNullOrWhiteSpace(justificativa) || justificativa.Length < 10) { TempData["ErrorMessage"] = "Informe uma justificativa com pelo menos 10 caracteres."; return RedirectToAction(nameof(Details), new { id }); }
            nf.Status = "Cancelada"; nf.DataCancelamento = DateTime.UtcNow; nf.CanceladoPorId = CurrentUserId; nf.JustificativaCancelamento = justificativa;
            _logger.LogInformation("Nota fiscal {NFId} cancelada por {UserId}. Justificativa: {Justificativa}", id, CurrentUserId, justificativa);
            await _context.SaveChangesAsync(); return RedirectToAction(nameof(Details), new { id });
        }

        public async Task<IActionResult> Danfe(int id)
        {
            if (CurrentUserId is null) return RedirectToAction("Login", "Account");
            var nf = await ScopedNotas()
                .Include(n => n.Cliente)
                .Include(n => n.Pedido).ThenInclude(o => o!.Items)
                .SingleOrDefaultAsync(n => n.Id == id);
            if (nf == null || nf.Pedido == null) return NotFound();
            var pdf = Document.Create(doc => doc.Page(page => { page.Size(PageSizes.A4); page.Margin(30); page.DefaultTextStyle(x => x.FontFamily("Lato").FontSize(10)); page.Header().Column(c => { c.Item().Text("GestPro - DANFE SIMPLIFICADO").FontSize(18).Bold(); c.Item().Text($"NF {nf.Numero} | Série {nf.Serie} | {nf.Status}"); c.Item().Text($"Chave de acesso: {nf.ChaveAcesso}"); }); page.Content().Column(c => { c.Item().PaddingVertical(10).Text($"Destinatário: {nf.Cliente.Name} | CPF/CNPJ: {nf.Cliente.CpfCnpj ?? "N/A"}"); c.Item().Table(t => { t.ColumnsDefinition(cols => { cols.RelativeColumn(4); cols.RelativeColumn(1); cols.RelativeColumn(2); cols.RelativeColumn(2); }); t.Header(h => { h.Cell().Text("Descrição").Bold(); h.Cell().Text("Qtd").Bold(); h.Cell().Text("Unitário").Bold(); h.Cell().Text("Total").Bold(); }); foreach (var item in nf.Pedido.Items) { t.Cell().Text(item.Description); t.Cell().Text(item.Quantity.ToString()); t.Cell().Text($"R$ {item.UnitPrice:N2}"); t.Cell().Text($"R$ {item.TotalPrice:N2}"); } }); c.Item().PaddingTop(15).AlignRight().Column(x => { x.Item().Text($"Valor total: R$ {nf.ValorTotal:N2}").Bold(); x.Item().Text($"ICMS: R$ {nf.ValorICMS:N2}"); x.Item().Text($"IPI: R$ {nf.ValorIPI:N2}"); x.Item().Text($"PIS: R$ {nf.ValorPIS:N2}"); x.Item().Text($"COFINS: R$ {nf.ValorCOFINS:N2}"); }); }); page.Footer().AlignCenter().Text("Documento interno simplificado - futura integração SEFAZ/NF-e via certificado digital A1"); })).GeneratePdf();
            return File(pdf, "application/pdf", $"DANFE-{nf.Numero}.pdf");
        }
    }
}
