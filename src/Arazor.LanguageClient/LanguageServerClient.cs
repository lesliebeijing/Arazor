using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Arazor.LanguageClient;

/// <summary>A request the server answered with an error.</summary>
public sealed class LspRequestException(string message) : Exception(message);

/// <summary>What the server is started with.</summary>
/// <param name="WorkspacePath">The folder the documents are in: the server works out the project of a file from where the file is.</param>
/// <param name="DotnetPath">The dotnet to start the server with.</param>
/// <param name="ServerPath">The Arazor.LanguageServer.dll to start.</param>
/// <param name="LogPath">Where the server keeps its log, or null for none.</param>
public sealed record LanguageServerStart(string WorkspacePath, string DotnetPath, string ServerPath, string? LogPath = null)
{
    /// <summary>
    /// Whether diagnostics are published. Off, nothing is published until it is turned on (<see cref="LanguageServerClient.Configure"/>).
    /// </summary>
    public bool Diagnostics { get; init; } = true;

    /// <summary>
    /// Whether the server reads types out of referenced assemblies to say where a definition is (in a document it provides, by
    /// its address): that takes a moment per type. Off for an editor that shows no document for what an assembly declares.
    /// </summary>
    public bool MetadataDocuments { get; init; } = true;

    /// <summary>How long a request is waited for; then it is given up on, and the server is told so.</summary>
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// The Arazor language service from another process: the language server is started as a child, spoken to in the protocol,
/// and answered in plain objects. All methods may be called from any thread; the events are raised from the thread that reads
/// the server's answers.
///
/// What the server asks of the editor is answered here as an editor of few means would: the settings it was started with, no
/// edit applied (<see cref="ApplyEdit"/> says otherwise), and nothing watched — the patterns the server asks to watch are
/// given by <see cref="WatchersChanged"/>, for the editor to watch them and tell of changes (<see cref="DidChangeWatchedFilesAsync"/>).
/// </summary>
public sealed class LanguageServerClient : IAsyncDisposable
{
    private readonly Process _process;
    private readonly Stream _toServer;
    private readonly Stream _fromServer;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonNode?>> _pending = new();
    private readonly Task _readLoop;
    private readonly Task _stderrLoop;
    private readonly CancellationTokenSource _reading = new();
    private readonly StringBuilder _stderr = new();
    private readonly LanguageServerStart _start;
    private int _nextRequestId;
    private bool _disposed;
    private bool _shuttingDown;
    private bool _diagnostics;

    private LanguageServerClient(Process process, LanguageServerStart start)
    {
        _process = process;
        _toServer = process.StandardInput.BaseStream;
        _fromServer = process.StandardOutput.BaseStream;
        _start = start;
        _diagnostics = start.Diagnostics;
        _readLoop = Task.Run(ReadLoopAsync);
        _stderrLoop = Task.Run(async () =>
        {
            try
            {
                var buffer = new char[1024];
                int read;
                while ((read = await process.StandardError.ReadAsync(buffer, _reading.Token).ConfigureAwait(false)) > 0)
                    lock (_stderr) _stderr.Append(buffer, 0, read);
            }
            catch (OperationCanceledException)
            {
                // The server is being stopped: nothing more is said.
            }
        });
    }

    /// <summary>The folder the documents are in.</summary>
    public string WorkspacePath => _start.WorkspacePath;

    public string? LogPath => _start.LogPath;

    /// <summary>What the server said of itself when it started.</summary>
    public string ServerName { get; private set; } = "";

    public string ServerVersion { get; private set; } = "";

    public int ProcessId => _process.Id;

    public bool IsRunning => !_disposed && !_process.HasExited;

    /// <summary>What the server said on its error output: for when it goes, to know why.</summary>
    public string Stderr
    {
        get { lock (_stderr) return _stderr.ToString(); }
    }

    /// <summary>What is wrong with a document, every time the server looked at it: its address, the version looked at (null for what is on disk), and what it says.</summary>
    public event Action<string, int?, IReadOnlyList<LspDiagnostic>>? DiagnosticsPublished;

