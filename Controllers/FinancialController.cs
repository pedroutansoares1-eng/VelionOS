using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using GestPro.Data;
using GestPro.Models;
using GestPro.Services;

namespace GestPro.Controllers
{
    [Authorize]
    public class FinancialController : Controller
    {
        private readonly AppDbContext _context;
        private readonly IUserContext _userContext;

        public FinancialController(AppDbContext context, IUserContext userContext)
        {
            _context = context;
            _userContext = userContext;
        }

        // Whitelist dos valores aceitos no formulário de lançamento manual: sem
        // elas, Type/Category aceitariam qualquer texto e quebrariam os totais
        // do dashboard (que agrupam por esses valores).
        private static readonly HashSet<string> AllowedTransactionTypes =
            new(StringComparer.Ordinal) { Statuses.Entrada, Statuses.Saída };

        private static readonly HashSet<string> AllowedTransactionCategories =
            new(StringComparer.Ordinal) { "Vendas", "Suprimentos", "Aluguel", "Salários", "Serviços", "Outros" };

        // Mesma razão do paymentMethod: texto livre de AddPayment ia cru para a
        // Description/Notes do lançamento, sem catálogo para filtrar a tela.
        private static readonly HashSet<string> AllowedPaymentMethods =
            new(StringComparer.Ordinal) { "Dinheiro", "Cartão", "Pix", "Boleto", "Transferência" };

        // O <select> de Details envia valores longos ("Cartão de Crédito", "Boleto
        // Bancário", "Transferência Bancária"): aceita tudo o que começa com o
        // nome canônico e grava o canônico, para o catálogo ficar filtrável.
        private static string? NormalizarMetodo(string? metodo) =>
            AllowedPaymentMethods.FirstOrDefault(p =>
                metodo == p || (metodo != null && metodo.StartsWith(p + ' ', StringComparison.Ordinal)));

        // Cash flow overview & transaction list
        public async Task<IActionResult> Index(string? period, string? type, DateTime? startDate, DateTime? endDate, int pagina = 1)
        {
            var now = DateTime.UtcNow;
            DateTime start = startDate ?? new DateTime(now.Year, now.Month, 1);
            DateTime end = endDate ?? now;

            if (!string.IsNullOrEmpty(period))
            {
                switch (period.ToLower())
                {
                    case "day":
                    case "dia":
                        start = now.Date;
                        end = now.Date.AddDays(1).AddTicks(-1);
                        break;
                    case "week":
                    case "semana":
                        start = now.Date.AddDays(-(int)now.DayOfWeek);
                        end = start.AddDays(7).AddTicks(-1);
                        break;
                    case "month":
                    case "mes":
                        start = new DateTime(now.Year, now.Month, 1);
                        end = start.AddMonths(1).AddTicks(-1);
                        break;
                    case "year":
                    case "ano":
                        start = new DateTime(now.Year, 1, 1);
                        end = new DateTime(now.Year, 12, 31, 23, 59, 59);
                        break;
                }
            }

            var query = _context.FinancialTransactions
                .Include(t => t.Order)
                .Include(t => t.Customer)
                .Where(t => t.Date >= start && t.Date <= end)
                .AsQueryable();

            if (_userContext.EhVendedor)
            {
                query = query.Where(t => t.Order != null && t.Order.UserId == _userContext.UserId);
            }

            if (!string.IsNullOrEmpty(type))
            {
                query = query.Where(t => t.Type == type);
            }

            // Totais calculados sobre TODA a consulta filtrada (SumAsync no
            // banco), antes da paginação — senão mostrariam só a página atual.
            var totalEntradas = await query.Where(t => t.Type == Statuses.Entrada).SumAsync(t => t.Amount);
            var totalSaidas = await query.Where(t => t.Type == Statuses.Saída).SumAsync(t => t.Amount);
            var saldo = totalEntradas - totalSaidas;

            if (pagina < 1) pagina = 1;
            const int tamanho = 20;
            var totalLinhas = await query.CountAsync();
            var transactions = await query
                .OrderByDescending(t => t.Date)
                .Skip((pagina - 1) * tamanho)
                .Take(tamanho)
                .ToListAsync();

            ViewBag.Period = period ?? "month";
            ViewBag.Type = type;
            ViewBag.StartDate = start.ToString("yyyy-MM-dd");
            ViewBag.EndDate = end.ToString("yyyy-MM-dd");
            ViewBag.TotalEntradas = totalEntradas;
            ViewBag.TotalSaidas = totalSaidas;
            ViewBag.Saldo = saldo;
            ViewBag.Pagina = pagina;
            ViewBag.Total = totalLinhas;
            ViewBag.Tamanho = tamanho;

            return View(transactions);
        }

