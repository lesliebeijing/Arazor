using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Arazor.Generator;
using Arazor.LanguageServer.Projects;
using Arazor.LanguageServer.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Window;
using OmniSharp.Extensions.LanguageServer.Server;
using Diagnostic = OmniSharp.Extensions.LanguageServer.Protocol.Models.Diagnostic;
using ProtocolRange = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;
using ServerInfo = OmniSharp.Extensions.LanguageServer.Protocol.Models.ServerInfo;

namespace Arazor.LanguageServer;

/// <summary>
/// The executable behind the editor extensions: the language server on stdin / stdout, and a check that prints
/// the diagnostics of a project the way the compiler prints its errors, for scripts and CI.
/// </summary>
public static class Program
{
    public const string Version = "0.7.0-preview";

    public static async Task<int> Main(string[] args)
    {
        // Taken first, before anything points the console somewhere else (ServeAsync does): what brought the
        // server down gets out even when that somewhere else is closed by then.
        var stdErr = Console.Error;
        try
        {
            return await CommandLine.RunAsync(args).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await stdErr.WriteLineAsync("Arazor: " + ex).ConfigureAwait(false);
            return 2;
        }
    }
}

internal static class CommandLine
{
    /// <summary>
    /// <c>--stdio</c> (the default) serves the protocol on stdin / stdout.
    /// <c>--check</c> prints what is wrong with every .arazor file of a project, as the compiler prints its errors:
    /// <c>file(line,col): error ARZ0006: …</c> for what Arazor finds in a file, <c>file(line,col): error CS0103: …</c>
    /// for what the C# compiler finds in the code the user wrote in it.
    /// </summary>
    public static async Task<int> RunAsync(string[] args)
    {
        var check = Array.IndexOf(args, "--check");
        if (check >= 0)
        {
            var target = check + 1 < args.Length ? args[check + 1] : null;
            if (string.IsNullOrEmpty(target) || target.StartsWith("--", StringComparison.Ordinal))
            {
                await Console.Error.WriteLineAsync("--check 需要一个工程文件（.csproj）或一个 .arazor 文件的路径").ConfigureAwait(false);
                return 2;
            }
            return await CheckAsync(target, Option(args, "--dotnet") ?? "dotnet").ConfigureAwait(false);
        }
        if (args.Contains("--version"))
        {
            await Console.Out.WriteLineAsync(Program.Version).ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--help"))
        {
            await Console.Out.WriteLineAsync("Arazor language server " + Program.Version + Environment.NewLine +
                "  --stdio            serve the Language Server Protocol on stdin / stdout (default)" + Environment.NewLine +
                "  --check <path>     print the diagnostics of a project (.csproj), or of the project a .arazor file is in" + Environment.NewLine +
                "  --log <file>       keep a log of what the server does (with --stdio)" + Environment.NewLine +
                "  --dotnet <path>    the dotnet to ask about the user's projects (default: the dotnet on PATH)" + Environment.NewLine +
                "  --version").ConfigureAwait(false);
            return 0;
        }

        var log = Option(args, "--log") is { } logPath
            // Written as it happens: a log is read while the server runs, hung or not. Written to from more
            // than one thread at a time (the session, the server's libraries, the console), so one at a time.
            ? TextWriter.Synchronized(new StreamWriter(new FileStream(logPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), System.Text.Encoding.UTF8) { AutoFlush = true })
            : null;
        using var _ = log;
        return await ServeAsync(Option(args, "--dotnet"), log).ConfigureAwait(false);
    }

    private static string? Option(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    /// <summary>What the build would say about the project, without building it. 0 when nothing is wrong, 1 when something is, 2 when it could not be looked at.</summary>
    public static async Task<int> CheckAsync(string target, string dotnet)
    {
        var loader = new MsBuildProjectLoader(dotnet);
        var project = target.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFullPath(target)
            : loader.FindProject(Path.GetFullPath(target));
        if (project == null)
        {
            await Console.Error.WriteLineAsync("Arazor: " + target + " 的上面没有找到工程文件（.csproj）").ConfigureAwait(false);
            return 2;
        }
        var loaded = await loader.LoadAsync(project, CancellationToken.None).ConfigureAwait(false);
        if (loaded.Project == null)
        {
            await Console.Error.WriteLineAsync("Arazor: 无法加载工程 " + project + Environment.NewLine + loaded.Error).ConfigureAwait(false);
            return 2;
        }

        // Every .arazor file of the project is asked about, open in an editor or not.
        var snapshot = new SnapshotBuilder().Build(loaded.Project, new Dictionary<string, string>(), CancellationToken.None, everything: true);
        var errors = 0;
        var warnings = 0;
        foreach (var output in snapshot.Compilation.Outputs.OrderBy(output => output.File.Path, StringComparer.Ordinal))
        {
            var document = DocumentText.Create(output.File.Source);
            foreach (var diagnostic in output.Diagnostics)
            {
                var start = Ranges.Of(document, diagnostic.Offset).Start;
                Console.WriteLine(output.File.Path + "(" + (start.Line + 1) + "," + (start.Character + 1) + "): " + (diagnostic.IsWarning ? "warning" : "error") + " " +
                                 diagnostic.Id + ": " + diagnostic.Message);
                if (diagnostic.IsWarning) warnings++;
                else errors++;
            }
            // What the C# compiler says of the class made of the file, in the words of the file.
            foreach (var diagnostic in snapshot.CSharpOf(output.File.Path))
            {
                var start = document.RangeOf(diagnostic.Offset, diagnostic.Length).Start;
                var warning = diagnostic.Kind == MessageKind.Warning;
                Console.WriteLine(output.File.Path + "(" + (start.Line + 1) + "," + (start.Character + 1) + "): " + (warning ? "warning" : "error") + " " +
                                 diagnostic.Id + ": " + diagnostic.Message);
                if (warning) warnings++;
                else errors++;
            }
        }
        Console.WriteLine("Arazor: " + snapshot.Compilation.Outputs.Count + " 个 .arazor 文件，" + (errors == 0 && warnings == 0 ? "没有发现问题。" : errors + " 个错误，" + warnings + " 个警告。"));
        // Not a problem of the project: that the C# in the files was not looked at at all, and a build is to say what it would.
        if (!snapshot.ArazorReferenced) Console.Error.WriteLine("Arazor: 工程的引用里没有 Arazor.Runtime，.arazor 里的 C# 没有检查。");
        if (snapshot.CSharp.NotAsked is { } notAsked) Console.Error.WriteLine("Arazor: " + notAsked.Replace(Environment.NewLine, " "));
        return errors == 0 ? 0 : 1;
    }

    /// <summary>Runs the server until the editor lets it go.</summary>
    public static async Task<int> ServeAsync(string? dotnet, TextWriter? log, Stream? input = null, Stream? output = null)
    {
        // The protocol is the only thing that may reach stdout: a library that logs to the console would break it.
        // The console is pointed somewhere else once the stream is in hand. The error output is kept for what the
        // libraries get wrong: it reaches the editor with a log or without one, where someone looking for why
        // nothing happens finds it (a message of the editor's that could not be read is dropped with that said
        // here, and nowhere else).
        var stdin = new EditorPipe(input ?? Console.OpenStandardInput());
        var stdout = output ?? Console.OpenStandardOutput();
        var errors = log ?? Console.Error;
        if (input == null && output == null)
        {
            Console.SetOut(log ?? TextWriter.Null);
            Console.SetError(log ?? TextWriter.Null);
        }

        using var session = new ArazorSession(new MsBuildProjectLoader(dotnet ?? "dotnet"), log: line => log?.WriteLine(line));
        // What goes wrong reading an assembly is for the log: the editor is told it found nothing.
        Metadata.Trace = line => session.Trace(line);
        if (log != null) session.Trace("Arazor language server " + Program.Version + ", asking about projects with " + (dotnet ?? "dotnet on the PATH"));
        var editor = new EditorLink();
        var starting = OmniSharp.Extensions.LanguageServer.Server.LanguageServer.From(options =>
        {
            options
                .WithInput(stdin)
                .WithOutput(stdout)
                .WithServerInfo(new ServerInfo { Name = "arazor-language-server", Version = Program.Version })
                .WithHandler<DocumentSyncHandler>()
                .WithHandler<HoverHandler>()
                .WithHandler<SignatureHelpHandler>()
                .WithHandler<DocumentSymbolHandler>()
                .WithHandler<DefinitionHandler>()
                .WithHandler<ReferencesHandler>()
                .WithHandler<PrepareRenameHandler>()
                .WithHandler<RenameHandler>()
                .WithHandler<DocumentHighlightHandler>()
                // Visual Studio asks after the rename; by then the file watcher has queued the project reload.
                // The request must keep the old snapshot until it is answered, so it is not a parallel request
                // that the scheduler may abandon with Content Modified when the reload starts.
                .WithHandler<WillRenameFilesHandler>(new OmniSharp.Extensions.JsonRpc.JsonRpcHandlerOptions
                {
                    RequestProcessType = OmniSharp.Extensions.JsonRpc.RequestProcessType.Serial,
                })
                .WithHandler<CompletionHandler>()
                .WithHandler<CodeActionHandler>()
                .WithHandler<DocumentFormattingHandler>()
                .WithHandler<DocumentRangeFormattingHandler>()
                .WithHandler<WatchedFilesHandler>()
                .WithHandler<ConfigurationHandler>()
                .WithHandler<ExecuteCommandHandler>()
                // The text of a document the server said it provides, for the editor to show it (DefinitionPlace.Provided).
                .OnRequest("arazor/metadata", async (MetadataTextRequest request, CancellationToken token) => new MetadataText(await session.MetadataTextAsync(request.Uri, token).ConfigureAwait(false)))
                // A definition in a C# file asked about with its text, for the Visual Studio extension's navigation.
                .OnRequest("arazor/definitionInCSharp", async (DefinitionInCSharpRequest request, CancellationToken token) =>
                    new DefinitionInCSharpPlaces(await session.DefinitionInCSharpAsync(request.Path, request.Text, ArazorDocuments.Position(request.Position), token).ConfigureAwait(false)))
                .WithServices(services => services.AddSingleton(session).AddSingleton(editor))
                .ConfigureLogging(logging =>
                {
                    logging.ClearProviders();
                    // With a log, all that may be worth reading is kept; without one, only what went wrong.
                    logging.SetMinimumLevel(log != null ? LogLevel.Warning : LogLevel.Error);
                    logging.AddProvider(new LogProvider(errors, log != null ? LogLevel.Warning : LogLevel.Error));
                })
                .OnInitialized((languageServer, request, response, token) =>
                {
                    Advertise(languageServer, session, editor, request);
                    return Task.CompletedTask;
                });
        });
        // The editor's end of the pipe closing means the editor is gone (killed, crashed): nothing more will
        // ever come, and the server is not to outlive it. That goes for its being started too.
        if (await Task.WhenAny(starting, stdin.Ended).ConfigureAwait(false) != starting) return 0;
        var server = await starting.ConfigureAwait(false);
        if (!editor.Carried) _ = Settings.ApplyAsync(server, session, CancellationToken.None);

        // The exit notification carries the code the server is asked to leave with.
        var code = 0;
        using var exit = server.Exit.Subscribe(asked => code = asked);

        await Task.WhenAny(server.WaitForExit, stdin.Ended).ConfigureAwait(false);
        return code;
    }

    // --- the editor side of the session: diagnostics, messages, progress, settings ---

    /// <summary>Wires the session to the editor that just initialized, with what that editor said it can do.</summary>
    private static void Advertise(ILanguageServer server, ArazorSession session, EditorLink editor, InitializeParams request)
    {
        editor.Server = server;
        var progress = request.Capabilities?.Window?.WorkDoneProgress.IsSupported == true;
        var versioned = request.Capabilities?.TextDocument?.PublishDiagnostics.Value?.VersionSupport == true;

        session.Diagnostics += diagnostics => server.TextDocument.PublishDiagnostics(new PublishDiagnosticsParams
        {
            Uri = DocumentUri.FromFileSystemPath(diagnostics.Path),
            Version = versioned && diagnostics.Version >= 0 ? diagnostics.Version : null,
            Diagnostics = new Container<Diagnostic>(diagnostics.Diagnostics.Select(diagnostic => new Diagnostic
            {
                Range = new ProtocolRange(diagnostic.Range.Start.Line, diagnostic.Range.Start.Character, diagnostic.Range.End.Line, diagnostic.Range.End.Character),
                Severity = diagnostic.Severity switch
                {
                    MessageKind.Warning => DiagnosticSeverity.Warning,
                    MessageKind.Info => DiagnosticSeverity.Information,
                    _ => DiagnosticSeverity.Error,
                },
                Code = new DiagnosticCode(diagnostic.Id),
                Source = "Arazor",
                Message = diagnostic.Message,
            })),
        });
        session.Message += message => server.ShowMessage(new ShowMessageParams
        {
            Type = message.Kind switch { MessageKind.Error => MessageType.Error, MessageKind.Warning => MessageType.Warning, _ => MessageType.Info },
            Message = message.Text,
        });
        var status = new Progress(server, progress);
        session.Status += status.Show;
        // What the editor started with. When it carried nothing, what it has is asked for, once the editor is
        // ready to be asked (after the initialized notification, which is when the server below comes back).
        if (Settings.In(request.InitializationOptions as JToken) is { } options)
        {
            editor.Carried = true;
            session.Configure(options);
        }
    }
}

/// <summary>
/// Work done progress in the editor's status bar while a project is being loaded. What is sent goes one piece
/// at a time, in the order asked: the end of a progress that was shown for a moment is not to arrive before
/// its beginning, which would leave it in the status bar for good.
/// </summary>
internal sealed class Progress(ILanguageServer server, bool supported)
{
    private const string Token = "arazor-progress";
    private readonly object _gate = new();
    private string? _asked;
    private string? _shown;
    private bool _sending;

    public void Show(string? status)
    {
        if (!supported) return;
        status = string.IsNullOrEmpty(status) ? null : status;
        lock (_gate)
        {
            _asked = status;
            // Nothing to do while it is what is shown, or while another piece is on its way (that one will
            // look again before it stops).
            if (_sending || _asked == _shown) return;
            _sending = true;
        }
        // On its own: a progress bar is no reason for the work to wait.
        _ = Task.Run(SendAsync);
    }

    private async Task SendAsync()
    {
        try
        {
            while (true)
            {
                string? status;
                lock (_gate)
                {
                    if (_asked == _shown)
                    {
                        _sending = false;
                        return;
                    }
                    _shown = status = _asked;
                }
                if (status == null)
                {
                    server.SendNotification("$/progress", new { token = Token, value = new { kind = "end" } });
                }
                else
                {
                    await server.SendRequest("window/workDoneProgress/create", new { token = Token }).ReturningVoid(CancellationToken.None).ConfigureAwait(false);
                    server.SendNotification("$/progress", new { token = Token, value = new { kind = "begin", title = status, cancellable = false } });
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or ObjectDisposedException or AggregateException)
        {
            // The editor does not take progress, or is gone: nothing more is tried.
            lock (_gate) _sending = false;
        }
    }
}

/// <summary>What comes from the editor, with the moment its end closes told apart: that is the editor going away.</summary>
internal sealed class EditorPipe(Stream inner) : Stream
{
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes when nothing more will come from the editor.</summary>
    public Task Ended => _ended.Task;

    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => inner.CanSeek;
    public override bool CanWrite => inner.CanWrite;
    public override long Length => inner.Length;
    public override long Position { get => inner.Position; set => inner.Position = value; }

    public override void Flush() => inner.Flush();

    public override int Read(byte[] buffer, int offset, int count) => Note(inner.Read(buffer, offset, count));

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => Note(await inner.ReadAsync(buffer, offset, count, cancellationToken).ConfigureAwait(false));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        => Note(await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false));

    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

    public override void SetLength(long value) => inner.SetLength(value);

    public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

    // A read that returns nothing is the end of the stream, and the only way it is told apart from waiting.
    private int Note(int read)
    {
        if (read == 0) _ended.TrySetResult();
        return read;
    }
}

/// <summary>Everything the server's libraries log goes to the log file, or without one to the error output: never to stdout.</summary>
internal sealed class LogProvider(TextWriter writer, LogLevel minimum) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new Entry(categoryName, writer, minimum);

    public void Dispose()
    {
    }

    private sealed class Entry(string category, TextWriter writer, LogLevel minimum) : ILogger
    {
        // A scope is nothing here, but it is disposed by whoever opened it (the server's library times its
        // requests with one), so it has to be there.
        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NoScope;

        private static readonly IDisposable NoScope = new Nothing();

        private sealed class Nothing : IDisposable
        {
            public void Dispose()
            {
            }
        }

        public bool IsEnabled(LogLevel logLevel) => logLevel >= minimum;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            try
            {
                lock (writer) writer.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff ") + formatter(state, exception) + " [" + category + "]" + (exception == null ? string.Empty : Environment.NewLine + exception));
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // A log that cannot be written is dropped.
            }
        }
    }
}
