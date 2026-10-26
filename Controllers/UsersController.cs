using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using GestPro.Data;
using GestPro.Models;
using GestPro.Services;
using GestPro.ViewModels;

namespace GestPro.Controllers
{
    [Authorize(Roles = Roles.Admin)]
    public class UsersController : Controller
    {
        private readonly AppDbContext _context;
        private readonly ILogger<UsersController> _logger;
        private readonly IUserContext _userContext;

        public UsersController(AppDbContext context, ILogger<UsersController> logger, IUserContext userContext)
        {
            _context = context;
            _logger = logger;
            _userContext = userContext;
        }

        public async Task<IActionResult> Index()
        {
            // A contagem de pedidos vira subconsulta (COUNT) no banco. Antes o
            // Include(u => u.Orders) materializava todos os pedidos de todos os
            // usuários apenas para exibir esse número.
            var users = await _context.Users
                .AsNoTracking()
                .OrderByDescending(u => u.CreatedAt)
                .Select(u => new UserListItemViewModel
                {
                    Id = u.Id,
                    Username = u.Username,
                    FullName = u.FullName,
                    Email = u.Email,
                    Role = u.Role,
                    CreatedAt = u.CreatedAt,
                    OrdersCount = u.Orders.Count,
                    EmailConfirmado = u.EmailConfirmado
                })
                .ToListAsync();

            return View(users);
        }

        public IActionResult Create()
        {
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(UserCreateViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            var usernameKey = Normalization.Key(model.Username);
            if (await _context.Users.AnyAsync(u => u.UsernameNormalized == usernameKey))
            {
                ModelState.AddModelError("Username", "Este nome de usuário já está em uso.");
                return View(model);
            }

            var emailKey = Normalization.Key(model.Email);
            if (await _context.Users.AnyAsync(u => u.EmailNormalized == emailKey))
            {
                ModelState.AddModelError("Email", "Este e-mail já está em uso.");
                return View(model);
            }

            if (!IsValidRole(model.Role))
            {
                ModelState.AddModelError("Role", "Papel inválido. Use Admin ou Vendedor.");
                return View(model);
            }

            var user = new User
            {
                Username = model.Username,
                Email = model.Email,
                // Guardado como digitado, sem espaços nas pontas: era o único dos
                // três caminhos que gravava o nome cru (registro e edição já aparavam).
                FullName = model.FullName.Trim(),
                Role = model.Role,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(model.Password),
                // Usuário criado pelo admin já nasce confirmado: antes ficava com
                // EmailConfirmado=false e sem receber e-mail de confirmação, então
                // o login era recusado para sempre (falha silenciosa — a tela dizia
                // "criado com sucesso" mas o usuário nunca conseguia entrar).
                EmailConfirmado = true,
                CreatedAt = DateTime.UtcNow
            };

            _context.Users.Add(user);
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (DbErrors.IsDuplicateKeyViolation(ex))
            {
                // Corrida entre a checagem acima e o INSERT: o índice único decide.
                ModelState.AddModelError(string.Empty, "Já existe um usuário com este nome de usuário ou e-mail.");
                return View(model);
            }

            _logger.LogInformation("Usuário {Username} (ID {UserId}) criado pelo admin {AdminId}",
                user.Username, user.Id, _userContext.UserId);

            TempData["SuccessMessage"] = $"Usuário '{user.Username}' criado com sucesso!";
            return RedirectToAction(nameof(Index));
        }

        public async Task<IActionResult> Edit(int id)
        {
            var user = await _context.Users.FindAsync(id);
            if (user == null) return NotFound();

            return View(user);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        // [FromRoute]: o formulário manda um "Id" oculto; sem o atributo ele
        // sobrescreveria o id da rota e um corpo adulterado trocaria o usuário
        // sendo editado.
        public async Task<IActionResult> Edit([FromRoute] int id, string fullName, string email, string role, string? newPassword)
        {
            var user = await _context.Users.FindAsync(id);
            if (user == null) return NotFound();

            if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(email))
            {
                ModelState.AddModelError(string.Empty, "Nome e e-mail são obrigatórios.");
                return View(user);
            }

            // A regra de nome de pessoa também vale aqui. Antes, "12345" era aceito e
            // gravado por cima do nome real do usuário — sem erro e sem aviso.
            if (!Validation.ValidationRules.IsPersonName(fullName))
            {
                ModelState.AddModelError(nameof(user.FullName), Validation.ValidationRules.MensagemNomeDePessoa);
                return View(user);
            }

            if (!IsValidRole(role))
            {
                ModelState.AddModelError(string.Empty, "Papel inválido. Use Admin ou Vendedor.");
                return View(user);
            }

            var normalizedEmail = email.Trim();
            var emailKey = Normalization.Key(normalizedEmail);
            if (await _context.Users.AnyAsync(u => u.Id != id && u.EmailNormalized == emailKey))
            {
                ModelState.AddModelError(string.Empty, "Este e-mail já está em uso.");
                return View(user);
            }

            // Não permitir rebaixar o último Admin: sem outro Admin, ninguém
            // conseguiria reverter o papel depois (lockout administrativo).
            if (user.Role == "Admin" && role != "Admin"
                && await _context.Users.CountAsync(u => u.Id != id && u.Role == "Admin") == 0)
            {
                ModelState.AddModelError(string.Empty, "Não é possível rebaixar o último administrador do sistema.");
                return View(user);
            }

            user.FullName = fullName.Trim();
            user.Email = normalizedEmail;
            user.Role = role;

            if (!string.IsNullOrWhiteSpace(newPassword))
            {
                // A política de senha vale também aqui: antes o admin podia
                // definir uma senha sem os requisitos mínimos.
                if (!Validation.ValidationRules.IsStrongPassword(newPassword))
                {
                    ModelState.AddModelError(string.Empty, Validation.ValidationRules.MensagemSenhaForte);
                    return View(user);
                }
                user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);

                // Derruba as sessões abertas do usuário editado (o cache de 30s
                // do stamp também precisa ver o valor novo).
                user.SecurityStamp = Guid.NewGuid().ToString("N");
                SecurityStampCache.Invalidar(user.Id);
            }

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (DbErrors.IsDuplicateKeyViolation(ex))
            {
                ModelState.AddModelError(string.Empty, "Este e-mail já está em uso.");
                return View(user);
            }

            _logger.LogInformation("Usuário {UserId} editado pelo admin {AdminId} (senha alterada: {PasswordChanged})",
                id, _userContext.UserId, !string.IsNullOrWhiteSpace(newPassword));

            TempData["SuccessMessage"] = "Usuário atualizado com sucesso!";
            return RedirectToAction(nameof(Index));
        }

