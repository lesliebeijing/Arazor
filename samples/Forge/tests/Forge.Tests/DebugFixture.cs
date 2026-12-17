using System.Diagnostics;
using System.Text;
using Xunit;

namespace Forge.Tests;

internal static class DebugFixture
{
    public static string Root => Path.Combine(LspProbeClient.RepoRoot(), "samples", "Forge", "Probes", "Fixtures", "Forge.DebugFixture");

    public static string Project => Path.Combine(Root, "Forge.DebugFixture.csproj");

    public static string ArazorSource => Path.Combine(Root, "ProbeComponent.arazor");

    public static string ProgramSource => Path.Combine(Root, "Program.cs");

    public static string TargetPath => Path.Combine(Root, "bin", "Debug", "net10.0", "Forge.DebugFixture.dll");

    public static string GetNetcoredbg()
    {
        var path = Environment.GetEnvironmentVariable("FORGE_NETCOREDBG");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            Assert.Skip("Set FORGE_NETCOREDBG to the netcoredbg executable to run the Forge M0 debugger probes.");
        return path;
    }

    public static async Task<string> BuildDebugAsync(ITestOutputHelper output)
    {
        var start = new ProcessStartInfo(LspProbeClient.DotnetPath())
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Root,
        };
        start.ArgumentList.Add("build");
        start.ArgumentList.Add(Project);
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("Debug");
        start.ArgumentList.Add("--nologo");
        start.ArgumentList.Add("-p:NuGetAudit=false");
        start.ArgumentList.Add("-getProperty:TargetPath");
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start dotnet build.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        output.WriteLine(stdout);
        if (stderr.Length > 0) output.WriteLine("stderr: " + stderr);
        Assert.Equal(0, process.ExitCode);
        var target = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .LastOrDefault(line => line.EndsWith("Forge.DebugFixture.dll", StringComparison.Ordinal));
        Assert.NotNull(target);
        Assert.True(File.Exists(target), "Target path returned by dotnet build does not exist: " + target);
        Assert.Equal(Path.GetFullPath(TargetPath), Path.GetFullPath(target!));
        return target!;
    }
}
