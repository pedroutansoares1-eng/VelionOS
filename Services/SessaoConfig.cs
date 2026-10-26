using Microsoft.Extensions.Configuration;

namespace GestPro.Services
{
    /// <summary>Fonte única da duração da sessão (Session:Hours ou
    /// GESTPRO_SESSION_HOURS), validada na faixa 1..720; fora da faixa cai
    /// para o padrão. Consumida por Program.cs, Login e ChangePassword.</summary>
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
