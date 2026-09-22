using System.ComponentModel.DataAnnotations;
using DnsClient;

namespace GestPro.Services;

public static class ValidadorEmail
{
    private static readonly string[] DominiosDescartaveis = { "mailinator.com", "tempmail", "10minutemail.com", "guerrillamail.com", "yopmail.com", "trashmail.com" };

    public static bool FormatoValido(string? email) => !string.IsNullOrWhiteSpace(email) && new EmailAddressAttribute().IsValid(email);

    public static bool DominioDescartavel(string? email)
    {
        var dominio = email?.Split('@').LastOrDefault()?.ToLowerInvariant();
        return dominio != null && DominiosDescartaveis.Any(d => dominio == d || dominio.EndsWith("." + d));
    }

    public static bool DominioExiste(string email)
    {
        var dominio = email.Split('@').LastOrDefault();
        if (string.IsNullOrWhiteSpace(dominio) || DominioDescartavel(email)) return false;
        try
        {
            var lookup = new LookupClient(new LookupClientOptions { Timeout = TimeSpan.FromSeconds(3) });
            return lookup.Query(dominio, QueryType.MX).Answers.MxRecords().Any();
        }
        catch { return false; }
    }
}
