using System.Diagnostics;
using System.Text;

namespace Forge.Services;

public sealed record BuildOutputLine(string Text, bool IsError);

public sealed class BuildResult
{
    public int ExitCode { get; init; }

    public bool Cancelled { get; init; }

    public string? TargetPath { get; init; }
}

public sealed class DotnetBuildService
{
    public static async Task<BuildResult> BuildAsync(
        string dotnetPath, string projectPath, Action<BuildOutputLine> onLine, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(dotnetPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(projectPath) ?? Environment.CurrentDirectory,
        };
        start.ArgumentList.Add("build");
        start.ArgumentList.Add(projectPath);
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("Debug");
        start.ArgumentList.Add("--nologo");
        start.ArgumentList.Add("-getProperty:TargetPath");
        start.ArgumentList.Add("-p:NuGetAudit=false");

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start dotnet build.");
        var targetFound = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stdout = ReadLinesAsync(process.StandardOutput, onLine, targetFound, cancellationToken);
        var stderr = ReadLinesAsync(process.StandardError, onLine, null, cancellationToken);
        using var cancelled = cancellationToken.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); } catch { }
        });

        var wasCancelled = false;
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            wasCancelled = true;
            try { await process.WaitForExitAsync().ConfigureAwait(false); } catch { }
        }
        await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        var targetPath = targetFound.Task.IsCompletedSuccessfully ? targetFound.Task.Result : null;
        return new BuildResult
        {
            ExitCode = wasCancelled ? -1 : process.ExitCode,
            Cancelled = wasCancelled,
            TargetPath = targetPath,
        };
    }

    public static async Task<int> RunAsync(
        string dotnetPath, string targetPath, string stackWorkingDirectory,
        IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment,
        Action<BuildOutputLine> onLine, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(dotnetPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = stackWorkingDirectory,
        };
        start.ArgumentList.Add(targetPath);
        foreach (var argument in args) start.ArgumentList.Add(argument);
        foreach (var (key, value) in environment) start.Environment[key] = value;

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the application.");
        var stdout = ReadLinesAsync(process.StandardOutput, onLine, null, cancellationToken);
        var stderr = ReadLinesAsync(process.StandardError, onLine, null, cancellationToken);
        using var cancelled = cancellationToken.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); } catch { }
        });
        var wasCancelled = false;
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            wasCancelled = true;
            try { await process.WaitForExitAsync().ConfigureAwait(false); } catch { }
        }
        await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        return wasCancelled ? -1 : process.ExitCode;
    }

    private static async Task ReadLinesAsync(
        StreamReader reader, Action<BuildOutputLine> onLine, TaskCompletionSource<string?>? targetFound, CancellationToken cancellationToken)
    {
        while (true)
        {
            string? line;
            try
            {
                line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (line == null) break;
            onLine(new BuildOutputLine(line, false));
            if (targetFound is not null && line.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                Path.IsPathRooted(line) && File.Exists(line.Trim()))
            {
                targetFound.TrySetResult(line.Trim());
            }
        }
    }
}
