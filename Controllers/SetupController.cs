using System.Security.Claims;
using GestPro.Data;
using GestPro.Models;
using GestPro.Services;
using GestPro.Validation;
using GestPro.ViewModels;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GestPro.Controllers;

/// <summary>
/// Configuração inicial do administrador único no modo Local-First (<c>/Setup</c>).
/// </summary>
public class SetupController : Controller
{
    private readonly AppDbContext _context;
    private readonly AppModeOptions _appMode;
    private readonly ILogger<SetupController> _logger;

    public SetupController(AppDbContext context, AppModeOptions appMode, ILogger<SetupController> logger)
    {
        _context = context;
        _appMode = appMode;
        _logger = logger;
    }

    [HttpGet("/Setup")]
    [AllowAnonymous]
    public async Task<IActionResult> Index()
    {
        if (!_appMode.IsLocal)
        {
            return NotFound();
        }

        if (await _context.Users.AnyAsync())
        {
            return RedirectToAction("Login", "Account");
        }

        return View(new SetupViewModel());
    }

    [HttpPost("/Setup")]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(SetupViewModel model)
    {
        if (!_appMode.IsLocal)
        {
            return NotFound();
        }

        if (await _context.Users.AnyAsync())
        {
            TempData["ErrorMessage"] = "A configuração inicial já foi concluída. Faça login para continuar.";
            return RedirectToAction("Login", "Account");
        }

        if (!string.IsNullOrEmpty(model.Password) && !ValidationRules.IsStrongPassword(model.Password))
        {
            ModelState.AddModelError(nameof(model.Password), ValidationRules.MensagemSenhaForte);
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        User? admin = null;
        await using var transaction = await _context.Database.BeginTransactionAsync();
        if (await _context.Users.AnyAsync())
        {
            await transaction.RollbackAsync();
            TempData["ErrorMessage"] = "A configuração inicial já foi concluída. Faça login para continuar.";
            return RedirectToAction("Login", "Account");
        }

        admin = new User
        {
            Username = model.Username.Trim(),
            Email = model.Email.Trim().ToLowerInvariant(),
            FullName = model.FullName.Trim(),
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(model.Password),
            Role = Roles.Admin,
            EmailConfirmado = true,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            CreatedAt = DateTime.UtcNow
        };

        _context.Users.Add(admin);
        try
        {
            await _context.SaveChangesAsync();
            if (model.LoadDemoData)
            {
                await DbInitializer.SeedDemoDataAsync(_context, admin.Id);
            }

            await transaction.CommitAsync();
        }
        catch (DbUpdateException ex) when (DbErrors.IsDuplicateKeyViolation(ex))
        {
            await transaction.RollbackAsync();
            TempData["ErrorMessage"] = "A configuração inicial já foi concluída. Faça login para continuar.";
            return RedirectToAction("Login", "Account");
        }

        SecurityStampCache.Invalidar(admin.Id);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(AccountController.CriarIdentidade(admin)),
            new AuthenticationProperties
            {
                IsPersistent = true,
                ExpiresUtc = DateTimeOffset.UtcNow.AddDays(14)
            });

        _logger.LogInformation("Setup local concluído para administrador {UserId}.", admin.Id);
        return RedirectToAction("Index", "Dashboard");
    }
}
