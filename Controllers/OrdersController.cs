using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using GestPro.Data;
using GestPro.Models;
using GestPro.ViewModels;

namespace GestPro.Controllers
{
    [Authorize]
    public class OrdersController : Controller
    {
        private readonly AppDbContext _context;

        public OrdersController(AppDbContext context)
        {
            _context = context;
        }

        public async Task<IActionResult> Index(int? customerId, string? status, DateTime? startDate, DateTime? endDate, string? search)
        {
            var query = _context.Orders
                .Include(o => o.Customer)
                .Include(o => o.User)
                .Include(o => o.Items)
                .AsQueryable();

            // Role filter: Vendedor only views their own orders unless Admin
            var currentUserId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var isVendedor = User.IsInRole("Vendedor");

            if (isVendedor)
            {
                query = query.Where(o => o.UserId == currentUserId);
            }

            if (customerId.HasValue && customerId > 0)
            {
                query = query.Where(o => o.CustomerId == customerId);
            }

            if (!string.IsNullOrWhiteSpace(status))
            {
                query = query.Where(o => o.Status == status);
            }

            if (startDate.HasValue)
            {
                query = query.Where(o => o.OrderDate.Date >= startDate.Value.Date);
            }

            if (endDate.HasValue)
            {
                query = query.Where(o => o.OrderDate.Date <= endDate.Value.Date);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                search = search.Trim().ToLower();
                query = query.Where(o => o.OrderNumber.ToLower().Contains(search) ||
                                         o.Customer!.Name.ToLower().Contains(search));
            }

            ViewBag.Customers = new SelectList(await _context.Customers.OrderBy(c => c.Name).ToListAsync(), "Id", "Name", customerId);
            ViewBag.CurrentStatus = status;
            ViewBag.StartDate = startDate?.ToString("yyyy-MM-dd");
            ViewBag.EndDate = endDate?.ToString("yyyy-MM-dd");
            ViewBag.Search = search;

            var orders = await query.OrderByDescending(o => o.OrderDate).ToListAsync();
            return View(orders);
        }

        public async Task<IActionResult> Details(int id)
        {
            var order = await _context.Orders
                .Include(o => o.Customer)
                .Include(o => o.User)
                .Include(o => o.Items)
                .Include(o => o.Payments)
                .Include(o => o.NotaFiscal)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (order == null) return NotFound();

            // Authorization check
            var currentUserId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            if (User.IsInRole("Vendedor") && order.UserId != currentUserId)
            {
                return Forbid();
            }

            return View(order);
        }

