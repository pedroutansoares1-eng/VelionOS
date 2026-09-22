using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using GestPro.Data;
using GestPro.Models;
using GestPro.ViewModels;

namespace GestPro.Controllers
{
    public class AccountController : Controller
    {
        private readonly AppDbContext _context;
        private readonly ILogger<AccountController> _logger;

        public AccountController(AppDbContext context, ILogger<AccountController> logger)
        {
            _context = context;
            _logger = logger;
        }

        [HttpGet]
        public IActionResult Login(string? returnUrl = null)
        {
            if (User.Identity != null && User.Identity.IsAuthenticated)
            {
                return RedirectToAction("Index", "Dashboard");
            }

            ViewData["ReturnUrl"] = returnUrl;
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("login")]
        public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _context.Users.FirstOrDefaultAsync(u => u.Username.ToLower() == model.Username.ToLower());
            if (user?.LockoutEnabled == true && user.LockoutEnd > DateTime.UtcNow)
            {
                var minutes = Math.Max(1, (int)Math.Ceiling((user.LockoutEnd.Value - DateTime.UtcNow).TotalMinutes));
                ModelState.AddModelError(string.Empty, $"Conta bloqueada temporariamente. Tente novamente em {minutes} minuto(s).");
                return View(model);
            }

            var validPassword = user != null && BCrypt.Net.BCrypt.Verify(model.Password, user.PasswordHash);
            if (!validPassword)
            {
                if (user != null && user.LockoutEnabled)
                {
                    user.AccessFailedCount++;
                    if (user.AccessFailedCount >= 5)
                    {
                        user.LockoutEnd = DateTime.UtcNow.AddMinutes(5);
                        user.AccessFailedCount = 0;
                    }
                    await _context.SaveChangesAsync();
                }
                _logger.LogWarning("Tentativa de login inválida para usuário {Username}", model.Username);
                ModelState.AddModelError(string.Empty, user?.LockoutEnd > DateTime.UtcNow ? "Muitas tentativas inválidas. Login bloqueado por 5 minutos." : "Usuário ou senha incorretos.");
                return View(model);
            }
            if (user!.AccessFailedCount != 0 || user.LockoutEnd != null)
            {
                user.AccessFailedCount = 0;
                user.LockoutEnd = null;
                await _context.SaveChangesAsync();
            }

            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, user!.Id.ToString()),
                new Claim(ClaimTypes.Name, user.Username),
                new Claim(ClaimTypes.GivenName, user.FullName),
                new Claim(ClaimTypes.Email, user.Email),
                new Claim(ClaimTypes.Role, user.Role)
            };

            var claimsIdentity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            var authProperties = new AuthenticationProperties
            {
                IsPersistent = model.RememberMe,
                ExpiresUtc = model.RememberMe ? DateTimeOffset.UtcNow.AddDays(14) : DateTimeOffset.UtcNow.AddHours(8)
            };

            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(claimsIdentity),
                authProperties);

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
            {
                return Redirect(returnUrl);
            }

            return RedirectToAction("Index", "Dashboard");
        }

        [HttpGet]
        public async Task<IActionResult> CheckAvailability(string? username, string? email)
        {
            var usernameTaken = !string.IsNullOrWhiteSpace(username) && await _context.Users.AnyAsync(u => u.Username.ToLower() == username.Trim().ToLower());
            var emailTaken = !string.IsNullOrWhiteSpace(email) && await _context.Users.AnyAsync(u => u.Email.ToLower() == email.Trim().ToLower());
            return Json(new { usernameTaken, emailTaken });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction("Login", "Account");
        }

        [HttpGet]
        public IActionResult ForgotPassword()
        {
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == model.Email.ToLower());
            if (user != null)
            {
                user.PasswordResetToken = Guid.NewGuid().ToString("N");
                user.ResetTokenExpires = DateTime.UtcNow.AddHours(2);
                await _context.SaveChangesAsync();

                TempData["SuccessMessage"] = "Se o e-mail estiver cadastrado, enviamos as instruções de recuperação.";
                return RedirectToAction("ResetPassword", new { token = user.PasswordResetToken, email = user.Email });
            }

            // Message for security (don't reveal user existence)
            TempData["SuccessMessage"] = "Se o e-mail estiver cadastrado, enviamos as instruções de recuperação.";
            return View();
        }

        [HttpGet]
        public IActionResult ResetPassword(string token, string email)
        {
            var model = new ResetPasswordViewModel
            {
                Token = token,
                Email = email
            };
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == model.Email.ToLower() && u.PasswordResetToken == model.Token);

            if (user == null || user.ResetTokenExpires < DateTime.UtcNow)
            {
                ModelState.AddModelError(string.Empty, "Token de recuperação inválido ou expirado.");
                return View(model);
            }

            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(model.Password);
            user.PasswordResetToken = null;
            user.ResetTokenExpires = null;
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = "Senha redefinida com sucesso! Faça login com a nova senha.";
            return RedirectToAction("Login");
        }

        public IActionResult AccessDenied()
        {
            return View();
        }
    }
}
