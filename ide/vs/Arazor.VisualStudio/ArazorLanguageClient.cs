using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.LanguageServer.Client;
using Microsoft.VisualStudio.Shell;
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
        // What the server asks the editor to tell it about: project inputs and the other files a build may change.
        // Visual Studio's LSP client does not implement dynamic registration (client/registerCapability), so these
        // are given the legacy way, through FilesToWatch.
        private static readonly string[] Watched =
        {
            "**/*.cs", "**/*.arazor", "**/*.csproj", "**/*.props", "**/*.targets",
            "**/project.assets.json", "**/global.json", "**/nuget.config", "**/packages.lock.json",
        };

        private static readonly ReentrantSemaphore RestartGate = ReentrantSemaphore.Create(
            1, ThreadHelper.JoinableTaskContext, ReentrantSemaphore.ReentrancyMode.NotRecognized);
        private static ArazorLanguageClient _current;

        private readonly ArazorMiddleLayer _middle = new ArazorMiddleLayer();

        /// <summary>The client Visual Studio loaded, while its package is alive: the restart command needs it.</summary>
        internal static ArazorLanguageClient Current => Volatile.Read(ref _current);

        public string Name => "Arazor";

        public IEnumerable<string> ConfigurationSections => null;

        public object InitializationOptions => new Dictionary<string, object>
        {
            ["arazor"] = new Dictionary<string, object>
            {
                ["diagnostics"] = ArazorSettings.Current.Diagnostics,
            },
        };

        public IEnumerable<string> FilesToWatch => Watched;

        public bool ShowNotificationOnInitializeFailed => true;

        // Visual Studio subscribes to these. StartAsync asks it to (re)start the server; StopAsync asks it to shut
        // the server down. OnLoadedAsync raises StartAsync once; RestartIfRunningAsync raises both.
        public event AsyncEventHandler<EventArgs> StartAsync;
        public event AsyncEventHandler<EventArgs> StopAsync;

        public object MiddleLayer => _middle;

        public object CustomMessageTarget => null;

        /// <summary>The JSON-RPC connection of the running server, for the extension's own requests.</summary>
        internal JsonRpc Rpc => _middle.Rpc;

        public async Task OnLoadedAsync()
        {
            Volatile.Write(ref _current, this);
            await StartAsync.InvokeAsync(this, EventArgs.Empty).ConfigureAwait(false);
        }

        public Task OnServerInitializedAsync()
        {
            ArazorLog.Write("extension.log", "language server initialized");
            return Task.CompletedTask;
        }

        public Task<InitializationFailureContext> OnServerInitializeFailedAsync(ILanguageClientInitializationInfo initializationState)
        {
            var reason = initializationState?.InitializationException?.Message ?? initializationState?.Status.ToString() ?? "unknown error";
            ArazorLog.Write("extension.log", "language server initialization failed: " + reason);
            return Task.FromResult(new InitializationFailureContext { FailureMessage = "Arazor: " + reason });
        }

        public async Task<Connection> ActivateAsync(CancellationToken token)
        {
            var settings = ArazorSettings.Current;
            var dotnet = await ArazorDotnet.FindAsync(settings.DotnetPath, token).ConfigureAwait(false);
            var folder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? throw new InvalidOperationException("The Arazor extension has no install folder.");
            var server = Path.Combine(folder, "server", "Arazor.LanguageServer.dll");
            if (!File.Exists(server))
            {
                throw new FileNotFoundException("Arazor: the language server is missing from the extension (server/Arazor.LanguageServer.dll). Install the extension again, or build it with ide/vs/scripts/build.ps1.", server);
            }

            var arguments = new StringBuilder();
            arguments.Append(Quote(server)).Append(" --stdio --dotnet ").Append(Quote(dotnet));
            if (settings.Log)
            {
                ArazorLog.Rotate("language-server.log");
                arguments.Append(" --log ").Append(Quote(ArazorLog.FilePath("language-server.log")));
            }
            ArazorLog.Write("extension.log", "starting " + dotnet + " " + arguments);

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
            process.Exited += (sender, args) => ArazorLog.Write("extension.log", "language server exited" + (process.HasExited ? " (" + SafeExitCode(process) + ")" : string.Empty));
            if (!process.Start())
            {
                throw new InvalidOperationException("Arazor: the language server could not be started (" + dotnet + ").");
            }

            // What the server writes on its error output is not protocol: keep it in the extension log and drain the
            // pipe so the server can never block on it.
            _ = Task.Run(() => DrainErrorsAsync(process));
            ArazorLog.Write("extension.log", "language server started, process " + SafeId(process));
            return new Connection(process.StandardOutput.BaseStream, process.StandardInput.BaseStream);
        }

        public Task AttachForCustomMessageAsync(JsonRpc rpc)
        {
            _middle.Rpc = rpc;
            return Task.CompletedTask;
        }

        /// <summary>
        /// Stops and starts the language server with the current settings. False when no client was ever loaded
        /// (no .arazor document has been opened yet, so there is no server to restart).
        /// </summary>
        internal static async Task<bool> RestartIfRunningAsync()
        {
            var client = Current;
            if (client == null) return false;
            await client.RestartAsync().ConfigureAwait(false);
            return true;
        }

        private async Task RestartAsync()
        {
            await RestartGate.ExecuteAsync(async () =>
            {
                var stop = StopAsync;
                var start = StartAsync;
                if (stop == null || start == null) throw new InvalidOperationException("Visual Studio is not listening to the language client's lifetime events.");
                ArazorLog.Write("extension.log", "restarting the language server");
                await stop.InvokeAsync(this, EventArgs.Empty).ConfigureAwait(false);
                // The stop is a shutdown request; it is answered asynchronously by the server. Let the connection go
                // before asking Visual Studio to start a new one.
                await Task.Delay(500).ConfigureAwait(false);
                await start.InvokeAsync(this, EventArgs.Empty).ConfigureAwait(false);
                ArazorLog.Write("extension.log", "restart requested");
            }).ConfigureAwait(false);
        }

        private async Task DrainErrorsAsync(Process process)
        {
            try
            {
                var reader = process.StandardError;
                string line;
                while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
                {
                    ArazorLog.Write("extension.log", "server stderr: " + line);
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
