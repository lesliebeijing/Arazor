using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Arazor.LanguageServer.Projects;

/// <summary>
/// Asks the user's own SDK what a project compiles: <c>dotnet msbuild</c>, run as a design-time build, writing the
/// items and properties out as JSON. It is the MSBuild, the targets and the SDK the user builds with (the working
/// directory is the project's, so its global.json picks the SDK), in a process of its own: when it fails, the
/// language server is not what goes down.
/// </summary>
public sealed class MsBuildProjectLoader : IProjectLoader
{
    private static readonly Regex ErrorLine = new(@"(?im)^.*\b(?:error|错误)\s+([A-Z]+\d+)\s*:\s*(.+?)\s*$", RegexOptions.Compiled);

    // What the compiler is given, as a design-time build works it out: nothing is compiled and no analyzer runs. The
    // analyzers are listed all the same, for the source generators among them.
    private static readonly string[] CompilerInputs =
    {
        "-target:Compile", "-p:DesignTimeBuild=true", "-p:SkipCompilerExecution=true", "-p:SkipAnalyzers=true",
        "-getItem:Compile;ReferencePath;AdditionalFiles;Analyzer;EditorConfigFiles;ProjectReference",
        "-getProperty:LangVersion;DefineConstants;Nullable;RootNamespace;TargetFramework;TargetPath;" +
        "NoWarn;WarningsAsErrors;WarningsNotAsErrors;TreatWarningsAsErrors;WarningLevel;GenerateDocumentationFile",
    };

    // A design-time build of a project whose packages changed still "succeeds", without them and without a word.
    // What was restored has to be at least as new as everything that says what to restore.
    private static readonly string[] InputsInProjectDirectory = { "*.props", "*.targets", "global.json", "nuget.config", "NuGet.Config", "packages.lock.json" };
    private static readonly string[] InputsAboveProject = { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "global.json", "nuget.config", "NuGet.Config" };

    private readonly string _dotnet;
    private readonly TimeSpan _timeout;

    public MsBuildProjectLoader(string dotnet = "dotnet", TimeSpan? timeout = null)
    {
        _dotnet = dotnet;
        _timeout = timeout ?? TimeSpan.FromMinutes(2);
    }