    /// <summary>A message for the user: 1 an error, 2 a warning, 3 information, 4 a hint.</summary>
    public event Action<int, string>? ShowMessage;

    /// <summary>A line for the editor's output (<c>window/logMessage</c>).</summary>
    public event Action<string>? Logged;

    /// <summary>
    /// The patterns of files the server wants watched (as the server asks: "<c>**/*.arazor</c>", "<c>**/*.csproj</c>"), every
    /// time that changes. What changes in them is told with <see cref="DidChangeWatchedFilesAsync"/>; a null list means none.
    /// </summary>
    public event Action<IReadOnlyList<string>?>? WatchersChanged;

    /// <summary>The server went: it exited, or its answers stopped coming. Requests waiting are answered with an error.</summary>
    public event Action<LanguageServerClient>? Exited;

    /// <summary>The patterns of files the server asked to watch last, or null where it asks for none (yet).</summary>
    public IReadOnlyList<string>? Watchers { get; private set; }

    /// <summary>
    /// Applies an edit the server asks for (<c>workspace/applyEdit</c>: what a command comes to). Says whether it was applied.
    /// Null — the usual — nothing is applied, and the server is told so.
    /// </summary>
    public Func<LspWorkspaceEdit, bool>? ApplyEdit { get; set; }

    /// <summary>Starts the server, and tells it what this editor can do. The server is stopped by <see cref="DisposeAsync"/>.</summary>
    public static async Task<LanguageServerClient> StartAsync(LanguageServerStart start, CancellationToken cancellationToken = default)
    {
        if (start.LogPath != null)
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(start.LogPath));
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        }

