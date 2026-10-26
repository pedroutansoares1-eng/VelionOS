using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using GestPro.Data;
using GestPro.Models;
using GestPro.Services;
using GestPro.ViewModels;

namespace GestPro.Controllers
{
    [Authorize]
    public class CustomersController : Controller
    {
        private readonly AppDbContext _context;
        private readonly IReceitaService _receita;
        private readonly ILogger<CustomersController> _logger;
        private readonly IUserContext _userContext;

        public CustomersController(AppDbContext context, IReceitaService receita, ILogger<CustomersController> logger, IUserContext userContext)
        {
            _context = context;
            _receita = receita;
            _logger = logger;
            _userContext = userContext;
        }

        public async Task<IActionResult> Index(string? search, int pagina = 1)
        {
            var query = _context.Customers
                .AsNoTracking()
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                search = search.Trim().ToLower();
                query = query.Where(c => c.Name.ToLower().Contains(search) ||
                                         (c.CpfCnpj != null && c.CpfCnpj.Contains(search)) ||
                                         (c.EmailNormalized != null && c.EmailNormalized.Contains(search)) ||
                                         (c.Phone != null && c.Phone.Contains(search)));
            }

            ViewBag.Search = search;
            if (pagina < 1) pagina = 1;
            const int tamanho = 20;
            ViewBag.Pagina = pagina;
            ViewBag.Total = await query.CountAsync();

            // Totais por agregação no banco (uma subconsulta por soma/contagem):
            // antes o Include(c => c.Orders) trazia os pedidos dos clientes da
            // página para a memória só para calcular esses números.
            var customers = await query
                .OrderByDescending(c => c.CreatedAt)
                .Skip((pagina - 1) * tamanho)
                .Take(tamanho)
                .Select(c => new CustomerListItemViewModel
                {
                    Id = c.Id,
                    Name = c.Name,
                    CpfCnpj = c.CpfCnpj,
                    Email = c.Email,
                    Phone = c.Phone,
                    Address = c.Address,
                    OrdersCount = c.Orders.Count,
                    TotalSpent = c.Orders.Where(o => o.Status != OrderStatus.Cancelado).Sum(o => o.TotalAmount),
                    TotalPaid = c.Orders.Where(o => o.Status != OrderStatus.Cancelado).Sum(o => o.AmountPaid)
                })
                .ToListAsync();

            return View(customers);
        }

        public async Task<IActionResult> Details(int id)
        {
            // Vendedor só vê os próprios pedidos deste cliente: o filtro no Include
            // garante que pedidos de outros vendedores (e os totais derivados deles)
            // não vazem — sem isso, o isolamento por dono do OrdersController era
            // anulado aqui.
            var customer = await _context.Customers
                .Include(c => c.Orders.Where(o => !_userContext.EhVendedor || o.UserId == _userContext.UserId))
                    .ThenInclude(o => o.Items)
                .Include(c => c.Orders.Where(o => !_userContext.EhVendedor || o.UserId == _userContext.UserId))
                    .ThenInclude(o => o.User)
                .Include(c => c.FinancialTransactions)
                .FirstOrDefaultAsync(c => c.Id == id);

            if (customer == null) return NotFound();

            ViewBag.TotalSpent = customer.Orders.Where(o => o.Status != OrderStatus.Cancelado).Sum(o => o.TotalAmount);
            ViewBag.TotalPaid = customer.Orders.Where(o => o.Status != OrderStatus.Cancelado).Sum(o => o.AmountPaid);
            ViewBag.BalanceDue = ViewBag.TotalSpent - ViewBag.TotalPaid;

            return View(customer);
        }

        [HttpGet]
        public async Task<IActionResult> CheckAvailability(string? cpfCnpj, string? email, int? id)
        {
            var documentKey = Normalization.Document(cpfCnpj);
            var emailKey = Normalization.OptionalKey(email);
            var query = _context.Customers.Where(c => !id.HasValue || c.Id != id.Value);
            var documentTaken = documentKey != null && await query.AnyAsync(c => c.CpfCnpjNormalized == documentKey);
            var emailTaken = emailKey != null && await query.AnyAsync(c => c.EmailNormalized == emailKey);
            return Json(new { documentTaken, emailTaken });
        }

