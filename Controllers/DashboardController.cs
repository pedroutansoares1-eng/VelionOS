using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using GestPro.Data;
using GestPro.Models;

namespace GestPro.Controllers
{
    [Authorize]
    public class DashboardController : Controller
    {
        private readonly AppDbContext _context;

        public DashboardController(AppDbContext context)
        {
            _context = context;
        }

        public async Task<IActionResult> Index()
        {
            var now = DateTime.UtcNow;
            var startOfThisMonth = new DateTime(now.Year, now.Month, 1);
            var endOfThisMonth = startOfThisMonth.AddMonths(1).AddTicks(-1);

            var startOfLastMonth = startOfThisMonth.AddMonths(-1);
            var endOfLastMonth = startOfThisMonth.AddTicks(-1);

            var currentUserId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var isVendedor = User.IsInRole("Vendedor");

            var ordersQuery = _context.Orders
                .Include(o => o.Customer)
                .Include(o => o.User)
                .Include(o => o.Items)
                .AsQueryable();

            if (isVendedor)
            {
                ordersQuery = ordersQuery.Where(o => o.UserId == currentUserId);
            }

            // 1. KPI 1: Total a Receber
            var totalPendingThisMonth = await ordersQuery
                .Where(o => o.Status != "Cancelado")
                .SumAsync(o => (decimal?)(o.TotalAmount - o.AmountPaid)) ?? 0m;

            var totalPendingLastMonth = await ordersQuery
                .Where(o => o.Status != "Cancelado" && o.OrderDate <= endOfLastMonth)
                .SumAsync(o => (decimal?)(o.TotalAmount - o.AmountPaid)) ?? 0m;

            double pendingVarPercentage = totalPendingLastMonth > 0
                ? (double)((totalPendingThisMonth - totalPendingLastMonth) / totalPendingLastMonth * 100)
                : 0.0;

            // 2. KPI 2: Recebido no Mês
            var receivedThisMonth = await _context.FinancialTransactions
                .Where(t => t.Type == "Entrada" && t.Date >= startOfThisMonth && t.Date <= endOfThisMonth)
                .SumAsync(t => (decimal?)t.Amount) ?? 0m;

            var receivedLastMonth = await _context.FinancialTransactions
                .Where(t => t.Type == "Entrada" && t.Date >= startOfLastMonth && t.Date <= endOfLastMonth)
                .SumAsync(t => (decimal?)t.Amount) ?? 0m;

            double receivedVarPercentage = receivedLastMonth > 0
                ? (double)((receivedThisMonth - receivedLastMonth) / receivedLastMonth * 100)
                : (receivedThisMonth > 0 ? 100.0 : 0.0);

            // 3. KPI 3: Pedidos Abertos
            var openOrdersCount = await ordersQuery
                .CountAsync(o => o.Status == "Pendente" || o.Status == "Em produção");

            var openOrdersLastMonth = await ordersQuery
                .CountAsync(o => (o.Status == "Pendente" || o.Status == "Em produção") && o.OrderDate <= endOfLastMonth);

            double openOrdersVarPercentage = openOrdersLastMonth > 0
                ? (double)((openOrdersCount - openOrdersLastMonth) / (double)openOrdersLastMonth * 100)
                : 0.0;

            // 4. KPI 4: Clientes Devedores
            var customers = await _context.Customers
                .Include(c => c.Orders)
                .ToListAsync();

            var debtors = customers.Select(c =>
            {
                var activeOrders = c.Orders.Where(o => o.Status != "Cancelado").ToList();
                var totalSpent = activeOrders.Sum(o => o.TotalAmount);
                var totalPaid = activeOrders.Sum(o => o.AmountPaid);
                var balanceDue = totalSpent - totalPaid;
                var oldestUnpaidDate = activeOrders.Where(o => o.BalanceDue > 0).OrderBy(o => o.OrderDate).Select(o => (DateTime?)o.OrderDate).FirstOrDefault();
                int daysOverdue = oldestUnpaidDate.HasValue ? (now.Date - oldestUnpaidDate.Value.Date).Days : 0;
                double pctPaid = totalSpent > 0 ? (double)(totalPaid / totalSpent * 100) : 0;

                return new DashboardDebtorViewModel
                {
                    CustomerId = c.Id,
                    CustomerName = c.Name,
                    Initials = GetInitials(c.Name),
                    Phone = c.Phone,
                    TotalSpent = totalSpent,
                    TotalPaid = totalPaid,
                    BalanceDue = balanceDue,
                    DaysOverdue = daysOverdue,
                    PctPaid = Math.Min(100, Math.Round(pctPaid, 1))
                };
            })
            .Where(d => d.BalanceDue > 0)
            .OrderByDescending(d => d.BalanceDue)
            .ToList();

            var debtorsCount = debtors.Count;
            var debtorsTotalAmount = debtors.Sum(d => d.BalanceDue);

            // Donut Chart: Orders by Status
            var statusCounts = new
            {
                Pendente = await ordersQuery.CountAsync(o => o.Status == "Pendente"),
                Producao = await ordersQuery.CountAsync(o => o.Status == "Em produção"),
                Pronto = await ordersQuery.CountAsync(o => o.Status == "Pronto"),
                Entregue = await ordersQuery.CountAsync(o => o.Status == "Entregue"),
                Cancelado = await ordersQuery.CountAsync(o => o.Status == "Cancelado")
            };

            // Line/Area Chart: Receita x Despesa (6 months)
            var monthlyFinancialList = new List<object>();
            for (int i = 5; i >= 0; i--)
            {
                var monthStart = new DateTime(now.Year, now.Month, 1).AddMonths(-i);
                var monthEnd = monthStart.AddMonths(1).AddTicks(-1);

                var receita = await _context.FinancialTransactions
                    .Where(t => t.Type == "Entrada" && t.Date >= monthStart && t.Date <= monthEnd)
                    .SumAsync(t => (decimal?)t.Amount) ?? 0m;

                var despesa = await _context.FinancialTransactions
                    .Where(t => t.Type == "Saída" && t.Date >= monthStart && t.Date <= monthEnd)
                    .SumAsync(t => (decimal?)t.Amount) ?? 0m;

                monthlyFinancialList.Add(new
                {
                    Month = monthStart.ToString("MMM", new CultureInfo("pt-BR")),
                    Receita = receita,
                    Despesa = despesa
                });
            }

            // Top 5 Clientes
            var topCustomers = await _context.Customers
                .Include(c => c.Orders)
                .Select(c => new
                {
                    Name = c.Name,
                    Initials = GetInitials(c.Name),
                    TotalSpent = c.Orders.Where(o => o.Status != "Cancelado").Sum(o => o.TotalAmount)
                })
                .Where(c => c.TotalSpent > 0)
                .OrderByDescending(c => c.TotalSpent)
                .Take(5)
                .ToListAsync();

            var maxTopSpent = topCustomers.Any() ? topCustomers.Max(c => c.TotalSpent) : 1m;

            // Recent Orders (Take 6)
            var recentOrders = await ordersQuery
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
                    Time = "Hoje"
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
                    Time = "Agora"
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

            ViewBag.DebtorsList = debtors;
            ViewBag.RecentOrders = recentOrders;

            ViewBag.TopCustomersList = topCustomers.Select(c => new
            {
                c.Name,
                c.Initials,
                c.TotalSpent,
                Percentage = Math.Round((double)(c.TotalSpent / maxTopSpent * 100), 1)
            }).ToList();

            var jsonOptions = new JsonSerializerOptions
            {
                Encoder = JavaScriptEncoder.Default
            };
            ViewBag.StatusCountsJson = JsonSerializer.Serialize(statusCounts, jsonOptions);
            ViewBag.MonthlyFinancialJson = JsonSerializer.Serialize(monthlyFinancialList, jsonOptions);
            ViewBag.Notifications = notifications;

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
            var currentUserId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            if (User.IsInRole("Vendedor") && order.UserId != currentUserId)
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
    }
}
