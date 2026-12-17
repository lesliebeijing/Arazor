namespace Forge.Debugging;

public static class NetcoredbgLocator
{
    public static string? Find()
    {
        var configured = Environment.GetEnvironmentVariable("FORGE_NETCOREDBG");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return Path.GetFullPath(configured);

        var executable = OperatingSystem.IsWindows() ? "netcoredbg.exe" : "netcoredbg";
        foreach (var candidate in new[]
                 {
                     Path.Combine(AppContext.BaseDirectory, "tools", "netcoredbg", executable),
                     Path.Combine(AppContext.BaseDirectory, "netcoredbg", executable),
                 })
        {
            if (File.Exists(candidate)) return candidate;
        }
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "")
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(folder, executable);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