        [HttpGet]
        [EnableRateLimiting("document-validation")]
        public IActionResult ValidarDocumento(string? doc)
        {
            var tipo = ValidadorDocumento.DetectarTipo(doc);
            return Json(new { valido = tipo != null && ValidadorDocumento.Validar(doc), tipo, mensagem = tipo == null ? "Informe 11 dígitos para CPF ou 14 para CNPJ." : "" });
        }

        public IActionResult Create()
        {
            return View();
        }

        /// <summary>
        /// Nome do cliente exatamente como foi digitado, sem espaços nas pontas.
        /// </summary>
        /// <remarks>
        /// Antes aplicava Title Case sobre ToLower() ("EMPRESA 3M LTDA" virava
        /// "Empresa 3m Ltda"): destruía capitalização intencional de sigla e de
        /// número ("3M", "IBM", "SP") e reescrevia partículas do português
        /// ("João da Silva" virava "João Da Silva"). O cliente guardava um nome que
        /// ninguém digitou — o mesmo defeito que o formulário tinha no cliente.
        ///
        /// Tolerar ausência continua sendo o ponto: o binder do MVC converte string
        /// vazia em <c>null</c>, e sem isso um POST sem o campo (o <c>required</c> do
        /// HTML não vale para quem posta fora do browser) derrubava a action com
        /// NullReferenceException — 500 em vez do erro de validação do
        /// <c>[Required]</c>.
        /// </remarks>
        private static string NormalizarNome(string? nome) => nome?.Trim() ?? string.Empty;

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(CreateCustomerViewModel customer)
        {
            customer.Name = NormalizarNome(customer.Name);
            if (!string.IsNullOrWhiteSpace(customer.CpfCnpj)) customer.CpfCnpj = GestPro.Validation.ValidationRules.Digits(customer.CpfCnpj);
            var documentKey = Normalization.Document(customer.CpfCnpj);
            if (documentKey != null && await _context.Customers.AnyAsync(c => c.CpfCnpjNormalized == documentKey)) ModelState.AddModelError(nameof(customer.CpfCnpj), "Este CPF/CNPJ já está cadastrado.");
            if (!string.IsNullOrWhiteSpace(customer.Email) && (!ValidadorEmail.FormatoValido(customer.Email) || ValidadorEmail.DominioDescartavel(customer.Email))) ModelState.AddModelError(nameof(customer.Email), "Este e-mail parece não existir — verifique o domínio digitado");
            ResultadoConsulta? consulta = null;
            if (ModelState.IsValid && !string.IsNullOrWhiteSpace(customer.CpfCnpj))
            {
                consulta = ValidadorDocumento.DetectarTipo(customer.CpfCnpj) == "CPF"
                    ? await _receita.ConsultarCpfAsync(customer.CpfCnpj)
                    : await _receita.ConsultarCnpjAsync(customer.CpfCnpj);
                if (consulta?.Situacao?.Equals("REGULAR", StringComparison.OrdinalIgnoreCase) == true && string.IsNullOrWhiteSpace(customer.Name)) customer.Name = consulta.Nome ?? consulta.RazaoSocial ?? customer.Name;
                if (consulta?.MensagemErro != null) TempData["WarningMessage"] = consulta.MensagemErro;
            }
            var emailKey = Normalization.OptionalKey(customer.Email);
            if (emailKey != null && await _context.Customers.AnyAsync(c => c.EmailNormalized == emailKey)) ModelState.AddModelError(nameof(customer.Email), "Este e-mail já está cadastrado.");
            if (ModelState.IsValid)
            {
                // Mapeamento campo a campo em vez de _context.Add(entidade): o
                // Create recebia a entidade Customer direto do formulário e o
                // binder gravava Id (e CreatedAt) vindos do POST — mass
                // assignment. Caminho espelha o Edit.
                var entity = new Customer
                {
                    Name = customer.Name,
                    Phone = customer.Phone,
                    Email = customer.Email,
                    Address = customer.Address,
                    CpfCnpj = customer.CpfCnpj,
                    Notes = customer.Notes,
                    CreatedAt = DateTime.UtcNow
                };
                _context.Add(entity);
                try
                {
                    await _context.SaveChangesAsync();
                }
                catch (DbUpdateException ex) when (DbErrors.IsDuplicateKeyViolation(ex))
                {
                    // Corrida entre a checagem acima e o INSERT: o índice único
                    // decide e o usuário recebe a mensagem de negócio.
                    ModelState.AddModelError(string.Empty, "Já existe um cliente com este CPF/CNPJ ou e-mail.");
                    return View(customer);
                }

                TempData["SuccessMessage"] = "Cliente cadastrado com sucesso!";
                return RedirectToAction(nameof(Index));
            }
            return View(customer);
        }

