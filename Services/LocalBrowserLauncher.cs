using System.Diagnostics;

namespace GestPro.Services;

/// <summary>
/// Abre a URL local no navegador padrão do sistema operacional quando o app
/// sobe em modo Local-First (ignorando silenciosamente ambientes headless).
/// </summary>
public static class LocalBrowserLauncher
{
    public static string? ResolvePreferredUrl(ICollection<string>? addresses)
    {
        if (addresses is null || addresses.Count == 0)
        {
            return null;
        }

        var raw = addresses.FirstOrDefault(a => a.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            ?? addresses.First();

        if (!Uri.TryCreate(raw.Replace("://[::]:", "://localhost:").Replace("://0.0.0.0:", "://localhost:"), UriKind.Absolute, out var uri))
        {
            return raw;
        }

        var host = string.Equals(uri.Host, "127.0.0.1", StringComparison.Ordinal)
            ? "localhost"
            : uri.Host;
        var builder = new UriBuilder(uri) { Host = host };
        return builder.Uri.GetLeftPart(UriPartial.Authority);
    }

    public static void TryOpen(string url, ILogger? logger = null)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                return;
            }

            if (OperatingSystem.IsMacOS())
            {
                Process.Start(new ProcessStartInfo("open", url) { UseShellExecute = false });
                return;
            }

            if (OperatingSystem.IsLinux())
            {
                if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))
                    && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
                {
                    return;
                }

                Process.Start(new ProcessStartInfo("xdg-open", url)
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                });
            }
        }
        catch (Exception ex)
        {
            logger?.LogDebug(ex, "Não foi possível abrir o navegador automaticamente para {Url}.", url);
        }
    }
}
