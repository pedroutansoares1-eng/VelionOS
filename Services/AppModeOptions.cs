using System.Reflection;

namespace GestPro.Services;

/// <summary>
/// Modo de execução da aplicação (Web/Cloud padrão vs Local-First desktop/single-user).
/// </summary>
public sealed class AppModeOptions
{
    public bool IsLocal { get; }
    public bool OpenBrowser { get; }
    public string DataDirectory { get; }
    public string DbPath { get; }
    public int? RequestedPort { get; }

    private AppModeOptions(
        bool isLocal,
        bool openBrowser,
        string dataDirectory,
        string dbPath,
        int? requestedPort)
    {
        IsLocal = isLocal;
        OpenBrowser = openBrowser;
        DataDirectory = dataDirectory;
        DbPath = dbPath;
        RequestedPort = requestedPort;
    }

    public static AppModeOptions Resolve(string[] args, IConfiguration configuration)
    {
        var hasLocalFlag = args.Any(a => string.Equals(a, "--local", StringComparison.OrdinalIgnoreCase));
        var hasServerFlag = args.Any(a => string.Equals(a, "--server", StringComparison.OrdinalIgnoreCase));
        var hasNoBrowserFlag = args.Any(a => string.Equals(a, "--no-browser", StringComparison.OrdinalIgnoreCase));
        var requestedPort = ParsePortArg(args);

        var configMode = configuration["App:Modo"]?.Trim();
        var envLocal = configuration["VELION_LOCAL"] ?? Environment.GetEnvironmentVariable("VELION_LOCAL");
        var assemblyLocalDefault = typeof(AppModeOptions).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Any(attr => string.Equals(attr.Key, "VelionLocalDefault", StringComparison.Ordinal)
                && string.Equals(attr.Value, "true", StringComparison.OrdinalIgnoreCase));

        bool isLocal;
        if (hasServerFlag)
        {
            isLocal = false;
        }
        else if (hasLocalFlag)
        {
            isLocal = true;
        }
        else if (string.Equals(configMode, "Web", StringComparison.OrdinalIgnoreCase)
            || string.Equals(configMode, "Server", StringComparison.OrdinalIgnoreCase))
        {
            isLocal = false;
        }
        else if (string.Equals(configMode, "Local", StringComparison.OrdinalIgnoreCase))
        {
            isLocal = true;
        }
        else if (string.Equals(envLocal?.Trim(), "1", StringComparison.Ordinal)
            || string.Equals(envLocal?.Trim(), "true", StringComparison.OrdinalIgnoreCase))
        {
            isLocal = true;
        }
        else
        {
            isLocal = assemblyLocalDefault;
        }

        var dataDirectory = string.Empty;
        var dbPath = string.Empty;
        if (isLocal)
        {
            var customDir = configuration["VELION_DATA_DIR"] ?? Environment.GetEnvironmentVariable("VELION_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(customDir))
            {
                dataDirectory = Path.GetFullPath(customDir.Trim());
            }
            else
            {
                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrWhiteSpace(localAppData))
                {
                    localAppData = Directory.GetCurrentDirectory();
                }

                dataDirectory = Path.Combine(localAppData, "VelionOS");
            }

            dbPath = Path.Combine(dataDirectory, "velion.db");
        }

        return new AppModeOptions(
            isLocal: isLocal,
            openBrowser: isLocal && !hasNoBrowserFlag,
            dataDirectory: dataDirectory,
            dbPath: dbPath,
            requestedPort: requestedPort);
    }

    private static int? ParsePortArg(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            string? rawPort = null;
            if (arg.StartsWith("--port=", StringComparison.OrdinalIgnoreCase))
            {
                rawPort = arg["--port=".Length..];
            }
            else if (string.Equals(arg, "--port", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                rawPort = args[i + 1];
            }

            if (int.TryParse(rawPort, out var port) && port is > 0 and <= 65535)
            {
                return port;
            }
        }

        return null;
    }
}