        public async Task<IActionResult> Edit(int id)
        {
            var customer = await _context.Customers.FindAsync(id);
            if (customer == null) return NotFound();
            return View(customer);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin")]
        // O [FromRoute] não é decorativo: sem ele o campo "Id" do formulário
        // sombreia o id da rota (o FormValueProvider vem antes do
        // RouteValueProvider na composição dos provedores), o guarda abaixo passa a
        // comparar o valor do corpo com ele mesmo — e um POST em /Customers/Edit/5
        // com Id=6 no corpo alterava o cliente 6, com a URL ignorada.
        public async Task<IActionResult> Edit([FromRoute] int id, Customer customer)
        {
            if (id != customer.Id) return NotFound();

            // Mesmas normalizações/checagens do Create: antes o Edit aceitava o
            // documento cru (sem normalizar dígitos) e não revalidava duplicidade,
            // permitindo conviver "123.456.789-00" com "12345678900" e e-mails repetidos.
            customer.Name = NormalizarNome(customer.Name);
            if (!string.IsNullOrWhiteSpace(customer.CpfCnpj)) customer.CpfCnpj = GestPro.Validation.ValidationRules.Digits(customer.CpfCnpj);
            if (!string.IsNullOrWhiteSpace(customer.Email) && (!ValidadorEmail.FormatoValido(customer.Email) || ValidadorEmail.DominioDescartavel(customer.Email)))
                ModelState.AddModelError(nameof(customer.Email), "Este e-mail parece não existir — verifique o domínio digitado");

            var documentKey = Normalization.Document(customer.CpfCnpj);
            if (documentKey != null && await _context.Customers.AnyAsync(c => c.Id != id && c.CpfCnpjNormalized == documentKey))
                ModelState.AddModelError(nameof(customer.CpfCnpj), "Este CPF/CNPJ já está cadastrado.");
            var emailKey = Normalization.OptionalKey(customer.Email);
            if (emailKey != null && await _context.Customers.AnyAsync(c => c.Id != id && c.EmailNormalized == emailKey))
                ModelState.AddModelError(nameof(customer.Email), "Este e-mail já está cadastrado.");

            if (!ModelState.IsValid) return View(customer);

            var existing = await _context.Customers.FindAsync(id);
            if (existing == null) return NotFound();

            // Mapeamento campo a campo em vez de _context.Update(entidade): evita
            // mass assignment (Id/CreatedAt/coleções vindos do formulário) e só
            // grava o que o cadastro realmente permite editar.
            existing.Name = customer.Name;
            existing.Phone = customer.Phone;
            existing.Email = customer.Email;
            existing.Address = customer.Address;
            existing.CpfCnpj = customer.CpfCnpj;
            existing.Notes = customer.Notes;
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (DbErrors.IsDuplicateKeyViolation(ex))
            {
                ModelState.AddModelError(string.Empty, "Já existe um cliente com este CPF/CNPJ ou e-mail.");
                return View(customer);
            }

            TempData["SuccessMessage"] = "Cliente atualizado com sucesso!";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Delete(int id)
        {
            var customer = await _context.Customers.FirstOrDefaultAsync(c => c.Id == id);
            if (customer == null) return NotFound();

            // Subconsulta no banco (AnyAsync): Include + Any materializava todos
            // os pedidos do cliente só para decidir uma existência.
            if (await _context.Orders.AnyAsync(o => o.CustomerId == id))
            {
                TempData["ErrorMessage"] = "Não é possível excluir cliente com histórico de pedidos.";
                return RedirectToAction(nameof(Index));
            }

            _context.Customers.Remove(customer);
            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = "Cliente excluído com sucesso!";
            return RedirectToAction(nameof(Index));
        }
    }
}
