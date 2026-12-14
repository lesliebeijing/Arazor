using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.LanguageServer.Client;
using Microsoft.VisualStudio.Threading;
using Microsoft.VisualStudio.Utilities;
using StreamJsonRpc;

namespace Arazor.VisualStudio
{
    /// <summary>
    /// The language client of the Arazor extension. It starts the same language server the VS Code extension runs
    /// (<c>dotnet server/Arazor.LanguageServer.dll --stdio</c>) and lets Visual Studio's LSP client talk to it.
    /// The server finds the project of a .arazor file from the file's path, so no project system is involved here.
    /// </summary>
    [ContentType(ArazorContentTypes.Arazor)]
    [Export(typeof(ILanguageClient))]
    public sealed class ArazorLanguageClient : ILanguageClient, ILanguageClientCustomMessage2
    {
        // The runtime the server is built for: the first digit of its target framework.
        private const int RuntimeMajor = 10;

        // What the server asks the editor to tell it about: project inputs and the other files a build may change.
        // Visual Studio's LSP client does not implement dynamic registration (client/registerCapability), so these
        // are given the legacy way, through FilesToWatch.
        private static readonly string[] Watched =
        {
            "**/*.cs", "**/*.arazor", "**/*.csproj", "**/*.props", "**/*.targets",
            "**/project.assets.json", "**/global.json", "**/nuget.config", "**/packages.lock.json",
        };

        private readonly ArazorMiddleLayer _middle = new ArazorMiddleLayer();
        private readonly object _logGate = new object();

        public string Name => "Arazor";

        public IEnumerable<string> ConfigurationSections => null;

        public object InitializationOptions => new Dictionary<string, object>
        {
            ["arazor"] = new Dictionary<string, object>
            {
                ["diagnostics"] = true,
            },
        };

        public IEnumerable<string> FilesToWatch => Watched;

        public bool ShowNotificationOnInitializeFailed => true;

        // The client is started and stopped by Visual Studio through the connection, not through these events. The
        // interface requires them all the same.
#pragma warning disable 67
        public event AsyncEventHandler<EventArgs> StartAsync;
        public event AsyncEventHandler<EventArgs> StopAsync;
#pragma warning restore 67

        public object MiddleLayer => _middle;

        public object CustomMessageTarget => null;

        public async Task OnLoadedAsync()
        {
            await StartAsync.InvokeAsync(this, EventArgs.Empty).ConfigureAwait(false);
        }

        public Task OnServerInitializedAsync()
        {
            Log("language server initialized");
            return Task.CompletedTask;
        }

        public Task<InitializationFailureContext> OnServerInitializeFailedAsync(ILanguageClientInitializationInfo initializationState)
        {
            var reason = initializationState?.InitializationException?.Message ?? initializationState?.Status.ToString() ?? "unknown error";
            Log("language server initialization failed: " + reason);
            return Task.FromResult(new InitializationFailureContext { FailureMessage = "Arazor: " + reason });
        }

        public async Task<Connection> ActivateAsync(CancellationToken token)
        {
            var dotnet = await FindDotnetAsync(token).ConfigureAwait(false);
            var folder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? throw new InvalidOperationException("The Arazor extension has no install folder.");
            var server = Path.Combine(folder, "server", "Arazor.LanguageServer.dll");
            if (!File.Exists(server))
            {
                throw new FileNotFoundException("Arazor: the language server is missing from the extension (server/Arazor.LanguageServer.dll). Install the extension again, or build it with ide/vs/scripts/build.ps1.", server);
            }

            var log = LogPath();
            PrepareLog(log);
            var arguments = new StringBuilder();
            arguments.Append(Quote(server)).Append(" --stdio --dotnet ").Append(Quote(dotnet)).Append(" --log ").Append(Quote(log));
            Log("starting " + dotnet + " " + arguments);

            var info = new ProcessStartInfo
            {
                FileName = dotnet,
                Arguments = arguments.ToString(),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = folder,
            };
            var process = new Process { StartInfo = info, EnableRaisingEvents = true };
            process.Exited += (sender, args) => Log("language server exited" + (process.HasExited ? " (" + SafeExitCode(process) + ")" : string.Empty));
            if (!process.Start())
            {
                throw new InvalidOperationException("Arazor: the language server could not be started (" + dotnet + ").");
            }

            // What the server writes on its error output is not protocol: keep it in the same log and drain the pipe
            // so the server can never block on it.
            _ = Task.Run(() => DrainErrorsAsync(process, log));
            Log("language server started, process " + SafeId(process));
            return new Connection(process.StandardOutput.BaseStream, process.StandardInput.BaseStream);
        }

