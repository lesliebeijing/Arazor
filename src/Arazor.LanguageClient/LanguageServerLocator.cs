namespace Arazor.LanguageClient;

/// <summary>Where the language server and dotnet are, for an editor that starts the server itself (<see cref="LanguageServerClient.StartAsync"/>).</summary>
public static class LanguageServerLocator
{
    /// <summary>The name of the variable that says where the server is: the full path of Arazor.LanguageServer.dll.</summary>
    public const string ServerVariable = "ARAZOR_LANGUAGE_SERVER";

    /// <summary>The name of the variable that says which dotnet to start it with.</summary>
    public const string DotnetVariable = "ARAZOR_DOTNET";

    /// <summary>
    /// The server's assembly: where <see cref="ServerVariable"/> says, else next to the application (in its folder, or in
    /// <c>server/</c> or <c>lsp/</c> under it — where a publish of the server is put), else where this repository builds it.
    /// Null where there is none.
    /// </summary>
    public static string? FindServer()
    {
        var configured = Environment.GetEnvironmentVariable(ServerVariable);
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return Path.GetFullPath(configured);

        foreach (var folder in new[] { AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "server"), Path.Combine(AppContext.BaseDirectory, "lsp") })
        {
            var candidate = Path.Combine(folder, "Arazor.LanguageServer.dll");
            if (File.Exists(candidate)) return candidate;
        }

        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var directory = new DirectoryInfo(start); directory != null; directory = directory.Parent)
            {
                if (!File.Exists(Path.Combine(directory.FullName, "Arazor.slnx"))) continue;
                foreach (var configuration in new[] { "Debug", "Release" })
                {
                    var candidate = Path.Combine(directory.FullName, "src", "Arazor.LanguageServer", "bin", configuration, "net10.0", "Arazor.LanguageServer.dll");
                    if (File.Exists(candidate)) return candidate;
                }
                break;
            }
        }
        return null;
    }

    /// <summary>The dotnet to start the server with: where <see cref="DotnetVariable"/> says, else DOTNET_ROOT's, else the one on the PATH. Null where there is none.</summary>
    public static string? FindDotnet()
    {
        var executable = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        var configured = Environment.GetEnvironmentVariable(DotnetVariable);
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return Path.GetFullPath(configured);
        var root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrWhiteSpace(root))
        {
            var candidate = Path.Combine(root, executable);
            if (File.Exists(candidate)) return candidate;
        }
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(folder, executable);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