        // Debtors List screen (Clientes Devedores)
        public async Task<IActionResult> Debtors()
        {
            // Agregação no banco (GROUP BY): antes a tela carregava todos os
            // clientes com todos os seus pedidos e somava em memória.
            var debtorsList = await DebtorQueries.Debtors(
                    _context, _userContext.EhVendedor ? _userContext.UserId : null)
                .Select(d => new CustomerDebtorViewModel
                {
                    CustomerId = d.CustomerId,
                    CustomerName = d.CustomerName,
                    Phone = d.Phone,
                    Email = d.Email,
                    TotalSpent = d.TotalSpent,
                    TotalPaid = d.TotalPaid,
                    BalanceDue = d.BalanceDue,
                    UnpaidOrdersCount = d.UnpaidOrdersCount
                })
                .ToListAsync();

            ViewBag.TotalDebt = debtorsList.Sum(d => d.BalanceDue);
            return View(debtorsList);
        }

        // Add payment to an order (Baixa de Pagamento)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddPayment(int orderId, decimal amount, string paymentMethod, string? notes)
        {
            var order = await _context.Orders
                .Include(o => o.Customer)
                .FirstOrDefaultAsync(o => o.Id == orderId);

            if (order == null) return NotFound();

            if (_userContext.EhVendedor && order.UserId != _userContext.UserId)
            {
                return Forbid();
            }

            if (order.Status == OrderStatus.Cancelado)
            {
                TempData["ErrorMessage"] = "Não é possível registrar pagamento para um pedido cancelado.";
                return RedirectToAction("Details", "Orders", new { id = orderId });
            }

            if (amount <= 0)
            {
                TempData["ErrorMessage"] = "O valor do pagamento deve ser maior que zero.";
                return RedirectToAction("Details", "Orders", new { id = orderId });
            }

            if (amount > order.BalanceDue)
            {
                TempData["ErrorMessage"] = $"O valor do pagamento (R$ {amount:N2}) não pode exceder o saldo devedor (R$ {order.BalanceDue:N2}).";
                return RedirectToAction("Details", "Orders", new { id = orderId });
            }

            // Mesma disciplina de Type/Category no CreateTransaction: o método de
            // pagamento não pode vir como texto livre do formulário.
            var metodoCanônico = NormalizarMetodo(paymentMethod);
            if (metodoCanônico == null)
            {
                TempData["ErrorMessage"] = "Método de pagamento inválido.";
                return RedirectToAction("Details", "Orders", new { id = orderId });
            }

            var payment = new Payment
            {
                OrderId = orderId,
                Amount = amount,
                Date = DateTime.UtcNow,
                PaymentMethod = metodoCanônico,
                Notes = notes
            };

            var transaction = new FinancialTransaction
            {
                Description = $"Pagamento recebido - {order.OrderNumber} ({metodoCanônico})",
                Type = Statuses.Entrada,
                Category = "Vendas",
                Amount = amount,
                Date = DateTime.UtcNow,
                OrderId = orderId,
                CustomerId = order.CustomerId,
                Notes = notes
            };

            await using (var tx = await _context.Database.BeginTransactionAsync())
            {
                // Incremento atomico: duas pagamentos simultaneos nao podem sobrescrever
                // o valor um do outro nem ultrapassar o total do pedido.
                var updated = await _context.Orders
                    .Where(o => o.Id == orderId
                        && o.Status != OrderStatus.Cancelado
                        && o.AmountPaid + amount <= o.TotalAmount)
                    .ExecuteUpdateAsync(s => s.SetProperty(o => o.AmountPaid, o => o.AmountPaid + amount));

                if (updated == 0)
                {
                    await tx.RollbackAsync();
                    var cancelado = await _context.Orders
                        .AnyAsync(o => o.Id == orderId && o.Status == OrderStatus.Cancelado);
                    TempData["ErrorMessage"] = cancelado
                        ? "Não foi possível registrar o pagamento: o pedido foi cancelado."
                        : "Não foi possível registrar o pagamento: saldo insuficiente ou concorrência.";
                    return RedirectToAction("Details", "Orders", new { id = orderId });
                }

                _context.Payments.Add(payment);
                _context.FinancialTransactions.Add(transaction);
                await _context.SaveChangesAsync();
                await tx.CommitAsync();
            }

            TempData["SuccessMessage"] = $"Pagamento de R$ {amount:N2} registrado com sucesso!";
            return RedirectToAction("Details", "Orders", new { id = orderId });
        }