        var info = new ProcessStartInfo(start.DotnetPath)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = start.WorkspacePath,
        };
        info.ArgumentList.Add(start.ServerPath);
        info.ArgumentList.Add("--stdio");
        info.ArgumentList.Add("--dotnet");
        info.ArgumentList.Add(start.DotnetPath);
        if (start.LogPath != null)
        {
            info.ArgumentList.Add("--log");
            info.ArgumentList.Add(start.LogPath);
        }

        var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start the Arazor language server.");
        var client = new LanguageServerClient(process, start);
        try
        {
            await client.InitializeAsync(cancellationToken).ConfigureAwait(false);
            return client;
        }
        catch
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public static string UriFromFilePath(string path) => new Uri(Path.GetFullPath(path)).AbsoluteUri;

    /// <summary>The file a document's address names, or null where it names no file (a document the server provides).</summary>
    public static string? FilePathFromUri(string uri)
    {
        if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile) return Path.GetFullPath(parsed.LocalPath);
        return null;
    }

    private JsonObject Settings() => new() { ["diagnostics"] = _diagnostics, ["metadataDocuments"] = _start.MetadataDocuments };

    private async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var parameters = new JsonObject
        {
            ["processId"] = Environment.ProcessId,
            ["rootUri"] = null,
            ["workspaceFolders"] = new JsonArray
            {
                (JsonNode)new JsonObject { ["uri"] = UriFromFilePath(WorkspacePath), ["name"] = Path.GetFileName(WorkspacePath) },
            },
            // What this client answers when asked: no document is shown for what an editor would be asked to show.
            ["capabilities"] = new JsonObject
            {
                ["window"] = new JsonObject { ["workDoneProgress"] = false },
                ["textDocument"] = new JsonObject
                {
                    ["synchronization"] = new JsonObject { ["didSave"] = true },
                    ["publishDiagnostics"] = new JsonObject { ["versionSupport"] = true },
                    ["hover"] = new JsonObject { ["contentFormat"] = new JsonArray("markdown", "plaintext") },
                    ["completion"] = new JsonObject { ["completionItem"] = new JsonObject { ["documentationFormat"] = new JsonArray("markdown", "plaintext") } },
                    ["signatureHelp"] = new JsonObject { ["signatureInformation"] = new JsonObject { ["documentationFormat"] = new JsonArray("markdown", "plaintext") } },
                    ["documentSymbol"] = new JsonObject { ["hierarchicalDocumentSymbolSupport"] = true },
                    ["references"] = new JsonObject(),
                    ["documentHighlight"] = new JsonObject(),
                    ["rename"] = new JsonObject { ["prepareSupport"] = true },
                },
                ["workspace"] = new JsonObject
                {
                    ["configuration"] = true,
                    ["didChangeConfiguration"] = new JsonObject { ["dynamicRegistration"] = false },
                    ["didChangeWatchedFiles"] = new JsonObject { ["dynamicRegistration"] = true },
                },
            },
            ["initializationOptions"] = new JsonObject { ["arazor"] = Settings() },
        };

        if (await RequestAsync("initialize", parameters, cancellationToken).ConfigureAwait(false) is JsonObject answer && answer["serverInfo"] is JsonObject info)
        {
            ServerName = Str(info["name"]) ?? "";
            ServerVersion = Str(info["version"]) ?? "";
        }
        await NotifyAsync("initialized", new JsonObject(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Follows a setting from now on: diagnostics on or off. What is shown is taken back or looked at again, as the server does it.
    /// </summary>
    public async Task Configure(bool diagnostics, CancellationToken cancellationToken = default)
    {
        _diagnostics = diagnostics;
        await NotifyAsync("workspace/didChangeConfiguration", new JsonObject { ["settings"] = new JsonObject { ["arazor"] = Settings() } }, cancellationToken).ConfigureAwait(false);
    }

    // --- the editor tells ---

    /// <summary>A document was opened: its whole text, and its version (counted up from 1 with every change).</summary>
    public Task DidOpenAsync(string filePath, string text, int version, CancellationToken cancellationToken = default)
        => NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = new JsonObject
            {
                ["uri"] = UriFromFilePath(filePath),
                ["languageId"] = LanguageId(filePath),
                ["version"] = version,
                ["text"] = text,
            },
        }, cancellationToken);

    /// <summary>A document changed: its whole text as it is now, and its version. (.arazor and .cs files alike.)</summary>
    public Task DidChangeAsync(string filePath, string text, int version, CancellationToken cancellationToken = default)
        => NotifyAsync("textDocument/didChange", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = UriFromFilePath(filePath), ["version"] = version },
            ["contentChanges"] = new JsonArray { (JsonNode)new JsonObject { ["text"] = text } },
        }, cancellationToken);

    public Task DidSaveAsync(string filePath, CancellationToken cancellationToken = default)
        => NotifyAsync("textDocument/didSave", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = UriFromFilePath(filePath) } }, cancellationToken);

    public Task DidCloseAsync(string filePath, CancellationToken cancellationToken = default)
        => NotifyAsync("textDocument/didClose", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = UriFromFilePath(filePath) } }, cancellationToken);

    /// <summary>Files changed on disk: 1 made, 2 changed, 3 deleted.</summary>
    public Task DidChangeWatchedFilesAsync(IEnumerable<(string Path, int Kind)> changes, CancellationToken cancellationToken = default)
    {
        var list = new JsonArray();
        foreach (var (path, kind) in changes) list.Add((JsonNode)new JsonObject { ["uri"] = UriFromFilePath(path), ["type"] = kind });
        return list.Count == 0 ? Task.CompletedTask : NotifyAsync("workspace/didChangeWatchedFiles", new JsonObject { ["changes"] = list }, cancellationToken);
    }

    // --- the editor asks ---

    public async Task<LspHover?> HoverAsync(string filePath, LspPosition position, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync("textDocument/hover", PositionParameters(filePath, position), cancellationToken).ConfigureAwait(false);
        if (result is not JsonObject hover) return null;
        var text = Documentation(hover["contents"]);
        return text.Length == 0 ? null : new LspHover(text, hover["range"] is JsonObject range ? ParseRange(range) : null);
    }

    public async Task<IReadOnlyList<LspLocation>> DefinitionAsync(string filePath, LspPosition position, CancellationToken cancellationToken = default)
        => ParseLocations(await RequestAsync("textDocument/definition", PositionParameters(filePath, position), cancellationToken).ConfigureAwait(false));

    /// <summary>Where the name is written — in its project, in the other projects loaded that it is bound to — its declaration among them or not.</summary>
    public async Task<IReadOnlyList<LspLocation>> ReferencesAsync(string filePath, LspPosition position, bool includeDeclaration = true, CancellationToken cancellationToken = default)
    {
        var parameters = PositionParameters(filePath, position);
        parameters["context"] = new JsonObject { ["includeDeclaration"] = includeDeclaration };
        return ParseLocations(await RequestAsync("textDocument/references", parameters, cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<LspDocumentHighlight>> DocumentHighlightsAsync(string filePath, LspPosition position, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync("textDocument/documentHighlight", PositionParameters(filePath, position), cancellationToken).ConfigureAwait(false);
        var highlights = new List<LspDocumentHighlight>();
        if (result is not JsonArray array) return highlights;
        foreach (var node in array)
        {
            if (node is not JsonObject item || item["range"] is not JsonObject range) continue;
            highlights.Add(new LspDocumentHighlight(ParseRange(range), Int(item["kind"]) ?? 1));
        }
        return highlights;
    }

    public async Task<LspSignatureHelp?> SignatureHelpAsync(string filePath, LspPosition position, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync("textDocument/signatureHelp", PositionParameters(filePath, position), cancellationToken).ConfigureAwait(false);
        if (result is not JsonObject help || help["signatures"] is not JsonArray signatures || signatures.Count == 0) return null;
        var parsed = new List<LspSignature>();
        foreach (var node in signatures)
        {
            if (node is not JsonObject signature) continue;
            var parameters = new List<LspParameter>();
            if (signature["parameters"] is JsonArray list)
            {
                foreach (var parameter in list)
                {
                    if (parameter is not JsonObject item) continue;
                    var label = item["label"] is JsonArray offsets && offsets.Count == 2 ? "" : Str(item["label"]) ?? "";
                    parameters.Add(new LspParameter(label, Documentation(item["documentation"])));
                }
            }
            parsed.Add(new LspSignature(Str(signature["label"]) ?? "", Documentation(signature["documentation"]), parameters));
        }
        return new LspSignatureHelp(parsed, Int(help["activeSignature"]) ?? 0, Int(help["activeParameter"]) ?? 0);
    }

    /// <summary>The outline of a document, a tree; what the editor's outline and breadcrumbs are made of.</summary>
    public async Task<IReadOnlyList<LspSymbol>> DocumentSymbolsAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync("textDocument/documentSymbol", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = UriFromFilePath(filePath) } }, cancellationToken).ConfigureAwait(false);
        if (result is not JsonArray array) return [];
        // Said hierarchically (an object with children), or flat with where each is (an older editor's kind): both read.
        var flat = new List<(LspSymbol Symbol, string? Within)>();
        foreach (var node in array)
        {
            if (node is not JsonObject symbol) continue;
            if (symbol["location"] is JsonObject location)
            {
                var range = location["range"] is JsonObject at ? ParseRange(at) : default;
                flat.Add((new LspSymbol(Str(symbol["name"]) ?? "", Str(symbol["detail"]) ?? "", Int(symbol["kind"]) ?? 0, range, range, []), Str(symbol["containerName"])));
            }
            else if (ParseSymbol(symbol) is { } item) flat.Add((item, null));
        }
        return [.. flat.Where(entry => entry.Within == null).Select(entry => entry.Symbol), .. flat.Where(entry => entry.Within != null).Select(entry => entry.Symbol)];
    }

    private static LspSymbol? ParseSymbol(JsonObject symbol)
    {
        if (symbol["range"] is not JsonObject range || symbol["selectionRange"] is not JsonObject selection) return null;
        var children = new List<LspSymbol>();
        if (symbol["children"] is JsonArray list)
            foreach (var node in list)
                if (node is JsonObject child && ParseSymbol(child) is { } item) children.Add(item);
        return new LspSymbol(Str(symbol["name"]) ?? "", Str(symbol["detail"]) ?? "", Int(symbol["kind"]) ?? 0, ParseRange(range), ParseRange(selection), children);
    }

    public async Task<IReadOnlyList<LspCompletionItem>> CompletionAsync(string filePath, LspPosition position, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync("textDocument/completion", PositionParameters(filePath, position), cancellationToken).ConfigureAwait(false);
        JsonArray? items = result switch
        {
            JsonArray array => array,
            JsonObject list when list["items"] is JsonArray nested => nested,
            _ => null,
        };
        if (items == null) return Array.Empty<LspCompletionItem>();
        var parsed = new List<LspCompletionItem>();
        foreach (var node in items)
        {
            if (node is not JsonObject item) continue;
            LspRange? editRange = null;
            string? editText = null;
            if (item["textEdit"] is JsonObject textEdit)
            {
                editText = Str(textEdit["newText"]) ?? "";
                if (textEdit["range"] is JsonObject range) editRange = ParseRange(range);
                else if (textEdit["insert"] is JsonObject insert) editRange = ParseRange(insert);
            }
            parsed.Add(new LspCompletionItem
            {
                Label = Str(item["label"]) ?? "",
                Detail = Str(item["detail"]) ?? "",
                Documentation = Documentation(item["documentation"]),
                InsertText = Str(item["insertText"]),
                InsertTextFormat = Int(item["insertTextFormat"]) ?? 1,
                TextEditRange = editRange,
                TextEditNewText = editText,
                FilterText = Str(item["filterText"]) ?? "",
                SortText = Str(item["sortText"]),
                AdditionalTextEdits = item["additionalTextEdits"] is JsonArray more ? [.. more.Select(Edit).OfType<LspTextEdit>()] : [],
                Command = item["command"] is JsonObject command ? Str(command["command"]) : null,
            });
        }
        return parsed;

        LspTextEdit? Edit(JsonNode? node)
            => node is JsonObject edit && edit["range"] is JsonObject range ? new LspTextEdit(ParseRange(range), Str(edit["newText"]) ?? "") : null;
    }

    public async Task<LspPrepareRename?> PrepareRenameAsync(string filePath, LspPosition position, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync("textDocument/prepareRename", PositionParameters(filePath, position), cancellationToken).ConfigureAwait(false);
        if (result is not JsonObject item || item["range"] is not JsonObject range) return null;
        return new LspPrepareRename(ParseRange(range), Str(item["placeholder"]) ?? "");
    }

    /// <summary>What renaming a name comes to. An <see cref="LspRequestException"/> where it is not to be renamed, saying why.</summary>
    public async Task<LspWorkspaceEdit?> RenameAsync(string filePath, LspPosition position, string newName, CancellationToken cancellationToken = default)
    {
        var parameters = PositionParameters(filePath, position);
        parameters["newName"] = newName;
        var result = await RequestAsync("textDocument/rename", parameters, cancellationToken).ConfigureAwait(false);
        return result is JsonObject edit ? ParseWorkspaceEdit(edit) : null;
    }

    /// <summary>
    /// Any request of the protocol, as JSON. An <see cref="LspRequestException"/> where the server answers with an error, or
    /// where it is gone; an <see cref="OperationCanceledException"/> where it is given up on (the server is told so).
    /// </summary>
    public async Task<JsonNode?> RequestAsync(string method, JsonNode? parameters, CancellationToken cancellationToken = default)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(LanguageServerClient));
        if (_process.HasExited) throw new LspRequestException("The Arazor language server is not running.");
        var id = Interlocked.Increment(ref _nextRequestId);
        var answer = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = answer;
        try
        {
            await SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters }, cancellationToken).ConfigureAwait(false);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_start.RequestTimeout);
            return await answer.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The server is told to give up on it too: an answer that would come is not waited for any more.
            _ = SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "$/cancelRequest", ["params"] = new JsonObject { ["id"] = id } }, CancellationToken.None).ContinueWith(_ => { }, TaskScheduler.Default);
            throw;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // The server went while the question was on its way, and the pipe broke under it: the question is answered as
            // the ones waiting for an answer are, not with what the pipe said.
            throw new LspRequestException("The Arazor language server exited.");
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    /// <summary>Any notification of the protocol, as JSON.</summary>
    public Task NotifyAsync(string method, JsonNode? parameters, CancellationToken cancellationToken = default)
        => SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters }, cancellationToken);

    // --- the wire ---

    private async Task SendAsync(JsonObject message, CancellationToken cancellationToken)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(LanguageServerClient));
        var body = Encoding.UTF8.GetBytes(message.ToJsonString());
        var header = Encoding.ASCII.GetBytes("Content-Length: " + body.Length.ToString(CultureInfo.InvariantCulture) + "\r\n\r\n");
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _toServer.WriteAsync(header, cancellationToken).ConfigureAwait(false);
            await _toServer.WriteAsync(body, cancellationToken).ConfigureAwait(false);
            await _toServer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (!_reading.IsCancellationRequested)
            {
                var bytes = await ReadMessageAsync(_reading.Token).ConfigureAwait(false);
                if (bytes == null) break;
                if (JsonNode.Parse(bytes) is not JsonObject message) continue;
                if (message["method"] is JsonValue methodValue)
                {
                    if (message["id"] is { } requestId)
                        _ = Task.Run(() => AnswerServerRequestAsync(requestId, methodValue.GetValue<string>(), message["params"]));
                    else
                        DispatchNotification(methodValue.GetValue<string>(), message["params"]);
                }
                else if (message["id"] is JsonValue idValue && idValue.TryGetValue<int>(out var id))
                {
                    if (_pending.TryRemove(id, out var answer))
                    {
                        if (message["error"] is JsonObject error)
                            answer.TrySetException(new LspRequestException(Str(error["message"]) ?? error.ToJsonString()));
                        else
                            answer.TrySetResult(message["result"]?.DeepClone());
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped on purpose.
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or JsonException)
        {
            lock (_stderr) _stderr.Append("\nLanguage server reader ended: ").Append(ex.Message);
        }
        finally
        {
            if (!_shuttingDown && !_disposed)
            {
                foreach (var pending in _pending.Values)
                    pending.TrySetException(new LspRequestException("The Arazor language server exited."));
                _pending.Clear();
                Exited?.Invoke(this);
            }
        }
    }

    private void DispatchNotification(string method, JsonNode? parameters)
    {
        switch (method)
        {
            case "textDocument/publishDiagnostics" when parameters is JsonObject published:
                {
                    if (Str(published["uri"]) is not { } uri || FilePathFromUri(uri) is not { } path) return;
                    var diagnostics = new List<LspDiagnostic>();
                    if (published["diagnostics"] is JsonArray array)
                    {
                        foreach (var node in array)
                        {
                            if (node is not JsonObject item) continue;
                            var range = item["range"] is JsonObject rangeObject ? ParseRange(rangeObject) : default;
                            var code = item["code"] is JsonValue codeValue
                                ? codeValue.TryGetValue<string>(out var asString) ? asString : codeValue.ToJsonString()
                                : null;
                            diagnostics.Add(new LspDiagnostic(path, range, Int(item["severity"]) ?? 1, Str(item["message"]) ?? "", code, Str(item["source"])));
                        }
                    }
                    DiagnosticsPublished?.Invoke(uri, Int(published["version"]), diagnostics);
                    break;
                }
            case "window/showMessage" when parameters is JsonObject message:
                ShowMessage?.Invoke(Int(message["type"]) ?? 3, Str(message["message"]) ?? "");
                break;
            case "window/logMessage" when parameters is JsonObject line:
                Logged?.Invoke(Str(line["message"]) ?? "");
                break;
        }
    }

    private async Task AnswerServerRequestAsync(JsonNode id, string method, JsonNode? parameters)
    {
        JsonNode? result = null;
        switch (method)
        {
            case "workspace/configuration":
                {
                    // Asked for each section by name; answered in that order, with what was started with (what this client has).
                    var answers = new JsonArray();
                    if (parameters?["items"] is JsonArray items)
                        foreach (var item in items) answers.Add((JsonNode)new JsonObject { ["arazor"] = Settings() });
                    result = answers;
                    break;
                }
            case "workspace/applyEdit":
                result = new JsonObject { ["applied"] = ApplyEdit != null && parameters?["edit"] is JsonObject edit && ApplyEdit(ParseWorkspaceEdit(edit)) };
                break;
            case "client/registerCapability":
                {
                    if (WatchersAsked(parameters, "registrations") is { } asked)
                    {
                        Watchers = asked;
                        WatchersChanged?.Invoke(asked);
                    }
                    break;
                }
            case "client/unregisterCapability":
                Watchers = null;
                WatchersChanged?.Invoke(null);
                break;
        }

        var response = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result };
        try
        {
            await SendAsync(response, _reading.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The server is gone, or going: nothing more reaches it.
        }
    }

    /// <summary>The patterns a registration of file watching asks for, or null where the message is not one.</summary>
    private static IReadOnlyList<string>? WatchersAsked(JsonNode? parameters, string key)
    {
        if (parameters?[key] is not JsonArray registrations) return null;
        var patterns = new List<string>();
        foreach (var node in registrations)
        {
            if (node is not JsonObject registration || Str(registration["method"]) != "workspace/didChangeWatchedFiles") continue;
            if (registration["registerOptions"]?["watchers"] is not JsonArray watchers) continue;
            foreach (var watcher in watchers)
                if (watcher?["globPattern"] is { } glob && Str(glob) is { } pattern) patterns.Add(pattern);
        }
        return patterns;
    }

    private async Task<byte[]?> ReadMessageAsync(CancellationToken token)
    {
        var header = new List<byte>();
        var one = new byte[1];
        while (true)
        {
            var read = await _fromServer.ReadAsync(one, token).ConfigureAwait(false);
            if (read == 0) return null;
            header.Add(one[0]);
            if (header.Count >= 4 && header[^4] == '\r' && header[^3] == '\n' && header[^2] == '\r' && header[^1] == '\n') break;
        }
        var contentLength = 0;
        foreach (var line in Encoding.ASCII.GetString(header.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                contentLength = int.Parse(line["Content-Length:".Length..].Trim(), CultureInfo.InvariantCulture);
        }
        if (contentLength <= 0) return null;
        var body = new byte[contentLength];
        await _fromServer.ReadExactlyAsync(body, token).ConfigureAwait(false);
        return body;
    }

    private static JsonObject PositionParameters(string filePath, LspPosition position)
        => new()
        {
            ["textDocument"] = new JsonObject { ["uri"] = UriFromFilePath(filePath) },
            ["position"] = new JsonObject { ["line"] = position.Line, ["character"] = position.Character },
        };

    private static string LanguageId(string filePath)
        => Path.GetExtension(filePath).Equals(".arazor", StringComparison.OrdinalIgnoreCase) ? "arazor" : "csharp";

    private static LspRange ParseRange(JsonNode? node)
    {
        var start = node?["start"];
        var end = node?["end"];
        return new LspRange(new LspPosition(Int(start?["line"]) ?? 0, Int(start?["character"]) ?? 0), new LspPosition(Int(end?["line"]) ?? 0, Int(end?["character"]) ?? 0));
    }

    private static List<LspLocation> ParseLocations(JsonNode? result)
    {
        var locations = new List<LspLocation>();
        if (result is JsonArray array)
        {
            foreach (var node in array) AddLocation(locations, node);
        }
        else if (result is JsonObject single)
        {
            AddLocation(locations, single);
        }
        return locations;
    }

    private static void AddLocation(List<LspLocation> locations, JsonNode? node)
    {
        if (node is not JsonObject item) return;
        var uri = Str(item["uri"]) ?? Str(item["targetUri"]);
        if (string.IsNullOrEmpty(uri)) return;
        var where = item["targetSelectionRange"] ?? item["range"] ?? item["targetRange"];
        if (where is not JsonObject range) return;
        locations.Add(new LspLocation(uri, FilePathFromUri(uri), ParseRange(range)));
    }

    private static LspWorkspaceEdit ParseWorkspaceEdit(JsonObject edit)
    {
        var workspaceEdit = new LspWorkspaceEdit();
        if (edit["changes"] is JsonObject changes)
        {
            // Said by document: its address, then the edits in it.
            foreach (var (uri, editsNode) in changes)
            {
                if (editsNode is JsonArray edits) AddChanges(workspaceEdit, uri, edits);
            }
        }
        if (edit["documentChanges"] is JsonArray documentChanges)
        {
            foreach (var change in documentChanges)
            {
                if (change is not JsonObject item) continue;
                // Said with a "kind": a file renamed, created or deleted.
                if (item["kind"] is JsonValue)
                {
                    workspaceEdit.HasFileOperations = true;
                    var old = FilePathFromUri(Str(item["oldUri"]) ?? "") ?? "";
                    var to = FilePathFromUri(Str(item["newUri"]) ?? "") ?? "";
                    if (Str(item["kind"]) == "rename" && old.Length > 0 && to.Length > 0) workspaceEdit.RenamedFiles.Add((old, to));
                    continue;
                }
                var document = Str(item["textDocument"]?["uri"]);
                if (!string.IsNullOrEmpty(document) && item["edits"] is JsonArray edits) AddChanges(workspaceEdit, document, edits);
            }
        }
        return workspaceEdit;
    }

    private static void AddChanges(LspWorkspaceEdit target, string uri, JsonArray edits)
    {
        var path = FilePathFromUri(uri);
        if (path == null) return;
        foreach (var node in edits)
        {
            if (node is not JsonObject edit || edit["range"] is not JsonObject range) continue;
            target.TextChanges.Add((path, ParseRange(range), Str(edit["newText"]) ?? ""));
        }
    }

    private static string Documentation(JsonNode? node)
        => node switch
        {
            null => "",
            JsonValue value => Str(value) ?? "",
            JsonArray array => string.Join("\n\n", array.Select(Documentation).Where(text => text.Length > 0)),
            JsonObject markup => Str(markup["value"]) ?? Str(markup["language"]) ?? "",
            _ => "",
        };

    private static string? Str(JsonNode? node)
    {
        if (node is JsonValue value)
        {
            if (value.TryGetValue<string>(out var text)) return text;
            return value.ToJsonString();
        }
        return null;
    }

    private static int? Int(JsonNode? node)
    {
        if (node is JsonValue value)
        {
            if (value.TryGetValue<int>(out var number)) return number;
            if (value.TryGetValue<long>(out var longer)) return checked((int)longer);
        }
        return null;
    }

    /// <summary>Stops the server as the protocol says (shutdown, exit), and makes sure it is gone.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _shuttingDown = true;
        try
        {
            if (!_process.HasExited)
            {
                try
                {
                    await RequestAsync("shutdown", null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                    await NotifyAsync("exit", null, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is LspRequestException or OperationCanceledException or TimeoutException or ObjectDisposedException or IOException)
                {
                    // Not answered: it is made to stop below.
                }
                try { await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
                catch (TimeoutException) { }
                if (!_process.HasExited)
                {
                    try { _process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                }
            }
        }
        finally
        {
            _disposed = true;
            _reading.Cancel();
            try { _toServer.Dispose(); } catch (IOException) { }
            try { _fromServer.Dispose(); } catch (IOException) { }
            try { await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); } catch (TimeoutException) { }
            _process.Dispose();
        }
    }
}
