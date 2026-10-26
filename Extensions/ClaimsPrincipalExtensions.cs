using System.Security.Claims;

namespace GestPro.Extensions
{
    /// <summary>
    /// Leitura segura do id do usuário autenticado. O claim NameIdentifier só
    /// existe em cookies emitidos pelo próprio sistema; um cookie forjado ou
    /// antigo sem ele derrubava a requisição com FormatException (500) por
    /// causa do <c>int.Parse(claim!)</c>. Aqui o parse é tolerante: devolve
    /// <c>null</c> quando o claim está ausente ou não é um número.
    /// </summary>
    public static class ClaimsPrincipalExtensions
    {
        public static int? GetUserId(this ClaimsPrincipal user)
        {
            var raw = user?.FindFirstValue(ClaimTypes.NameIdentifier);
            return int.TryParse(raw, out var id) ? id : null;
        }
    }
}