        /// <summary>
        /// Libera o acesso de uma conta pendente sem depender de e-mail.
        /// </summary>
        /// <remarks>
        /// É o outro lado do modo <see cref="Services.ModoDeCadastro.AprovacaoAdmin"/>:
        /// o cadastro público cria a conta pendente e o administrador libera aqui.
        /// Serve também para contas antigas presas em "confirme seu email" — o
        /// estado é o mesmo campo (<c>EmailConfirmado</c>), então não há migração.
        /// </remarks>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Aprovar(int id)
        {
            var user = await _context.Users.FindAsync(id);
            if (user == null) return NotFound();

            if (user.EmailConfirmado)
            {
                TempData["ErrorMessage"] = $"O acesso de '{user.Username}' já está liberado.";
                return RedirectToAction(nameof(Index));
            }

            user.EmailConfirmado = true;

            // Tokens de confirmação pendentes deixam de valer: o acesso foi liberado
            // pelo admin e um link antigo não pode "confirmar" de novo.
            var tokens = await _context.EmailConfirmationTokens
                .Where(t => t.UserId == id && t.UsedAt == null)
                .ToListAsync();
            foreach (var token in tokens) token.UsedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();

            _logger.LogInformation("Acesso de {Username} (ID {UserId}) liberado pelo admin {AdminId}",
                user.Username, user.Id, _userContext.UserId);

            TempData["SuccessMessage"] = $"Acesso de '{user.Username}' liberado.";
            return RedirectToAction(nameof(Index));
        }

        private static bool IsValidRole(string? role) =>
            role == Roles.Admin || role == Roles.Vendedor;

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == id);
            if (user == null) return NotFound();

            if (user.Id == _userContext.UserId)
            {
                TempData["ErrorMessage"] = "Você não pode excluir a própria conta.";
                return RedirectToAction(nameof(Index));
            }

            if (user.Role == Roles.Admin
                && await _context.Users.CountAsync(u => u.Id != id && u.Role == Roles.Admin) == 0)
            {
                TempData["ErrorMessage"] = "Não é possível excluir o último administrador do sistema.";
                return RedirectToAction(nameof(Index));
            }

            // Subconsulta no banco (AnyAsync): Include + Any materializava todos
            // os pedidos do usuário só para decidir uma existência.
            if (await _context.Orders.AnyAsync(o => o.UserId == id))
            {
                TempData["ErrorMessage"] = "Não é possível excluir usuário que possui pedidos vinculados.";
                return RedirectToAction(nameof(Index));
            }

            _context.Users.Remove(user);
            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = "Usuário excluído com sucesso!";
            return RedirectToAction(nameof(Index));
        }
    }
}
