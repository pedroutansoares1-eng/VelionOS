using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using GestPro.Data;
using GestPro.Services;
using GestPro.Models;
using GestPro.ViewModels;

namespace GestPro.Controllers
{
    public class AccountController : Controller
    {
        private readonly AppDbContext _context;
        private readonly ILogger<AccountController> _logger;
        private readonly IEmailSender _emailSender;

        public AccountController(AppDbContext context, ILogger<AccountController> logger, IEmailSender emailSender)
        {
            _context = context;
            _logger = logger;
            _emailSender = emailSender;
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
            if (validPassword && !user!.EmailConfirmado)
            {
                ModelState.AddModelError(string.Empty, "Confirme seu email antes de entrar. Reenvie o link se necessário.");
                return View(model);
            }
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
        public IActionResult Register() => View();

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("register")]
        public async Task<IActionResult> Register(RegisterViewModel model)
        {
            if (!ModelState.IsValid) return View(model);
            var email = model.Email.Trim().ToLowerInvariant();
            if (await _context.Users.AnyAsync(u => u.Email.ToLower() == email))
            {
                ModelState.AddModelError(nameof(model.Email), "Este e-mail já está cadastrado.");
                return View(model);
            }

            var user = new User
            {
                Username = CreateUsername(email),
                Email = email,
                FullName = model.FullName.Trim(),
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(model.Password),
                Role = "Vendedor",
                EmailConfirmado = false
            };
            while (await _context.Users.AnyAsync(u => u.Username == user.Username)) user.Username = CreateUsername(email);
            _context.Users.Add(user);
            await _context.SaveChangesAsync();
            await SendConfirmationAsync(user);
            TempData["SuccessMessage"] = "Cadastro realizado. Verifique seu e-mail para confirmar a conta.";
            return RedirectToAction(nameof(Login));
        }

        [HttpGet]
        public async Task<IActionResult> ConfirmEmail(int userId, string token)
        {
            var hash = HashToken(token);
            var confirmation = await _context.EmailConfirmationTokens.Include(t => t.User).SingleOrDefaultAsync(t => t.UserId == userId && t.TokenHash == hash);
            if (confirmation == null || confirmation.UsedAt.HasValue || confirmation.ExpiresAt <= DateTime.UtcNow) return View("EmailConfirmation", false);
            confirmation.User.EmailConfirmado = true;
            confirmation.UsedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return View("EmailConfirmation", true);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("resend-confirmation")]
        public async Task<IActionResult> ResendConfirmation(ResendConfirmationViewModel model)
        {
            if (!ModelState.IsValid) return View("Login", new LoginViewModel());
            var user = await _context.Users.SingleOrDefaultAsync(u => u.Email.ToLower() == model.Email.Trim().ToLower());
            if (user != null && !user.EmailConfirmado)
            {
                var recent = await _context.EmailConfirmationTokens.AnyAsync(t => t.UserId == user.Id && t.CreatedAt > DateTime.UtcNow.AddMinutes(-2));
                if (!recent) await SendConfirmationAsync(user);
            }
            TempData["SuccessMessage"] = "Se o e-mail estiver cadastrado e pendente, um novo link será enviado.";
            return RedirectToAction(nameof(Login));
        }

        private async Task SendConfirmationAsync(User user)
        {
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            _context.EmailConfirmationTokens.Add(new EmailConfirmationToken { UserId = user.Id, TokenHash = HashToken(token), ExpiresAt = DateTime.UtcNow.AddHours(24) });
            await _context.SaveChangesAsync();
            var link = Url.Action(nameof(ConfirmEmail), "Account", new { userId = user.Id, token }, Request.Scheme, Request.Host.ToString())!;
            await _emailSender.SendConfirmationAsync(user.Email, link);
        }

        private static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

        private static string CreateUsername(string email)
        {
            var local = new string(email.Split('@')[0].Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
            local = local.Length >= 4 ? local[..Math.Min(local.Length, 16)] : "user";
            return $"{local}{RandomNumberGenerator.GetInt32(10, 99)}";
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
                var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                user.PasswordResetToken = HashToken(token);
                user.ResetTokenExpires = DateTime.UtcNow.AddHours(2);
                await _context.SaveChangesAsync();

                var link = Url.Action(nameof(ResetPassword), "Account", new { token, email = user.Email }, Request.Scheme, Request.Host.ToString())!;
                try
                {
                    await _emailSender.SendPasswordResetAsync(user.Email, link);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Falha ao enviar e-mail de recuperação para {Email}", user.Email);
                    ModelState.AddModelError(string.Empty, "Não foi possível enviar o e-mail de recuperação. Tente novamente em instantes.");
                    return View(model);
                }
            }

            // Message for security (don't reveal user existence)
            TempData["SuccessMessage"] = "Se o e-mail estiver cadastrado, enviamos as instruções de recuperação.";
            return RedirectToAction(nameof(Login));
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

            var tokenHash = HashToken(model.Token);
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == model.Email.ToLower() && u.PasswordResetToken == tokenHash);

            if (user == null || user.ResetTokenExpires < DateTime.UtcNow)
            {
                ModelState.AddModelError(string.Empty, "Token de recuperação inválido ou expirado.");
                return View(model);
            }

            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(model.Password);
            user.PasswordResetToken = null;
            user.ResetTokenExpires = null;

            // Invalida tentativas de login anteriores junto com o token usado.
            user.AccessFailedCount = 0;
            user.LockoutEnd = null;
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
