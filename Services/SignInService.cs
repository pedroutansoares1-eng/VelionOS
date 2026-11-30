using GestPro.Data;
using GestPro.Models;
using Microsoft.EntityFrameworkCore;

namespace GestPro.Services
{
    /// <summary>Resultado tipado da tentativa de login.</summary>
    public enum ResultadoLogin
    {
        Ok,
        Bloqueado,
        Pendente,
        SenhaInvalida
    }

    /// <summary>
    /// Resultado da autenticação. <see cref="Usuario"/> traz a entidade rastreada
    /// (com estado de lockout atualizado); é <see langword="null"/> apenas quando
    /// o identificador não existe e a senha falhou.
    /// </summary>
    public sealed record ResultadoAutenticacao(ResultadoLogin Resultado, User? Usuario);

    public interface ISignInService
    {
        /// <summary>
        /// Verifica credenciais e aplica lockout de contas. As mensagens ao
        /// usuário e a trilha de auditoria ficam com quem chama.
        /// </summary>
        Task<ResultadoAutenticacao> TentarAutenticarAsync(string identificador, string senha);
    }

    public sealed class SignInService : ISignInService
    {
        // Hash bcrypt dummy: sempre verificado quando o usuário não existe, para
        // que o tempo de resposta do login não revele se o username está
        // cadastrado (enumeração por timing).
        private static readonly string DummyPasswordHash =
            BCrypt.Net.BCrypt.HashPassword("dummy-timing-equalizer", workFactor: 11);

        private readonly AppDbContext _context;

        public SignInService(AppDbContext context) => _context = context;

        public async Task<ResultadoAutenticacao> TentarAutenticarAsync(string identificador, string senha)
        {
            var identificadorKey = Normalization.Key(identificador);
            // Se um identificador coincidir com o username de uma conta e o
            // e-mail de outra, o username prevalece para evitar trocar de conta.
            var user = await _context.Users
                .Where(u => u.UsernameNormalized == identificadorKey || u.EmailNormalized == identificadorKey)
                .OrderByDescending(u => u.UsernameNormalized == identificadorKey)
                .FirstOrDefaultAsync();
            if (user?.LockoutEnabled == true && user.LockoutEnd > DateTime.UtcNow)
            {
                return new(ResultadoLogin.Bloqueado, user);
            }

            // BCrypt roda mesmo quando o usuário não existe (hash dummy), para
            // igualar o tempo de resposta e evitar enumeração de contas.
            var validPassword = BCrypt.Net.BCrypt.Verify(senha, user?.PasswordHash ?? DummyPasswordHash)
                && user != null;
            if (validPassword && !user!.EmailConfirmado)
            {
                return new(ResultadoLogin.Pendente, user);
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
                return new(ResultadoLogin.SenhaInvalida, user);
            }
            if (user!.AccessFailedCount != 0 || user.LockoutEnd != null)
            {
                user.AccessFailedCount = 0;
                user.LockoutEnd = null;
                await _context.SaveChangesAsync();
            }

            return new(ResultadoLogin.Ok, user);
        }
    }
}
