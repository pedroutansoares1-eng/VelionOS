namespace GestPro.Services
{
    /// <summary>
    /// Contexto do usuário autenticado, resolvido do IHttpContextAccessor.
    /// Elimina a repetição de User.GetUserId() + redirect-to-login nos
    /// controllers (todos [Authorize]; um cookie sem NameIdentifier válido é
    /// rejeitado antes disso pelo OnValidatePrincipal).
    /// </summary>
    public interface IUserContext
    {
        /// <summary>Id do usuário autenticado. Lança se ausente — só ocorre
        /// fora de um request autenticado, caso impossível nos controllers.</summary>
        int UserId { get; }

        /// <summary>Role claim do usuário ("" quando ausente).</summary>
        string Papel { get; }

        bool EhVendedor { get; }
        bool EhAdmin { get; }
    }
}