        // Manual financial entry/expense creation
        [HttpGet]
        public async Task<IActionResult> CreateTransaction()
        {
            ViewBag.Customers = await CustomerOptions.BuildAsync(_context);
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateTransaction(FinancialTransaction transaction)
        {
            // Whitelist dos campos controlados pelo formulário: sem isso o model
            // binder aceitaria a entidade inteira (Id, OrderId arbitrário) e
            // Type/Category como texto livre, permitindo injetar lançamentos
            // inconsistentes ou amarrados a pedidos de terceiros.
            if (transaction.Id != 0)
                ModelState.AddModelError(string.Empty, "Lançamento inválido.");

            if (!AllowedTransactionTypes.Contains(transaction.Type))
                ModelState.AddModelError(nameof(transaction.Type), "Tipo inválido.");

            if (!AllowedTransactionCategories.Contains(transaction.Category))
                ModelState.AddModelError(nameof(transaction.Category), "Categoria inválida.");

            // Lançamento manual não se vincula a um pedido: esse vínculo é feito
            // pelo fluxo de baixa de pagamento, que valida o dono do pedido.
            transaction.OrderId = null;

            if (ModelState.IsValid)
            {
                transaction.Date = DateTime.UtcNow;
                _context.FinancialTransactions.Add(transaction);
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = "Lançamento financeiro registrado com sucesso!";
                return RedirectToAction(nameof(Index));
            }

            ViewBag.Customers = await CustomerOptions.BuildAsync(_context, transaction.CustomerId);
            return View(transaction);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> DeleteTransaction(int id)
        {
            var transaction = await _context.FinancialTransactions.FindAsync(id);
            if (transaction == null)
            {
                TempData["ErrorMessage"] = "Lançamento não encontrado.";
                return RedirectToAction(nameof(Index));
            }

            // Lançamentos originados de baixa de pagamento mantêm vínculo com
            // OrderId; excluí-los isoladamente dessincronizaria Orders.AmountPaid.
            if (transaction.OrderId.HasValue)
            {
                TempData["ErrorMessage"] = "Não é possível excluir um lançamento vinculado a pagamento de pedido.";
                return RedirectToAction(nameof(Index));
            }

            _context.FinancialTransactions.Remove(transaction);
            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = "Lançamento excluído com sucesso!";
            return RedirectToAction(nameof(Index));
        }
    }

    public class CustomerDebtorViewModel
    {
        public int CustomerId { get; set; }
        public string CustomerName { get; set; } = string.Empty;
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public decimal TotalSpent { get; set; }
        public decimal TotalPaid { get; set; }
        public decimal BalanceDue { get; set; }
        public int UnpaidOrdersCount { get; set; }
    }
}
