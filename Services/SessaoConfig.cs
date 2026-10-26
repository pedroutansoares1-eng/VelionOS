using Microsoft.Extensions.Configuration;

namespace GestPro.Services
{
    /// <summary>
    /// Fonte única da duração da sessão (<c>Session:Hours</c> ou
    /// <c>GESTPRO_SESSION_HOURS</c>). O valor é validado na faixa 1..720
    /// (30 dias): fora dela cai para o padrão, evitando que um valor inválido
    /// no painel do provedor derrube ou estique a sessão sem controle.
    /// Antes a mesma fórmula (e o mesmo teto 8h gravado no código) estava
    /// duplicada entre Program.cs, Login e ChangePassword.
    /// </summary>
    public static class SessaoConfig
    {
        public const int HorasPadrao = 8;

        public static int LerHoras(IConfiguration configuration)
        {
            var texto = configuration["Session:Hours"]
                ?? Environment.GetEnvironmentVariable("GESTPRO_SESSION_HOURS");
            return int.TryParse(texto, out var h) && h is >= 1 and <= 720 ? h : HorasPadrao;
        }
    }
}
