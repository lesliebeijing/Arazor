namespace Forge.Lsp;

public static class LanguageServerLocator
{
    public static string? FindArazorServer()
    {
        var configured = Environment.GetEnvironmentVariable("FORGE_ARAZOR_LSP");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return Path.GetFullPath(configured);

        var local = Path.Combine(AppContext.BaseDirectory, "lsp", "Arazor.LanguageServer.dll");
        if (File.Exists(local)) return local;

        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var directory = new DirectoryInfo(start);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "Arazor.slnx")))
                {
                    foreach (var configuration in new[] { "Debug", "Release" })
                    {
                        var candidate = Path.Combine(directory.FullName, "src", "Arazor.LanguageServer", "bin",
                            configuration, "net10.0", "Arazor.LanguageServer.dll");
                        if (File.Exists(candidate)) return candidate;
                    }
                    break;
                }
                directory = directory.Parent;
            }
        }
        return null;
    }

    public static string? FindDotnet()
    {
        var configured = Environment.GetEnvironmentVariable("FORGE_DOTNET_PATH");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return Path.GetFullPath(configured);
        var root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrWhiteSpace(root))
        {
            var candidate = Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
            if (File.Exists(candidate)) return candidate;
        }
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "")
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(folder, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
