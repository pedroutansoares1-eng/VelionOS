using System.Security.Claims;
using GestPro.Extensions;

namespace GestPro.Services
{
    // Única fonte de parse continua sendo ClaimsPrincipalExtensions.GetUserId.
    public sealed class HttpUserContext : IUserContext
    {
        private readonly IHttpContextAccessor _accessor;

        public HttpUserContext(IHttpContextAccessor accessor)
        {
            _accessor = accessor;
        }

        private ClaimsPrincipal Principal =>
            _accessor.HttpContext?.User
            ?? throw new InvalidOperationException("IUserContext fora de um request HTTP.");

        public int UserId =>
            Principal.GetUserId()
            ?? throw new InvalidOperationException(
                "Usuário autenticado sem NameIdentifier válido no cookie de sessão.");

        public string Papel => Principal.FindFirstValue(ClaimTypes.Role) ?? "";
        public bool EhVendedor => Papel == "Vendedor";
        public bool EhAdmin => Papel == "Admin";
    }
}