        public async Task<IActionResult> Create()
        {
            ViewBag.Customers = new SelectList(await _context.Customers.OrderBy(c => c.Name).ToListAsync(), "Id", "Name");
            var count = await _context.Orders.CountAsync() + 1;
            var vm = new OrderCreateEditViewModel
            {
                OrderNumber = $"PED-{count:D4}",
                OrderDate = DateTime.UtcNow,
                Items = new List<OrderItemViewModel>
                {
                    new OrderItemViewModel()
                }
            };
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(OrderCreateEditViewModel model)
        {
            if (model.Items == null || !model.Items.Any(i => !string.IsNullOrWhiteSpace(i.Description)))
            {
                ModelState.AddModelError(string.Empty, "O pedido deve conter pelo menos um item.");
            }

            if (ModelState.IsValid)
            {
                var currentUserId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
                var validItems = (model.Items ?? new List<OrderItemViewModel>()).Where(i => !string.IsNullOrWhiteSpace(i.Description)).ToList();

                var order = new Order
                {
                    OrderNumber = string.IsNullOrWhiteSpace(model.OrderNumber) ? $"PED-{Guid.NewGuid().ToString("N")[..6].ToUpper()}" : model.OrderNumber,
                    CustomerId = model.CustomerId,
                    UserId = currentUserId,
                    OrderDate = model.OrderDate,
                    Status = model.Status,
                    Observations = model.Observations,
                    TotalAmount = validItems.Sum(i => i.Quantity * i.UnitPrice),
                    AmountPaid = 0
                };

                foreach (var item in validItems)
                {
                    order.Items.Add(new OrderItem
                    {
                        Description = item.Description,
                        Quantity = item.Quantity,
                        UnitPrice = item.UnitPrice
                    });
                }

                _context.Orders.Add(order);
                await _context.SaveChangesAsync();

                TempData["SuccessMessage"] = $"Pedido {order.OrderNumber} criado com sucesso!";
                return RedirectToAction(nameof(Details), new { id = order.Id });
            }

            ViewBag.Customers = new SelectList(await _context.Customers.OrderBy(c => c.Name).ToListAsync(), "Id", "Name", model.CustomerId);
            return View(model);
        }

        public async Task<IActionResult> Edit(int id)
        {
            var order = await _context.Orders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (order == null) return NotFound();

            var currentUserId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            if (User.IsInRole("Vendedor") && order.UserId != currentUserId)
            {
                return Forbid();
            }

            var vm = new OrderCreateEditViewModel
            {
                Id = order.Id,
                OrderNumber = order.OrderNumber,
                CustomerId = order.CustomerId,
                OrderDate = order.OrderDate,
                Status = order.Status,
                Observations = order.Observations,
                Items = order.Items.Select(i => new OrderItemViewModel
                {
                    Id = i.Id,
                    Description = i.Description,
                    Quantity = i.Quantity,
                    UnitPrice = i.UnitPrice
                }).ToList()
            };

            ViewBag.Customers = new SelectList(await _context.Customers.OrderBy(c => c.Name).ToListAsync(), "Id", "Name", vm.CustomerId);
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, OrderCreateEditViewModel model)
        {
            if (id != model.Id) return NotFound();

            var order = await _context.Orders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (order == null) return NotFound();

            var currentUserId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            if (User.IsInRole("Vendedor") && order.UserId != currentUserId)
            {
                return Forbid();
            }

            var validItems = model.Items?.Where(i => !string.IsNullOrWhiteSpace(i.Description)).ToList();
            if (validItems == null || !validItems.Any())
            {
                ModelState.AddModelError(string.Empty, "O pedido deve ter ao menos um item.");
            }

            if (ModelState.IsValid)
            {
                order.CustomerId = model.CustomerId;
                order.OrderDate = model.OrderDate;
                order.Status = model.Status;
                order.Observations = model.Observations;

                _context.OrderItems.RemoveRange(order.Items);
                order.Items.Clear();

                foreach (var item in validItems!)
                {
                    order.Items.Add(new OrderItem
                    {
                        Description = item.Description,
                        Quantity = item.Quantity,
                        UnitPrice = item.UnitPrice
                    });
                }

                order.TotalAmount = validItems.Sum(i => i.Quantity * i.UnitPrice);

                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = $"Pedido {order.OrderNumber} atualizado com sucesso!";
                return RedirectToAction(nameof(Details), new { id = order.Id });
            }

            ViewBag.Customers = new SelectList(await _context.Customers.OrderBy(c => c.Name).ToListAsync(), "Id", "Name", model.CustomerId);
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateStatus(int id, string status)
        {
            var order = await _context.Orders.FindAsync(id);
            if (order == null) return NotFound();

            var currentUserId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            if (User.IsInRole("Vendedor") && order.UserId != currentUserId)
            {
                return Forbid();
            }

            var allowedStatuses = new[] { "Pendente", "Em produção", "Pronto", "Concluído", "Entregue", "Cancelado" };
            if (!allowedStatuses.Contains(status))
            {
                TempData["ErrorMessage"] = "Status de pedido inválido.";
                return RedirectToAction(nameof(Details), new { id });
            }
            order.Status = status;
            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = $"Status do pedido {order.OrderNumber} alterado para '{status}'.";
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var order = await _context.Orders
                .Include(o => o.Items)
                .Include(o => o.Payments)
                .Include(o => o.FinancialTransactions)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (order == null) return NotFound();

            var currentUserId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            if (User.IsInRole("Vendedor") && order.UserId != currentUserId)
            {
                return Forbid();
            }

            _context.FinancialTransactions.RemoveRange(order.FinancialTransactions);
            _context.Payments.RemoveRange(order.Payments);
            _context.OrderItems.RemoveRange(order.Items);
            _context.Orders.Remove(order);
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = "Pedido excluído com sucesso!";
            return RedirectToAction(nameof(Index));
        }
    }
}
