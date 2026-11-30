using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using GestPro.Data;
using GestPro.Models;
using GestPro.Services;
using GestPro.ViewModels;

namespace GestPro.Controllers
{
    [Authorize]
    public class DashboardController : Controller
    {
        private readonly AppDbContext _context;
        private readonly IUserContext _userContext;

        // Uma instância por app: JsonSerializerOptions é caro de recriar por request.
        private static readonly System.Text.Json.JsonSerializerOptions StatusJsonOptions = new()
        {
            Encoder = JavaScriptEncoder.Default
        };

        public DashboardController(AppDbContext context, IUserContext userContext)
        {
            _context = context;
            _userContext = userContext;
        }

        public async Task<IActionResult> Index()
        {
            var now = DateTime.UtcNow;
            var startOfThisMonth = new DateTime(now.Year, now.Month, 1);
            var endOfThisMonth = startOfThisMonth.AddMonths(1).AddTicks(-1);

            var startOfLastMonth = startOfThisMonth.AddMonths(-1);
            var endOfLastMonth = startOfThisMonth.AddTicks(-1);

            // Consulta base sem Include: as KPIs e os gráficos agregam no banco e
            // não usam as navegações. Sem isso, cada KPI carregava cliente,
            // vendedor e itens de todos os pedidos para depois jogar tudo fora na
            // hora de somar. Os Includes ficam só em quem realmente renderiza
            // linhas (pedidos recentes).
            var ordersQuery = _context.Orders.AsNoTracking().AsQueryable();

            if (_userContext.EhVendedor)
            {
                ordersQuery = ordersQuery.Where(o => o.UserId == _userContext.UserId);
            }
            int? sellerId = _userContext.EhVendedor ? _userContext.UserId : null;

            // Donut Chart: contagem por status em uma única agregação (antes eram
            // cinco COUNT separados) — e reaproveitada pelo KPI 3.
            var statusGroups = await ordersQuery
                .GroupBy(o => o.Status)
                .Select(g => new { Status = g.Key, Count = g.Count() })
                .ToListAsync();

            int CountOf(string status) =>
                statusGroups.FirstOrDefault(g => g.Status == status)?.Count ?? 0;

            // Série do gráfico montada a partir do catálogo: enquanto a lista era
            // escrita à mão na view, "Concluído" ficou de fora e o pedido concluído
            // desaparecia do gráfico. Com o catálogo como fonte, um status novo
            // aparece aqui sozinho.
            var statusSeries = OrderStatus.Todos
                .Select(status => new { rotulo = status, valor = CountOf(status) })
                .ToList();

            // 1. KPI 1: Total a Receber
            var totalPendingThisMonth = await ordersQuery
                .Where(o => o.Status != OrderStatus.Cancelado)
                .SumAsync(o => (decimal?)(o.TotalAmount - o.AmountPaid)) ?? 0m;

            var totalPendingLastMonth = await ordersQuery
                .Where(o => o.Status != OrderStatus.Cancelado && o.OrderDate <= endOfLastMonth)
                .SumAsync(o => (decimal?)(o.TotalAmount - o.AmountPaid)) ?? 0m;

            double pendingVarPercentage = totalPendingLastMonth > 0
                ? (double)((totalPendingThisMonth - totalPendingLastMonth) / totalPendingLastMonth * 100)
                : 0.0;

            // 2. KPI 2: Recebido no Mês
            var receivedTransactions = _context.FinancialTransactions.AsNoTracking().AsQueryable();
            if (sellerId.HasValue)
            {
                receivedTransactions = receivedTransactions.Where(t => t.Order != null && t.Order.UserId == sellerId.Value);
            }

            var receivedThisMonth = await receivedTransactions
                .Where(t => t.Type == "Entrada" && t.Date >= startOfThisMonth && t.Date <= endOfThisMonth)
                .SumAsync(t => (decimal?)t.Amount) ?? 0m;

            var receivedLastMonth = await receivedTransactions
                .Where(t => t.Type == "Entrada" && t.Date >= startOfLastMonth && t.Date <= endOfLastMonth)
                .SumAsync(t => (decimal?)t.Amount) ?? 0m;

            double receivedVarPercentage = receivedLastMonth > 0
                ? (double)((receivedThisMonth - receivedLastMonth) / receivedLastMonth * 100)
                : (receivedThisMonth > 0 ? 100.0 : 0.0);

            // 3. KPI 3: Pedidos Abertos — pendente + em produção, na mesma definição
            // usada pela comparação com o mês passado logo abaixo.
            var openOrdersCount = CountOf(OrderStatus.Pendente) + CountOf(OrderStatus.EmProducao);

            var openOrdersLastMonth = await ordersQuery
                .CountAsync(o => (o.Status == OrderStatus.Pendente || o.Status == OrderStatus.EmProducao) && o.OrderDate <= endOfLastMonth);

            double openOrdersVarPercentage = openOrdersLastMonth > 0
                ? (double)((openOrdersCount - openOrdersLastMonth) / (double)openOrdersLastMonth * 100)
                : 0.0;

            // 4. KPI 4: Clientes Devedores — agregado no banco (GROUP BY), em vez
            // de carregar todos os clientes com todos os seus pedidos e somar em
            // memória.
            var debtors = await DebtorQueries.Debtors(_context, sellerId).ToListAsync();

            var debtorsList = debtors.Select(d =>
            {
                int daysOverdue = d.OldestUnpaidDate.HasValue
                    ? (now.Date - d.OldestUnpaidDate.Value.Date).Days
                    : 0;
                double pctPaid = d.TotalSpent > 0 ? (double)(d.TotalPaid / d.TotalSpent * 100) : 0;

                return new DashboardDebtorViewModel
                {
                    CustomerId = d.CustomerId,
                    CustomerName = d.CustomerName,
                    Initials = GetInitials(d.CustomerName),
                    Phone = d.Phone,
                    TotalSpent = d.TotalSpent,
                    TotalPaid = d.TotalPaid,
                    BalanceDue = d.BalanceDue,
                    DaysOverdue = daysOverdue,
                    PctPaid = Math.Min(100, Math.Round(pctPaid, 1))
                };
            })
            .ToList();

            var debtorsCount = debtorsList.Count;
            var debtorsTotalAmount = debtorsList.Sum(d => d.BalanceDue);

            // Line/Area Chart: Receita x Despesa (6 months) — uma agregação por
            // ano/mês/tipo no banco no lugar de doze consultas dentro do laço.
            var chartStart = new DateTime(now.Year, now.Month, 1).AddMonths(-5);
            var monthlyTransactions = _context.FinancialTransactions
                .AsNoTracking()
                .Where(t => t.Date >= chartStart && t.Date <= endOfThisMonth)
                .AsQueryable();
            if (sellerId.HasValue)
            {
                monthlyTransactions = monthlyTransactions.Where(t => t.Order != null && t.Order.UserId == sellerId.Value);
            }

            var monthlyTotals = await monthlyTransactions
                .GroupBy(t => new { t.Date.Year, t.Date.Month, t.Type })
                .Select(g => new { g.Key.Year, g.Key.Month, g.Key.Type, Total = g.Sum(t => t.Amount) })
                .ToListAsync();

            var monthlyFinancialList = new List<object>();
            for (int i = 5; i >= 0; i--)
            {
                var monthStart = new DateTime(now.Year, now.Month, 1).AddMonths(-i);

                decimal MonthTotal(string type) => monthlyTotals
                    .FirstOrDefault(m => m.Year == monthStart.Year && m.Month == monthStart.Month && m.Type == type)
                    ?.Total ?? 0m;

                monthlyFinancialList.Add(new
                {
                    Month = monthStart.ToString("MMM", new CultureInfo("pt-BR")),
                    Receita = MonthTotal("Entrada"),
                    Despesa = MonthTotal("Saída")
                });
            }

            // Top 5 Clientes (o Include anterior era inútil: a projeção vira
            // subconsulta no banco e o Include é descartado pelo EF).
            var topCustomers = await _context.Customers
                .AsNoTracking()
                .Select(c => new
                {
                    Name = c.Name,
                    Initials = GetInitials(c.Name),
                    TotalSpent = c.Orders
                        .Where(o => o.Status != OrderStatus.Cancelado && (!sellerId.HasValue || o.UserId == sellerId))
                        .Sum(o => o.TotalAmount)
                })
                .Where(c => c.TotalSpent > 0)
                .OrderByDescending(c => c.TotalSpent)
                .Take(5)
                .ToListAsync();

            var maxTopSpent = topCustomers.Any() ? topCustomers.Max(c => c.TotalSpent) : 1m;

            ViewBag.QuickPayOrders = await ordersQuery
                .Where(o => o.Status != OrderStatus.Cancelado && o.TotalAmount > o.AmountPaid)
                .OrderBy(o => o.OrderNumber)
                .Select(o => new DashboardOrderPaymentOption
                {
                    OrderId = o.Id,
                    OrderNumber = o.OrderNumber,
                    CustomerId = o.CustomerId,
                    CustomerName = o.Customer != null ? o.Customer.Name : string.Empty,
                    BalanceDue = o.TotalAmount - o.AmountPaid
                })
                .ToListAsync();

            // Recent Orders (Take 6) — aqui os Includes são necessários: a view
            // renderiza cliente, vendedor e itens de cada linha.
            var recentOrders = await ordersQuery
                .Include(o => o.Customer)
                .Include(o => o.User)
                .Include(o => o.Items)
                .OrderByDescending(o => o.OrderDate)
                .Take(6)
                .ToListAsync();

            // Notifications dropdown list
            var notifications = new List<DashboardNotificationViewModel>();
            if (debtorsCount > 0)
            {
                notifications.Add(new DashboardNotificationViewModel
                {
                    Icon = "fa-triangle-exclamation",
                    Color = "text-danger",
                    Title = $"{debtorsCount} clientes com pendências",
                    Message = $"Total de R$ {debtorsTotalAmount:N2} a ser cobrado.",
                    Time = "Hoje",
                    Url = Url.Action("Index", "Dashboard") + "#debtors"
                });
            }
            if (openOrdersCount > 0)
            {
                notifications.Add(new DashboardNotificationViewModel
                {
                    Icon = "fa-box-open",
                    Color = "text-primary",
                    Title = $"{openOrdersCount} pedidos em aberto",
                    Message = "Aguardando produção/entrega.",
                    Time = "Agora",
                    Url = Url.Action("Index", "Orders")
                });
            }

            // Pass Data to ViewBag
            ViewBag.TotalPendingThisMonth = totalPendingThisMonth;
            ViewBag.PendingVarPercentage = pendingVarPercentage;

            ViewBag.ReceivedThisMonth = receivedThisMonth;
            ViewBag.ReceivedVarPercentage = receivedVarPercentage;

            ViewBag.OpenOrdersCount = openOrdersCount;
            ViewBag.OpenOrdersVarPercentage = openOrdersVarPercentage;

            ViewBag.DebtorsCount = debtorsCount;
            ViewBag.DebtorsTotalAmount = debtorsTotalAmount;

            ViewBag.DebtorsList = debtorsList;
            ViewBag.RecentOrders = recentOrders;

            ViewBag.TopCustomersList = topCustomers.Select(c => new
            {
                c.Name,
                c.Initials,
                c.TotalSpent,
                Percentage = Math.Round((double)(c.TotalSpent / maxTopSpent * 100), 1)
            }).ToList();

            // Options compartilhadas: criação por request acarretava custo real na god method.
            ViewBag.StatusSeriesJson = JsonSerializer.Serialize(statusSeries, StatusJsonOptions);
            ViewBag.MonthlyFinancialJson = JsonSerializer.Serialize(monthlyFinancialList, StatusJsonOptions);
            ViewBag.Notifications = notifications;
            ViewBag.IsSeller = _userContext.EhVendedor;

            return View();
        }

