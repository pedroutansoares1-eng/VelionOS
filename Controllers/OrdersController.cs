using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using GestPro.Data;
using GestPro.Extensions;
using GestPro.Services;
using GestPro.Models;
using GestPro.Validation;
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

        public async Task<IActionResult> Index(int? customerId, string? status, DateTime? startDate, DateTime? endDate, string? search, int pagina = 1)
        {
            // AsNoTracking: a listagem é somente leitura. O Include de Items saiu —
            // era a coleção mais pesada (várias linhas por pedido) e a view de
            // listagem não renderiza itens.
            var query = _context.Orders
                .AsNoTracking()
                .Include(o => o.Customer)
                .Include(o => o.User)
                .AsQueryable();

            // Role filter: Vendedor only views their own orders unless Admin
            var currentUserId = User.GetUserId();
            if (currentUserId is null) return RedirectToAction("Login", "Account");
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

            // Só Id/Nome do cliente é necessário para o <select> do filtro.
            ViewBag.Customers = await CustomerOptions.BuildAsync(_context, customerId);
            ViewBag.CurrentStatus = status;
            ViewBag.StartDate = startDate?.ToString("yyyy-MM-dd");
            ViewBag.EndDate = endDate?.ToString("yyyy-MM-dd");
            ViewBag.Search = search;

            if (pagina < 1) pagina = 1;
            const int tamanho = 20;
            ViewBag.Pagina = pagina;
            ViewBag.Total = await query.CountAsync();
            var orders = await query
                .OrderByDescending(o => o.OrderDate)
                .Skip((pagina - 1) * tamanho)
                .Take(tamanho)
                .ToListAsync();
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
            var currentUserId = User.GetUserId();
            if (currentUserId is null) return RedirectToAction("Login", "Account");
            if (User.IsInRole("Vendedor") && order.UserId != currentUserId)
            {
                return Forbid();
            }

            return View(order);
        }

        public async Task<IActionResult> Create()
        {
            ViewBag.Customers = await CustomerOptions.BuildAsync(_context);
            // CountAsync()+1 repete numeros apos exclusoes; usamos o maior sufixo existente.
            var existingNumbers = await _context.Orders
                .Where(o => o.OrderNumber != null && o.OrderNumber.StartsWith("PED-"))
                .Select(o => o.OrderNumber!)
                .Distinct()
                .ToListAsync();
            var maxSequence = existingNumbers
                .Select(n => int.TryParse(n["PED-".Length..], out var seq) ? seq : 0)
                .DefaultIfEmpty(0)
                .Max();
            var vm = new OrderCreateEditViewModel
            {
                OrderNumber = $"PED-{maxSequence + 1:D4}",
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

            var validItems = (model.Items ?? new List<OrderItemViewModel>())
                .Where(i => !string.IsNullOrWhiteSpace(i.Description))
                .ToList();

            // A soma é calculada antes da checagem final, e não dentro dela: com uma
            // quantidade e um preço no teto do decimal, o produto estoura antes de
            // qualquer gravação, e o pedido precisa voltar para a tela com a
            // mensagem — não como 500. Também é daqui que sai o TotalAmount gravado.
            var total = 0m;
            if (validItems.Count > 0)
            {
                SomarItensDoPedido(validItems, out total);
            }

            if (ModelState.IsValid)
            {
                var currentUserId = User.GetUserId();
                if (currentUserId is null) return RedirectToAction("Login", "Account");

                // A numeração sugerida no GET (maior sufixo + 1) é só uma sugestão:
                // sob concorrência dois pedidos disputam o mesmo número. O índice
                // único em Orders.OrderNumber detecta a colisão no INSERT e aqui
                // tentamos o próximo sufixo em vez de devolver 500 (antes a
                // checagem em memória era check-then-act e deixava passar duplicados).
                var requestedNumber = string.IsNullOrWhiteSpace(model.OrderNumber)
                    ? $"PED-{Guid.NewGuid().ToString("N")[..6].ToUpper()}"
                    : model.OrderNumber.Trim();

                const int maxAttempts = 5;
                for (var attempt = 1; ; attempt++)
                {
                    var order = new Order
                    {
                        OrderNumber = attempt == 1 ? requestedNumber : $"{requestedNumber}-{attempt}",
                        CustomerId = model.CustomerId,
                        UserId = currentUserId.Value,
                        OrderDate = model.OrderDate,
                        Status = model.Status,
                        Observations = model.Observations,
                        TotalAmount = total,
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
                    try
                    {
                        await _context.SaveChangesAsync();
                        TempData["SuccessMessage"] = $"Pedido {order.OrderNumber} criado com sucesso!";
                        return RedirectToAction(nameof(Details), new { id = order.Id });
                    }
                    catch (DbUpdateException ex) when (DbErrors.IsDuplicateKeyViolation(ex) && attempt < maxAttempts)
                    {
                        // Outro request gravou o mesmo número entre a checagem e o
                        // INSERT. Descartamos o grafo e tentamos o próximo sufixo.
                        _context.ChangeTracker.Clear();
                    }
                }
            }

            ViewBag.Customers = await CustomerOptions.BuildAsync(_context, model.CustomerId);
            return View(model);
        }

        public async Task<IActionResult> Edit(int id)
        {
            var order = await _context.Orders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (order == null) return NotFound();

            var currentUserId = User.GetUserId();
            if (currentUserId is null) return RedirectToAction("Login", "Account");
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

            ViewBag.Customers = await CustomerOptions.BuildAsync(_context, vm.CustomerId);
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        // [FromRoute] pelo mesmo motivo do Edit de clientes: o "Id" do view model
        // sombrearia o id da rota e o guarda abaixo viraria inócuo.
        public async Task<IActionResult> Edit([FromRoute] int id, OrderCreateEditViewModel model)
        {
            if (id != model.Id) return NotFound();

            var order = await _context.Orders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (order == null) return NotFound();

            var currentUserId = User.GetUserId();
            if (currentUserId is null) return RedirectToAction("Login", "Account");
            if (User.IsInRole("Vendedor") && order.UserId != currentUserId)
            {
                return Forbid();
            }

            var validItems = model.Items?.Where(i => !string.IsNullOrWhiteSpace(i.Description)).ToList();
            if (validItems == null || !validItems.Any())
            {
                ModelState.AddModelError(string.Empty, "O pedido deve ter ao menos um item.");
            }

            // Mesmo guard do Create: soma de muitos itens pode passar do teto da
            // coluna, e um total que não cabe não pode virar 500.
            var totalEditado = 0m;
            if (validItems is { Count: > 0 })
            {
                SomarItensDoPedido(validItems, out totalEditado);
            }

            if (ModelState.IsValid)
            {
                order.CustomerId = model.CustomerId;
                order.OrderDate = model.OrderDate;
                order.Status = model.Status;
                order.Observations = model.Observations;

                // Reconciliacao em vez de RemoveRange + recriar: preserva os IDs dos itens
                // existentes e evita apagar/reinserir tudo a cada edicao.
                var existingItems = order.Items.OrderBy(i => i.Id).ToList();
                var incomingItems = validItems!;

                for (var i = 0; i < incomingItems.Count; i++)
                {
                    if (i < existingItems.Count)
                    {
                        existingItems[i].Description = incomingItems[i].Description;
                        existingItems[i].Quantity = incomingItems[i].Quantity;
                        existingItems[i].UnitPrice = incomingItems[i].UnitPrice;
                    }
                    else
                    {
                        order.Items.Add(new OrderItem
                        {
                            Description = incomingItems[i].Description,
                            Quantity = incomingItems[i].Quantity,
                            UnitPrice = incomingItems[i].UnitPrice
                        });
                    }
                }

                if (existingItems.Count > incomingItems.Count)
                {
                    _context.OrderItems.RemoveRange(existingItems.Skip(incomingItems.Count));
                }

                order.TotalAmount = totalEditado;

                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = $"Pedido {order.OrderNumber} atualizado com sucesso!";
                return RedirectToAction(nameof(Details), new { id = order.Id });
            }

            ViewBag.Customers = await CustomerOptions.BuildAsync(_context, model.CustomerId);
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateStatus(int id, string status)
        {
            var order = await _context.Orders.FindAsync(id);
            if (order == null) return NotFound();

            var currentUserId = User.GetUserId();
            if (currentUserId is null) return RedirectToAction("Login", "Account");
            if (User.IsInRole("Vendedor") && order.UserId != currentUserId)
            {
                return Forbid();
            }

            if (!OrderStatus.EhValido(status))
            {
                TempData["ErrorMessage"] = ValidationRules.MensagemStatusDePedido;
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

            var currentUserId = User.GetUserId();
            if (currentUserId is null) return RedirectToAction("Login", "Account");
            if (User.IsInRole("Vendedor") && order.UserId != currentUserId)
            {
                return Forbid();
            }

            // A FK NotasFiscais.PedidoId é RESTRICT: excluir o pedido com NF
            // emitida estourava DbUpdateException (500) no SaveChanges. Bloqueamos
            // antes, com mensagem clara.
            if (await _context.NotasFiscais.AnyAsync(n => n.PedidoId == id))
            {
                TempData["ErrorMessage"] = "Não é possível excluir um pedido que possui nota fiscal emitida.";
                return RedirectToAction(nameof(Details), new { id });
            }

            _context.FinancialTransactions.RemoveRange(order.FinancialTransactions);
            _context.Payments.RemoveRange(order.Payments);
            _context.OrderItems.RemoveRange(order.Items);
            _context.Orders.Remove(order);
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = "Pedido excluído com sucesso!";
            return RedirectToAction(nameof(Index));
        }

        /// <summary>
        /// Soma os itens do pedido e recusa quando o total não cabe na coluna de valor.
        /// </summary>
        /// <remarks>
        /// Cada item passou pelo <c>[Range]</c>, que agora usa o mesmo teto da coluna
        /// <c>decimal(18,2)</c>; aqui a comparação é feita <em>antes</em> de
        /// multiplicar, porque o produto de quantidade e preço pode passar do
        /// <c>decimal</c> mesmo com os dois fatores dentro do teto — e aí o
        /// <c>OverflowException</c> derrubava o <c>Create</c> e o <c>Edit</c> com 500
        /// (era o defeito reproduzido na fase 19). A soma também para no teto, então
        /// nem a soma nem o produto estouram: no pior caso o total chega a 2x o teto,
        /// muito abaixo do limite do tipo.
        /// </remarks>
        private void SomarItensDoPedido(IEnumerable<OrderItemViewModel> itens, out decimal total)
        {
            total = 0m;
            foreach (var item in itens)
            {
                // Quantidade ou preço fora de faixa é assunto da validação de campo:
                // somar isso aqui não acrescentaria nada e poderia estourar.
                if (item.Quantity <= 0 || item.UnitPrice < 0m)
                {
                    continue;
                }

                if (item.UnitPrice > 0m && item.Quantity > ValidationRules.ValorMaximo / item.UnitPrice)
                {
                    ModelState.AddModelError(string.Empty, ValidationRules.MensagemTotalAcimaDoLimite);
                    return;
                }

                total += item.Quantity * item.UnitPrice;
                if (total > ValidationRules.ValorMaximo)
                {
                    ModelState.AddModelError(string.Empty, ValidationRules.MensagemTotalAcimaDoLimite);
                    return;
                }
            }
        }
    }
}