    public string? FindProject(string documentPath)
    {
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(documentPath));
            while (!string.IsNullOrEmpty(directory))
            {
                var project = Directory.EnumerateFiles(directory, "*.csproj").OrderBy(path => path, StringComparer.Ordinal).FirstOrDefault();
                if (project != null) return project;
                directory = Path.GetDirectoryName(directory);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A path that cannot be looked at has no project that can be found.
        }
        return null;
    }

    public async Task<ProjectLoadResult> LoadAsync(string projectPath, CancellationToken cancellation)
    {
        projectPath = Path.GetFullPath(projectPath);
        var directory = Path.GetDirectoryName(projectPath)!;

        // A project with several target frameworks has no "Compile" target until it is given one.
        var arguments = CompilerInputs.ToList();
        var run = await RunAsync(directory, projectPath, arguments, cancellation).ConfigureAwait(false);
        if (run.Failure != null) return ProjectLoadResult.Failed(run.Failure);
        if (HasError(run, "MSB4057"))
        {
            var frameworks = await RunAsync(directory, projectPath, new[] { "-getProperty:TargetFrameworks" }, cancellation).ConfigureAwait(false);
            if (frameworks.Failure != null) return ProjectLoadResult.Failed(frameworks.Failure);
            var listed = Read(frameworks)?.Properties.GetValueOrDefault("TargetFrameworks") ?? string.Empty;
            var first = listed.Split(';').Select(part => part.Trim()).FirstOrDefault(part => part.Length > 0);
            if (first == null) return ProjectLoadResult.Failed(Describe(run, directory));

            arguments.Add("-p:TargetFramework=" + first);
            run = await RunAsync(directory, projectPath, arguments, cancellation).ConfigureAwait(false);
            if (run.Failure != null) return ProjectLoadResult.Failed(run.Failure);
        }

        // Not restored yet, or changed since: do what the user's next build does first. On its own, because the
        // restore of a project with several frameworks restores all of them.
        var warning = string.Empty;
        if (NeedsRestore(projectPath))
        {
            var restored = await RunAsync(directory, projectPath, new[] { "-target:Restore" }, cancellation).ConfigureAwait(false);
            if (restored.ExitCode == 0)
            {
                run = await RunAsync(directory, projectPath, arguments, cancellation).ConfigureAwait(false);
                if (run.Failure != null) return ProjectLoadResult.Failed(run.Failure);
            }
            else
            {
                warning = "还原（dotnet restore）没有成功，用的是上一次还原的结果：" + Describe(restored, directory);
            }
        }

        return Read(run) is { } output ? From(output, projectPath, directory, warning) : ProjectLoadResult.Failed(Describe(run, directory));
    }

    private static ProjectLoadResult From(Output output, string projectPath, string directory, string warning)
    {
        string Full(string path) => Path.GetFullPath(path, directory);
        var references = output.Items("ReferencePath").Select(Full).Distinct(Paths.Comparison).ToList();
        var sources = output.Items("Compile").Select(Full).Distinct(Paths.Comparison).ToList();
        var additional = output.Items("AdditionalFiles").Select(Full).Distinct(Paths.Comparison).ToList();
        var markup = additional.Where(path => path.EndsWith(".arazor", StringComparison.OrdinalIgnoreCase)).ToList();
        var analyzers = output.Items("Analyzer").Select(Full).Distinct(Paths.Comparison).ToList();
        var editorConfigs = output.Items("EditorConfigFiles").Select(Full).Distinct(Paths.Comparison).ToList();
        var projectReferences = output.Items("ProjectReference").Select(Full).Distinct(Paths.Comparison).ToList();

        var properties = output.Properties;
        IReadOnlyList<string> List(string name)
            => properties.GetValueOrDefault(name, string.Empty).Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(item => item.Trim()).Where(item => item.Length > 0).ToList();
        bool Flag(string name) => string.Equals(properties.GetValueOrDefault(name, string.Empty).Trim(), "true", StringComparison.OrdinalIgnoreCase);
        var options = new ProjectOptions(properties.GetValueOrDefault("RootNamespace", string.Empty),
            properties.GetValueOrDefault("LangVersion", "latest"), properties.GetValueOrDefault("Nullable", "enable"), List("DefineConstants"))
        {
            NoWarn = List("NoWarn"),
            WarningsAsErrors = List("WarningsAsErrors"),
            WarningsNotAsErrors = List("WarningsNotAsErrors"),
            TreatWarningsAsErrors = Flag("TreatWarningsAsErrors"),
            WarningLevel = int.TryParse(properties.GetValueOrDefault("WarningLevel", string.Empty), out var level) ? level : 4,
            DocumentationFile = Flag("GenerateDocumentationFile"),
        };
        var outputAssembly = properties.GetValueOrDefault("TargetPath", string.Empty).Trim();
        return new ProjectLoadResult(new ProjectSnapshot(projectPath, references, sources, markup, options, analyzers, additional, editorConfigs,
            outputAssembly.Length == 0 ? null : Full(outputAssembly), projectReferences), null, warning.Length == 0 ? null : warning);
    }

    private static bool NeedsRestore(string projectPath)
    {
        try
        {
            var assets = Path.Combine(Path.GetDirectoryName(projectPath)!, "obj", "project.assets.json");
            if (!File.Exists(assets)) return true;
            var restored = File.GetLastWriteTimeUtc(assets);
            return Inputs(projectPath).Any(input => File.GetLastWriteTimeUtc(input) > restored);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static IEnumerable<string> Inputs(string projectPath)
    {
        var directory = Path.GetDirectoryName(projectPath);
        for (var top = true; directory != null; directory = Path.GetDirectoryName(directory), top = false)
        {
            foreach (var name in top ? InputsInProjectDirectory : InputsAboveProject)
            {
                foreach (var input in Directory.EnumerateFiles(directory, name)) yield return input;
            }
        }
    }

    private static Output? Read(Run run)
    {
        // Anything a target of the user's prints lands in front of the JSON.
        var start = run.Output.IndexOf('{');
        if (start < 0) return null;
        try
        {
            return new Output(JsonDocument.Parse(run.Output.Substring(start).TrimStart('\uFEFF')));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Describe(Run run, string directory)
    {
        if (run.Failure != null) return run.Failure;
        var errors = ErrorLine.Matches(run.Log + Environment.NewLine + run.Error).Cast<Match>()
            .Select(match => match.Groups[1].Value + ": " + match.Groups[2].Value.Trim())
            .Select(message => message.Replace(directory + Path.DirectorySeparatorChar, string.Empty, StringComparison.Ordinal))
            .Distinct().Take(3).ToList();
        if (errors.Count > 0) return string.Join(Environment.NewLine, errors);
        var error = run.Error.Trim();
        return error.Length > 0 ? error : "dotnet msbuild 没有给出工程的内容（退出码 " + run.ExitCode + "）";
    }

    private static bool HasError(Run run, string code)
        => run.ExitCode > 0 && (run.Log + run.Error).Contains(code, StringComparison.Ordinal);

    /// <summary>Runs dotnet msbuild once. Never throws for what the build says: that is in the result.</summary>
    private async Task<Run> RunAsync(string directory, string projectPath, IReadOnlyList<string> arguments, CancellationToken cancellation)
    {
        var log = Path.Combine(Path.GetTempPath(), "arazor-language-server", Guid.NewGuid().ToString("N") + ".log");
        Run CouldNot(string text) => new(null, string.Empty, string.Empty, text);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            var start = new ProcessStartInfo
            {
                FileName = _dotnet,
                WorkingDirectory = directory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            // The welcome banner of a first run of an SDK would land in front of the JSON.
            start.Environment["DOTNET_NOLOGO"] = "1";
            start.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
            start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
            start.ArgumentList.Add("msbuild");
            start.ArgumentList.Add(projectPath);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            // Nothing but the JSON on stdout: the build log, which is where errors are, goes to a file.
            // No build nodes are left behind once this run is over.
            start.ArgumentList.Add("-nologo");
            start.ArgumentList.Add("-v:quiet");
            start.ArgumentList.Add("-nr:false");
            start.ArgumentList.Add("-noConsoleLogger");
            start.ArgumentList.Add("-fileLogger");
            start.ArgumentList.Add("-fileLoggerParameters:LogFile=" + log + ";Verbosity=normal");

            using var process = Process.Start(start);
            if (process == null) return CouldNot("无法启动 " + _dotnet);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                timeout.CancelAfter(_timeout);
                var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
                try
                {
                    await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellation.IsCancellationRequested)
                {
                    return CouldNot("dotnet msbuild 在 " + (int)_timeout.TotalSeconds + " 秒内没有结束，已终止");
                }
                return new Run(process.ExitCode, await stdout.ConfigureAwait(false), File.Exists(log) ? File.ReadAllText(log) : string.Empty,
                    await stderr.ConfigureAwait(false));
            }
            finally
            {
                // Timed out or no longer wanted: the build does not keep running behind the language server's back.
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return CouldNot("无法运行 " + _dotnet + "（" + ex.Message + "）。设置 arazor.dotnetPath 可以指出 dotnet 的位置");
        }
        finally
        {
            try
            {
                File.Delete(log);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A log file left behind in the temp folder costs nothing.
            }
        }
    }

    /// <summary>One run. <see cref="ExitCode"/> is null when dotnet could not be run at all, and <see cref="Error"/> then says why.</summary>
    private sealed record Run(int? ExitCode, string Output, string Log, string Error = "")
    {
        public string? Failure => ExitCode == null ? Error : null;
    }

    /// <summary>The JSON of one run: the properties by name, the items of one kind by their path.</summary>
    private sealed class Output
    {
        private readonly JsonDocument _document;

        public Output(JsonDocument document) => _document = document;

        public IReadOnlyDictionary<string, string> Properties => _document.RootElement.GetProperty("Properties").EnumerateObject()
            .ToDictionary(property => property.Name, property => property.Value.GetString() ?? string.Empty, StringComparer.Ordinal);

        public IEnumerable<string> Items(string kind)
        {
            if (!_document.RootElement.GetProperty("Items").TryGetProperty(kind, out var entries)) yield break;
            foreach (var entry in entries.EnumerateArray())
            {
                if (!entry.TryGetProperty("Identity", out var identity)) continue;
                // Items that differ only in identity share one entry, with the identities as an array.
                if (identity.ValueKind == JsonValueKind.Array)
                {
                    foreach (var one in identity.EnumerateArray()) yield return one.GetString() ?? string.Empty;
                }
                else
                {
                    yield return identity.GetString() ?? string.Empty;
                }
            }
        }
    }
}