        [HttpGet]
        public async Task<IActionResult> GetOrderDetailsJson(int id)
        {
            var order = await _context.Orders
                .Include(o => o.Customer)
                .Include(o => o.User)
                .Include(o => o.Items)
                .Include(o => o.Payments)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (order == null) return NotFound();

            // Mesma regra de posse aplicada em OrdersController.Details/Edit/Delete.
            if (_userContext.EhVendedor && order.UserId != _userContext.UserId)
            {
                return Forbid();
            }

            return Json(new
            {
                id = order.Id,
                orderNumber = order.OrderNumber,
                customerName = order.Customer?.Name,
                phone = order.Customer?.Phone,
                email = order.Customer?.Email,
                sellerName = order.User?.FullName,
                date = order.OrderDate.ToString("dd/MM/yyyy HH:mm"),
                status = order.Status,
                totalAmount = order.TotalAmount,
                amountPaid = order.AmountPaid,
                balanceDue = order.BalanceDue,
                observations = order.Observations,
                items = order.Items.Select(i => new
                {
                    description = i.Description,
                    quantity = i.Quantity,
                    unitPrice = i.UnitPrice,
                    totalPrice = i.TotalPrice
                }),
                payments = order.Payments.Select(p => new
                {
                    date = p.Date.ToString("dd/MM/yyyy HH:mm"),
                    method = p.PaymentMethod,
                    amount = p.Amount
                })
            });
        }

        private static string GetInitials(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "US";
            var parts = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1) return parts[0][0].ToString().ToUpper();
            return $"{parts[0][0]}{parts[^1][0]}".ToUpper();
        }
    }

    public class DashboardDebtorViewModel
    {
        public int CustomerId { get; set; }
        public string CustomerName { get; set; } = string.Empty;
        public string Initials { get; set; } = string.Empty;
        public string? Phone { get; set; }
        public decimal TotalSpent { get; set; }
        public decimal TotalPaid { get; set; }
        public decimal BalanceDue { get; set; }
        public int DaysOverdue { get; set; }
        public double PctPaid { get; set; }
    }

    public class DashboardNotificationViewModel
    {
        public string Icon { get; set; } = string.Empty;
        public string Color { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string Time { get; set; } = string.Empty;
        public string? Url { get; set; }
    }

    public class DashboardOrderPaymentOption
    {
        public int OrderId { get; set; }
        public string OrderNumber { get; set; } = string.Empty;
        public int CustomerId { get; set; }
        public string CustomerName { get; set; } = string.Empty;
        public decimal BalanceDue { get; set; }
    }
}
