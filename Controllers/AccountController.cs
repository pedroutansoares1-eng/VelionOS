using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using System.Net.Mail;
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
        private readonly IConfiguration _configuration;
        private readonly IHostEnvironment _environment;
        private readonly IUserContext _userContext;
        private readonly ISignInService _signInService;
        private readonly IDataProtectionProvider _dataProtectionProvider;

        public AccountController(AppDbContext context, ILogger<AccountController> logger, IEmailSender emailSender, IConfiguration configuration, IHostEnvironment environment, IUserContext userContext, ISignInService signInService, IDataProtectionProvider dataProtectionProvider)
        {
            _context = context;
            _logger = logger;
            _emailSender = emailSender;
            _configuration = configuration;
            _environment = environment;
            _userContext = userContext;
            _signInService = signInService;
            _dataProtectionProvider = dataProtectionProvider;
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

            var resultado = await _signInService.TentarAutenticarAsync(model.Username, model.Password);
            switch (resultado.Resultado)
            {
                case ResultadoLogin.Bloqueado:
                    var bloqueado = resultado.Usuario!;
                    var minutes = Math.Max(1, (int)Math.Ceiling((bloqueado.LockoutEnd!.Value - DateTime.UtcNow).TotalMinutes));
                    ModelState.AddModelError(string.Empty, $"Conta bloqueada temporariamente. Tente novamente em {minutes} minuto(s).");
                    return View(model);

                case ResultadoLogin.Pendente:
                    // O texto depende do modo de cadastro: com confirmação por e-mail o
                    // usuário tem o que fazer (reenviar o link); com aprovação do admin,
                    // quem libera é outra pessoa.
                    ModelState.AddModelError(string.Empty, PoliticaDeCadastro.MensagemDePendencia(ModoDeCadastroAtual()));
                    return View(model);

                case ResultadoLogin.SenhaInvalida:
                    _logger.LogWarning("Tentativa de login inválida para usuário {Username}", model.Username);
                    ModelState.AddModelError(string.Empty, resultado.Usuario?.LockoutEnd > DateTime.UtcNow ? "Muitas tentativas inválidas. Login bloqueado por 5 minutos." : "Usuário ou senha incorretos.");
                    return View(model);
            }

            var user = resultado.Usuario!;
            var challenge = await CriarDesafioDeLoginAsync(user);
            if (challenge is null)
            {
                ModelState.AddModelError(string.Empty, "Não foi possível enviar o código agora. Tente novamente.");
                return View(model);
            }

            return View("VerifyLogin", new LoginVerificationViewModel
            {
                ChallengeToken = challenge,
                RememberMe = model.RememberMe,
                ReturnUrl = returnUrl
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("login-verification")]
        public async Task<IActionResult> VerifyLoginCode(LoginVerificationViewModel model)
        {
            if (!ModelState.IsValid || string.IsNullOrEmpty(model.ChallengeToken))
                return View("VerifyLogin", model);

            var challenge = await _context.LoginVerificationChallenges
                .SingleOrDefaultAsync(c => c.ChallengeTokenHash == HashChallengeToken(model.ChallengeToken)
                    && c.UsedAt == null);
            if (challenge is null)
                return FalhaVerificacao(model, "Código inválido ou expirado. Faça login novamente.", redirect: true);

            var now = DateTime.UtcNow;
            if (challenge.ExpiresAt <= now)
            {
                challenge.UsedAt = now;
                await _context.SaveChangesAsync();
                return FalhaVerificacao(model, "Código inválido ou expirado. Faça login novamente.", redirect: true);
            }

            var user = await _context.Users.SingleOrDefaultAsync(u => u.Id == challenge.UserId);
            if (user is null || !user.EmailConfirmado || user.SecurityStamp != challenge.SecurityStamp
                || (user.LockoutEnd.HasValue && user.LockoutEnd > now))
            {
                challenge.UsedAt = now;
                await _context.SaveChangesAsync();
                return FalhaVerificacao(model, "Código inválido ou expirado. Faça login novamente.", redirect: true);
            }

            string expectedCode;
            try
            {
                expectedCode = _dataProtectionProvider.CreateProtector("GestPro.LoginVerificationCode.v1")
                    .CreateProtector(challenge.ChallengeTokenHash)
                    .Unprotect(challenge.ProtectedCode);
            }
            catch (CryptographicException)
            {
                challenge.UsedAt = now;
                await _context.SaveChangesAsync();
                return FalhaVerificacao(model, "Código inválido ou expirado. Faça login novamente.", redirect: true);
            }

            var expectedBytes = Encoding.ASCII.GetBytes(expectedCode);
            var suppliedBytes = Encoding.ASCII.GetBytes(model.Code);
            if (expectedBytes.Length != suppliedBytes.Length
                || !CryptographicOperations.FixedTimeEquals(expectedBytes, suppliedBytes))
            {
                var attemptRecorded = await _context.LoginVerificationChallenges
                    .Where(c => c.Id == challenge.Id && c.UsedAt == null
                        && c.ExpiresAt > now && c.Attempts < 5)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(c => c.Attempts, c => c.Attempts + 1)
                        .SetProperty(c => c.UsedAt, c => c.Attempts >= 4 ? now : (DateTime?)null));
                if (attemptRecorded == 0)
                    return FalhaVerificacao(model, "Código inválido ou expirado. Faça login novamente.", redirect: true);

                var locked = await _context.LoginVerificationChallenges.AsNoTracking()
                    .AnyAsync(c => c.Id == challenge.Id && c.UsedAt != null);
                if (locked)
                    return FalhaVerificacao(model, "Limite de tentativas atingido. Faça login novamente.", redirect: true);

                ModelState.Remove(nameof(model.Code));
                ViewData["StatusMessage"] = "Código inválido ou expirado.";
                model.Code = string.Empty;
                return View("VerifyLogin", model);
            }

            var consumed = await _context.LoginVerificationChallenges
                .Where(c => c.Id == challenge.Id && c.UsedAt == null
                    && c.ExpiresAt > now && c.Attempts < 5)
                .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.UsedAt, now));
            if (consumed == 0)
                return FalhaVerificacao(model, "Código inválido ou expirado. Faça login novamente.", redirect: true);

            return await ConcluirLoginAsync(user, model.RememberMe, model.ReturnUrl);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("login-code-resend")]
        public async Task<IActionResult> ResendLoginCode(LoginVerificationViewModel model)
        {
            var tokenHash = HashChallengeToken(model.ChallengeToken);
            var challenge = await _context.LoginVerificationChallenges
                .SingleOrDefaultAsync(c => c.ChallengeTokenHash == tokenHash && c.UsedAt == null);
            var now = DateTime.UtcNow;
            if (challenge is null || challenge.ExpiresAt <= now)
                return FalhaVerificacao(model, "Não foi possível reenviar o código. Faça login novamente.", redirect: true);

            var user = await _context.Users.SingleOrDefaultAsync(u => u.Id == challenge.UserId);
            if (user is null || !user.EmailConfirmado || user.SecurityStamp != challenge.SecurityStamp)
            {
                challenge.UsedAt = now;
                await _context.SaveChangesAsync();
                return FalhaVerificacao(model, "Não foi possível reenviar o código. Faça login novamente.", redirect: true);
            }

            if (challenge.ResendCount >= 3)
            {
                ViewData["StatusMessage"] = "Limite de reenvios atingido. Faça login novamente para solicitar outro código.";
                ModelState.Remove(nameof(model.Code));
                model.Code = string.Empty;
                return View("VerifyLogin", model);
            }

            if (challenge.LastSentAt > now.AddMinutes(-2))
            {
                ViewData["StatusMessage"] = "Aguarde antes de solicitar outro código.";
                ModelState.Remove(nameof(model.Code));
                model.Code = string.Empty;
                return View("VerifyLogin", model);
            }

            var code = CriarCodigoDeVerificacao();
            var protectedCode = _dataProtectionProvider.CreateProtector("GestPro.LoginVerificationCode.v1")
                .CreateProtector(challenge.ChallengeTokenHash)
                .Protect(code);
            var updated = await _context.LoginVerificationChallenges
                .Where(c => c.Id == challenge.Id && c.UsedAt == null
                    && c.ResendCount == challenge.ResendCount
                    && c.LastSentAt == challenge.LastSentAt
                    && c.LastSentAt <= now.AddMinutes(-2)
                    && c.ResendCount < 3)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(c => c.ProtectedCode, protectedCode)
                    .SetProperty(c => c.ExpiresAt, now.AddMinutes(10))
                    .SetProperty(c => c.LastSentAt, now)
                    .SetProperty(c => c.ResendCount, c => c.ResendCount + 1)
                    .SetProperty(c => c.Attempts, 0));
            if (updated == 0)
            {
                ViewData["StatusMessage"] = "Aguarde antes de solicitar outro código.";
                ModelState.Remove(nameof(model.Code));
                model.Code = string.Empty;
                return View("VerifyLogin", model);
            }
            _context.Entry(challenge).State = EntityState.Detached;

            try
            {
                await _emailSender.SendLoginVerificationCodeAsync(user.Email, code);
            }
            catch (Exception exception) when (exception is HttpRequestException or SmtpException
                or InvalidOperationException or TaskCanceledException)
            {
                await _context.LoginVerificationChallenges
                    .Where(c => c.Id == challenge.Id && c.UsedAt == null)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.UsedAt, DateTime.UtcNow));
                _logger.LogError("Reenvio do código de login falhou para UserId {UserId}.", user.Id);
                return FalhaVerificacao(model, "Não foi possível reenviar o código. Faça login novamente.", redirect: true);
            }

            ViewData["StatusMessage"] = "Se o e-mail estiver acessível, um novo código foi enviado.";
            ModelState.Remove(nameof(model.Code));
            model.Code = string.Empty;
            return View("VerifyLogin", model);
        }

        private async Task<string?> CriarDesafioDeLoginAsync(User user)
        {
            if (!user.EmailConfirmado) return null;

            var now = DateTime.UtcNow;
            if (await _context.LoginVerificationChallenges.AnyAsync(c =>
                    c.UserId == user.Id && c.LastSentAt > now.AddMinutes(-2)))
                return null;

            var activeChallenges = await _context.LoginVerificationChallenges
                .Where(c => c.UserId == user.Id && c.UsedAt == null)
                .ToListAsync();
            foreach (var activeChallenge in activeChallenges)
                activeChallenge.UsedAt = now;

            var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            var tokenHash = HashChallengeToken(token);
            var code = CriarCodigoDeVerificacao();
            _context.LoginVerificationChallenges.Add(new LoginVerificationChallenge
            {
                UserId = user.Id,
                ChallengeTokenHash = tokenHash,
                ProtectedCode = _dataProtectionProvider.CreateProtector("GestPro.LoginVerificationCode.v1")
                    .CreateProtector(tokenHash).Protect(code),
                SecurityStamp = user.SecurityStamp,
                CreatedAt = now,
                LastSentAt = now,
                ExpiresAt = now.AddMinutes(10)
            });
            await _context.SaveChangesAsync();

            try
            {
                await _emailSender.SendLoginVerificationCodeAsync(user.Email, code);
                return token;
            }
            catch (Exception exception) when (exception is HttpRequestException or SmtpException
                or InvalidOperationException or TaskCanceledException)
            {
                var failedChallenge = await _context.LoginVerificationChallenges
                    .SingleAsync(c => c.ChallengeTokenHash == HashChallengeToken(token));
                failedChallenge.UsedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                _logger.LogError("Envio do código de login falhou para UserId {UserId} ({FailureType}).",
                    user.Id, exception.GetType().Name);
                return null;
            }
        }

        private async Task<IActionResult> ConcluirLoginAsync(User user, bool rememberMe, string? returnUrl)
        {
            var claimsIdentity = CriarIdentidade(user);
            var sessionHours = SessaoConfig.LerHoras(_configuration);
            SecurityStampCache.Invalidar(user.Id);

            var authProperties = new AuthenticationProperties
            {
                IsPersistent = rememberMe,
                ExpiresUtc = rememberMe
                    ? DateTimeOffset.UtcNow.AddDays(14)
                    : DateTimeOffset.UtcNow.AddHours(sessionHours)
            };

            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(claimsIdentity),
                authProperties);

            _logger.LogInformation("Login bem-sucedido para UserId {UserId} de {Ip}",
                user.Id, HttpContext.Connection.RemoteIpAddress);

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                return Redirect(returnUrl);

            return RedirectToAction("Index", "Dashboard");
        }

        private IActionResult FalhaVerificacao(
            LoginVerificationViewModel model, string message, bool redirect)
        {
            if (redirect)
            {
                TempData["ErrorMessage"] = message;
                return RedirectToAction(nameof(Login));
            }

            ModelState.AddModelError(string.Empty, message);
            model.Code = string.Empty;
            return View("VerifyLogin", model);
        }

        private static string CriarCodigoDeVerificacao() =>
            RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);

        private static string HashChallengeToken(string token) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

        [HttpGet]
        public IActionResult Register() => View();

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("register")]
        public async Task<IActionResult> Register(RegisterViewModel model)
        {
            if (!ModelState.IsValid) return View(model);
            var email = model.Email.Trim().ToLowerInvariant();
            var emailKey = Normalization.Key(email);
            if (await _context.Users.AnyAsync(u => u.EmailNormalized == emailKey))
            {
                ModelState.AddModelError(nameof(model.Email), "Este e-mail já está cadastrado.");
                return View(model);
            }

            var modo = ModoDeCadastroAtual();
            var user = new User
            {
                Username = CreateUsername(email),
                Email = email,
                FullName = model.FullName.Trim(),
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(model.Password),
                Role = "Vendedor",
                // Só o modo Aberto libera o acesso na hora. Nos demais a conta nasce
                // pendente — link por e-mail ou aprovação de um administrador.
                EmailConfirmado = modo == ModoDeCadastro.Aberto
            };
            var usernameKey = Normalization.Key(user.Username);
            while (await _context.Users.AnyAsync(u => u.UsernameNormalized == usernameKey))
            {
                user.Username = CreateUsername(email);
                usernameKey = Normalization.Key(user.Username);
            }

            _context.Users.Add(user);
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (DbErrors.IsDuplicateKeyViolation(ex))
            {
                // Corrida: outra requisição gravou o mesmo e-mail/usuário entre a
                // checagem acima e o INSERT. O índice único resolveu a disputa; o
                // usuário recebe a mensagem de negócio, não um 500.
                ModelState.AddModelError(nameof(model.Email), "Este e-mail já está cadastrado.");
                return View(model);
            }
            // O nome de usuário é gerado a partir do e-mail e não aparece em nenhum
            // e-mail: sem esta mensagem, quem se cadastra não tem como entrar nem
            // depois de confirmar a conta.
            if (modo != ModoDeCadastro.ConfirmacaoEmail)
            {
                TempData["SuccessMessage"] = modo == ModoDeCadastro.AprovacaoAdmin
                    ? $"Cadastro realizado. Seu usuário é '{user.Username}'. "
                      + "Aguarde a aprovação de um administrador para entrar."
                    : $"Cadastro realizado. Seu usuário é '{user.Username}'. Você já pode entrar.";
                return RedirectToAction(nameof(Login));
            }

            var confirmacaoEnviada = await SendConfirmationAsync(user);
            TempData["SuccessMessage"] = confirmacaoEnviada
                ? $"Cadastro realizado. Seu usuário é '{user.Username}'. Verifique seu e-mail para confirmar a conta."
                : $"Cadastro realizado. Seu usuário é '{user.Username}', mas o e-mail de confirmação não pôde ser enviado agora. "
                  + "Use a opção \"Reenviar confirmação\" na tela de acesso para receber o link.";
            return RedirectToAction(nameof(Login));
        }

        [HttpGet]
        // GET anônimo que consome token de confirmação: reutiliza a política
        // "availability" (30 req/min por IP) para impedir força bruta de tokens.
        [EnableRateLimiting("availability")]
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

            // Fora do modo de confirmação por e-mail não existe link a reenviar: a
            // resposta é a mesma (não revela se o e-mail existe), mas nada é enviado.
            if (ModoDeCadastroAtual() != ModoDeCadastro.ConfirmacaoEmail)
            {
                TempData["SuccessMessage"] = "Se o e-mail estiver cadastrado e pendente, um novo link será enviado.";
                return RedirectToAction(nameof(Login));
            }
            var emailKey = Normalization.Key(model.Email);
            var user = await _context.Users.SingleOrDefaultAsync(u => u.EmailNormalized == emailKey);
            if (user != null && !user.EmailConfirmado)
            {
                var recent = await _context.EmailConfirmationTokens.AnyAsync(t => t.UserId == user.Id && t.CreatedAt > DateTime.UtcNow.AddMinutes(-2));
                if (!recent) await SendConfirmationAsync(user);
            }
            TempData["SuccessMessage"] = "Se o e-mail estiver cadastrado e pendente, um novo link será enviado.";
            return RedirectToAction(nameof(Login));
        }

        /// <summary>
        /// Cria o token de confirmação e tenta enviar o e-mail.
        /// </summary>
        /// <returns><c>true</c> quando o e-mail saiu; <c>false</c> quando não havia link confiável ou o envio falhou.</returns>
        /// <remarks>
        /// A falha de envio não pode derrubar quem chamou: no cadastro o usuário já
        /// está gravado, e um 500 aqui deixava a pessoa com a conta criada e a tela
        /// de erro — tentar de novo só diria que o e-mail já existe. O fluxo de
        /// recuperação de senha já tratava a falha; este é o mesmo tratamento, para
        /// as duas trilhas do mesmo envio.
        /// </remarks>
        private async Task<bool> SendConfirmationAsync(User user)
        {
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            _context.EmailConfirmationTokens.Add(new EmailConfirmationToken { UserId = user.Id, TokenHash = HashToken(token), ExpiresAt = DateTime.UtcNow.AddHours(24) });
            await _context.SaveChangesAsync();
            var link = TryBuildAbsoluteLink(nameof(ConfirmEmail), new { userId = user.Id, token });
            // Sem link confiável não há o que enviar: falha fechada, já registrada.
            if (link == null) return false;

            try
            {
                await _emailSender.SendConfirmationAsync(user.Email, link);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha ao enviar e-mail de confirmação para {Email}", user.Email);
                return false;
            }
        }

        private static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

        /// <summary>Modo de cadastro configurado (padrão: confirmação por e-mail).</summary>
        private ModoDeCadastro ModoDeCadastroAtual() => PoliticaDeCadastro.Ler(_configuration);

        /// <summary>
        /// Monta o link absoluto usado nos e-mails. Se App:PublicUrl estiver
        /// configurado, usa esse host — sem ele, um atacante pode injetar um
        /// host falso via header Host/X-Forwarded-Host e roubar tokens de
        /// reset/confirmação redirecionando a vítima para um servidor próprio.
        /// Devolve <c>null</c> (falha fechada) quando não é possível montar o
        /// link com segurança; quem chama decide como avisar o usuário.
        /// </summary>
        private string? TryBuildAbsoluteLink(string action, object routeValues)
        {
            var publicUrl = _configuration["App:PublicUrl"];
            if (Uri.TryCreate(publicUrl, UriKind.Absolute, out var origin))
            {
                // HostString inclui a porta quando não é a padrão do esquema.
                var host = new HostString(origin.Host, origin.Port).Value;
                return Url.Action(action, "Account", routeValues, origin.Scheme, host, fragment: null)!;
            }

            // Sem App:PublicUrl o host viria do header Host/X-Forwarded-Host, que
            // o cliente controla: o link do e-mail apontaria para o domínio do
            // atacante e o token (na query string) vazaria. Fora do ambiente de
            // desenvolvimento o link simplesmente não é montado — mas derrubar o
            // boot do sistema inteiro por causa disso seria pior (ver Program.cs),
            // então quem chamar recebe null e trata.
            if (!_environment.IsDevelopment())
            {
                _logger.LogError(
                    "App:PublicUrl não configurado: não foi possível gerar o link de {Action} com segurança.",
                    action);
                return null;
            }

            return Url.Action(action, "Account", routeValues, Request.Scheme, Request.Host.Value, fragment: null)!;
        }

        private static string CreateUsername(string email)
        {
            var local = new string(email.Split('@')[0].Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
            local = local.Length >= 4 ? local[..Math.Min(local.Length, 16)] : "user";
            return $"{local}{RandomNumberGenerator.GetInt32(10, 99)}";
        }

        // Claims do cookie de sessão, compartilhados por Login e ChangePassword.
        private static ClaimsIdentity CriarIdentidade(User user) => new(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.GivenName, user.FullName),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim("SecurityStamp", user.SecurityStamp)
        ], CookieAuthenticationDefaults.AuthenticationScheme);

        [HttpGet]
        [EnableRateLimiting("availability")]
        public async Task<IActionResult> CheckAvailability(string? username, string? email)
        {
            var usernameTaken = !string.IsNullOrWhiteSpace(username)
                && await _context.Users.AnyAsync(u => u.UsernameNormalized == Normalization.Key(username));
            var emailTaken = !string.IsNullOrWhiteSpace(email)
                && await _context.Users.AnyAsync(u => u.EmailNormalized == Normalization.Key(email));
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
        [EnableRateLimiting("password-recovery")]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            var emailKey = Normalization.Key(model.Email);
            var user = await _context.Users.FirstOrDefaultAsync(u => u.EmailNormalized == emailKey);
            if (user != null)
            {
                var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                user.PasswordResetToken = HashToken(token);
                user.ResetTokenExpires = DateTime.UtcNow.AddHours(2);
                await _context.SaveChangesAsync();

                var link = TryBuildAbsoluteLink(nameof(ResetPassword), new { token, email = user.Email });
                if (link == null)
                {
                    // App:PublicUrl ausente: avisa em vez de estourar um 500 (o
                    // erro já foi registrado em TryBuildAbsoluteLink).
                    ModelState.AddModelError(string.Empty,
                        "Recuperação de senha indisponível no momento. Contate o administrador do sistema.");
                    return View(model);
                }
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
        // Tela de redefinição a partir do link do e-mail: mesmo limite de
        // confirmação, contra enumeração de tokens (o POST já usa
        // "password-recovery").
        [EnableRateLimiting("availability")]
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
        [EnableRateLimiting("password-recovery")]
        public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            var tokenHash = HashToken(model.Token);
            var emailKey = Normalization.Key(model.Email);
            var user = await _context.Users.FirstOrDefaultAsync(u => u.EmailNormalized == emailKey && u.PasswordResetToken == tokenHash);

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

            // Rotaciona o security stamp: qualquer sessão aberta com a senha
            // antiga é derrubada na próxima requisição pelo OnValidatePrincipal.
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            SecurityStampCache.Invalidar(user.Id);
            await _context.SaveChangesAsync();

            _logger.LogInformation("Senha redefinida para o usuário {UserId} de {Ip}. Security stamp rotacionado.",
                user.Id, HttpContext.Connection.RemoteIpAddress);

            TempData["SuccessMessage"] = "Senha redefinida com sucesso! Faça login com a nova senha.";
            return RedirectToAction("Login");
        }

        public IActionResult AccessDenied()
        {
            return View();
        }

        [Authorize]
        [HttpGet]
        public IActionResult ChangePassword() => View();

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("login")]
        public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            var userId = _userContext.UserId;
            var user = await _context.Users.FindAsync(userId);
            if (user == null)
                return RedirectToAction(nameof(Login));

            if (!BCrypt.Net.BCrypt.Verify(model.CurrentPassword, user.PasswordHash))
            {
                ModelState.AddModelError(nameof(model.CurrentPassword), "A senha atual está incorreta.");
                return View(model);
            }

            if (BCrypt.Net.BCrypt.Verify(model.NewPassword, user.PasswordHash))
            {
                ModelState.AddModelError(nameof(model.NewPassword), "A nova senha deve ser diferente da atual.");
                return View(model);
            }

            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(model.NewPassword);

            // Rotaciona o stamp: as demais sessões abertas são derrubadas na
            // próxima requisição. A sessão atual recebe um cookie novo com o
            // stamp atualizado, senão o próprio usuário seria deslogado.
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            SecurityStampCache.Invalidar(user.Id);
            await _context.SaveChangesAsync();

            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(CriarIdentidade(user)),
                // ExpiresUtc da fonte única (SessaoConfig); lido em tempo de
                // request porque o ExpireTimeSpan do boot ignora overrides
                // posteriores de configuração.
                new AuthenticationProperties
                {
                    IsPersistent = false,
                    ExpiresUtc = DateTimeOffset.UtcNow.AddHours(SessaoConfig.LerHoras(_configuration))
                });

            _logger.LogInformation("Senha alterada pelo próprio usuário {UserId} de {Ip}. Security stamp rotacionado.",
                user.Id, HttpContext.Connection.RemoteIpAddress);

            TempData["SuccessMessage"] = "Senha alterada com sucesso! As outras sessões foram encerradas.";
            return RedirectToAction("Index", "Dashboard");
        }
    }
}
