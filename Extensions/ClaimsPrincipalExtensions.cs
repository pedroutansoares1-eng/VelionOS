using System.Security.Claims;

namespace GestPro.Extensions
{
    /// <summary>Id do usuário autenticado; <c>null</c> se o claim
    /// NameIdentifier estiver ausente ou não for numérico (cookie forjado ou
    /// legado). Nunca estoura FormatException (500), como o int.Parse anterior.</summary>
    public static class ClaimsPrincipalExtensions
    {
        public static int? GetUserId(this ClaimsPrincipal user)
        {
            var raw = user?.FindFirstValue(ClaimTypes.NameIdentifier);
            return int.TryParse(raw, out var id) ? id : null;
        }
    }
}