        public Task AttachForCustomMessageAsync(JsonRpc rpc)
        {
            _middle.Rpc = rpc;
            return Task.CompletedTask;
        }

        // --- where dotnet is ---

        private static async Task<string> FindDotnetAsync(CancellationToken token)
        {
            var configured = Environment.GetEnvironmentVariable("ARAZOR_DOTNET");
            if (!string.IsNullOrWhiteSpace(configured)) return configured;

            var usual = new List<string>();
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrEmpty(programFiles)) usual.Add(Path.Combine(programFiles, "dotnet", "dotnet.exe"));
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(local)) usual.Add(Path.Combine(local, "Microsoft", "dotnet", "dotnet.exe"));

            // On the PATH first, then where dotnet is usually installed (Visual Studio may not have the PATH of a shell).
            foreach (var candidate in new[] { "dotnet" }.Concat(usual))
            {
                token.ThrowIfCancellationRequested();
                if (candidate != "dotnet" && !File.Exists(candidate)) continue;
                if (await HasRuntimeAsync(candidate, token).ConfigureAwait(false)) return candidate;
            }
            // Nothing found with the runtime: the one on the PATH then, and the server says what is missing.
            return "dotnet";
        }

        private static Task<bool> HasRuntimeAsync(string dotnet, CancellationToken token)
        {
            return Task.Run(() =>
            {
                try
                {
                    var info = new ProcessStartInfo
                    {
                        FileName = dotnet,
                        Arguments = "--list-runtimes",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                    };
                    using (var process = Process.Start(info))
                    {
                        if (process == null) return false;
                        var output = process.StandardOutput.ReadToEnd();
                        if (!process.WaitForExit(10000))
                        {
                            try { process.Kill(); } catch { }
                            return false;
                        }
                        return Regex.IsMatch(output, @"^Microsoft\.NETCore\.App (\d+)\.", RegexOptions.Multiline) &&
                               Regex.Matches(output, @"^Microsoft\.NETCore\.App (\d+)\.", RegexOptions.Multiline)
                                   .Cast<Match>()
                                   .Any(match => int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) >= RuntimeMajor);
                    }
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException || ex is IOException)
                {
                    return false;
                }
            }, token);
        }

        // --- logging ---

        private static string LogPath()
        {
            var folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(folder)) folder = Path.GetTempPath();
            return Path.Combine(folder, "Arazor", "logs", "language-server.log");
        }

        private static void PrepareLog(string path)
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length > 4 * 1024 * 1024) info.Delete();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // A log is for when something does not work, never a reason for the extension not to start.
            }
        }

        private void Log(string line)
        {
            try
            {
                lock (_logGate)
                {
                    var path = LogPath();
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + line + Environment.NewLine, new UTF8Encoding(false));
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Dropped: logging must not break the language client.
            }
        }

        private async Task DrainErrorsAsync(Process process, string log)
        {
            try
            {
                var reader = process.StandardError;
                string line;
                while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
                {
                    Log("stderr: " + line);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is InvalidOperationException)
            {
                // The process went away: nothing more to drain.
            }
        }

        private static string SafeExitCode(Process process)
        {
            try { return process.ExitCode.ToString(); } catch { return "unknown"; }
        }

        private static string SafeId(Process process)
        {
            try { return process.Id.ToString(); } catch { return "unknown"; }
        }

        private static string Quote(string value) => "\"" + value + "\"";
    }
}
