using Microsoft.Extensions.Caching.Memory;

namespace GestPro.Services
{
    /// <summary>
    /// Cache de curto prazo (30 s) da validação do SecurityStamp: enquanto na
    /// mesma janela o cookie apresentar o claim visto no banco, o
    /// OnValidatePrincipal não consulta Users de novo. Pontos que rotacionam
    /// o stamp chamam Invalidar para derrubar as sessões abertas na hora.
    /// </summary>
    public static class SecurityStampCache
    {
        private static readonly MemoryCache Entradas = new(new MemoryCacheOptions());
        private static readonly TimeSpan Duracao = TimeSpan.FromSeconds(30);

        /// <summary>Afirma se o claim já foi confirmado no banco nos últimos 30 s;
        /// na primeira validação, grava o claim e devolve false (consultar banco).</summary>
        public static bool Valido(int userId, string stampClaim)
        {
            var chave = $"secstamp:{userId}";
            if (Entradas.TryGetValue(chave, out var cached)
                && string.Equals(cached as string, stampClaim, StringComparison.Ordinal))
            {
                return true;
            }
            Entradas.Set(chave, stampClaim, DateTimeOffset.UtcNow.Add(Duracao));
            return false;
        }

        public static void Invalidar(int userId) => Entradas.Remove($"secstamp:{userId}");
    }
}
