using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Forge.Lsp;

public sealed class LspRequestException : Exception
{
    public LspRequestException(string message) : base(message)
    {
    }
}

/// <summary>
/// The child-process half of the Arazor language service. Forge only speaks LSP to it.
/// All methods are safe to call from the UI; notifications are raised from the reader task.
/// </summary>
public sealed class LanguageServerSession : IAsyncDisposable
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
    private int _nextRequestId;
    private bool _disposed;
    private bool _shuttingDown;

    private LanguageServerSession(Process process, string workspacePath, string? logPath)
    {
        _process = process;
        _toServer = process.StandardInput.BaseStream;
        _fromServer = process.StandardOutput.BaseStream;
        WorkspacePath = workspacePath;
        LogPath = logPath;
        _readLoop = Task.Run(ReadLoopAsync);
        _stderrLoop = Task.Run(async () =>
        {
            try
            {
                var buffer = new char[1024];
                int read;
                while ((read = await process.StandardError.ReadAsync(buffer, _reading.Token)) > 0)
                    lock (_stderr) _stderr.Append(buffer, 0, read);
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    public string WorkspacePath { get; }

    public string? LogPath { get; }

    public string ServerName { get; private set; } = "";

    public string ServerVersion { get; private set; } = "";

    public int ProcessId => _process.Id;

    public bool IsRunning => !_disposed && !_process.HasExited;

    public string Stderr
    {
        get { lock (_stderr) return _stderr.ToString(); }
    }

    public event Action<string, int?, IReadOnlyList<LspDiagnostic>>? DiagnosticsPublished;

    public event Action<int, string>? ShowMessage;

    public event Action<LanguageServerSession>? Exited;

    public static string UriFromFilePath(string path) => new Uri(Path.GetFullPath(path)).AbsoluteUri;

    public static string? FilePathFromUri(string uri)
    {
        if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile)
            return Path.GetFullPath(parsed.LocalPath);
        return null;
    }

    public static async Task<LanguageServerSession> StartAsync(
        string workspacePath, string dotnetPath, string serverPath, string? logPath, CancellationToken cancellationToken = default)
    {
        if (logPath != null)
        {
            var folder = Path.GetDirectoryName(logPath);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        }

        var start = new ProcessStartInfo(dotnetPath)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workspacePath,
        };
        start.ArgumentList.Add(serverPath);
        start.ArgumentList.Add("--stdio");
        start.ArgumentList.Add("--dotnet");
        start.ArgumentList.Add(dotnetPath);
        if (logPath != null)
        {
            start.ArgumentList.Add("--log");
            start.ArgumentList.Add(logPath);
        }

        var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the Arazor language server.");
        var session = new LanguageServerSession(process, workspacePath, logPath);
        try
        {
            await session.InitializeAsync(cancellationToken);
            return session;
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }
    }

    private async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var workspaceUri = UriFromFilePath(WorkspacePath);
        var parameters = new JsonObject
        {
            ["processId"] = Environment.ProcessId,
            ["rootUri"] = null,
            ["workspaceFolders"] = new JsonArray
            {
                (JsonNode)new JsonObject { ["uri"] = workspaceUri, ["name"] = Path.GetFileName(WorkspacePath) },
            },
            ["capabilities"] = new JsonObject
            {
                ["window"] = new JsonObject { ["workDoneProgress"] = false },
                ["textDocument"] = new JsonObject
                {
                    ["synchronization"] = new JsonObject { ["didSave"] = true },
                    ["publishDiagnostics"] = new JsonObject { ["versionSupport"] = true },
                    ["hover"] = new JsonObject
                    {
                        ["contentFormat"] = new JsonArray("markdown", "plaintext"),
                    },
                    ["completion"] = new JsonObject
                    {
                        ["completionItem"] = new JsonObject
                        {
                            ["documentationFormat"] = new JsonArray("markdown", "plaintext"),
                        },
                    },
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
            ["initializationOptions"] = new JsonObject
            {
                ["arazor"] = new JsonObject { ["diagnostics"] = true },
            },
        };

        var result = await RequestAsync("initialize", parameters, cancellationToken).ConfigureAwait(false);
        if (result is JsonObject answer)
        {
            if (answer["serverInfo"] is JsonObject info)
            {
                ServerName = Str(info["name"]) ?? "";
                ServerVersion = Str(info["version"]) ?? "";
            }
        }
        await NotifyAsync("initialized", new JsonObject(), cancellationToken).ConfigureAwait(false);
    }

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

    public Task DidChangeAsync(string filePath, string text, int version, CancellationToken cancellationToken = default)
        => NotifyAsync("textDocument/didChange", new JsonObject
        {
            ["textDocument"] = new JsonObject
            {
                ["uri"] = UriFromFilePath(filePath),
                ["version"] = version,
            },
            ["contentChanges"] = new JsonArray
            {
                (JsonNode)new JsonObject { ["text"] = text },
            },
        }, cancellationToken);

    public Task DidSaveAsync(string filePath, CancellationToken cancellationToken = default)
        => NotifyAsync("textDocument/didSave", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = UriFromFilePath(filePath) },
        }, cancellationToken);

    public Task DidCloseAsync(string filePath, CancellationToken cancellationToken = default)
        => NotifyAsync("textDocument/didClose", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = UriFromFilePath(filePath) },
        }, cancellationToken);

    public Task DidChangeWatchedFilesAsync(IEnumerable<(string Path, int Kind)> changes, CancellationToken cancellationToken = default)
    {
        var list = new JsonArray();
        foreach (var (path, kind) in changes)
        {
            list.Add((JsonNode)new JsonObject
            {
                ["uri"] = UriFromFilePath(path),
                ["type"] = kind,
            });
        }
        return list.Count == 0
            ? Task.CompletedTask
            : NotifyAsync("workspace/didChangeWatchedFiles", new JsonObject { ["changes"] = list }, cancellationToken);
    }

    public async Task<LspHover?> HoverAsync(string filePath, LspPosition position, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync("textDocument/hover", PositionParameters(filePath, position), cancellationToken).ConfigureAwait(false);
        if (result is not JsonObject hover) return null;
        var text = Documentation(hover["contents"]);
        if (string.IsNullOrEmpty(text)) return null;
        return new LspHover
        {
            Text = text,
            Range = hover["range"] is JsonObject range ? ParseRange(range) : null,
        };
    }

    public async Task<IReadOnlyList<LspLocation>> DefinitionAsync(string filePath, LspPosition position, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync("textDocument/definition", PositionParameters(filePath, position), cancellationToken).ConfigureAwait(false);
        return ParseLocations(result);
    }

    public async Task<IReadOnlyList<LspLocation>> ReferencesAsync(string filePath, LspPosition position, CancellationToken cancellationToken = default)
    {
        var parameters = PositionParameters(filePath, position);
        parameters["context"] = new JsonObject { ["includeDeclaration"] = true };
        var result = await RequestAsync("textDocument/references", parameters, cancellationToken).ConfigureAwait(false);
        return ParseLocations(result);
    }

    public async Task<IReadOnlyList<LspDocumentHighlight>> DocumentHighlightsAsync(string filePath, LspPosition position, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync("textDocument/documentHighlight", PositionParameters(filePath, position), cancellationToken).ConfigureAwait(false);
        var highlights = new List<LspDocumentHighlight>();
        if (result is not JsonArray array) return highlights;
        foreach (var node in array)
        {
            if (node is not JsonObject item || item["range"] is not JsonObject range) continue;
            highlights.Add(new LspDocumentHighlight
            {
                Range = ParseRange(range),
                Kind = Int(item["kind"]) ?? 1,
            });
        }
        return highlights;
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
            var documentation = Documentation(item["documentation"]);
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
                Documentation = documentation,
                InsertText = Str(item["insertText"]),
                InsertTextFormat = Int(item["insertTextFormat"]) ?? 1,
                TextEditRange = editRange,
                TextEditNewText = editText,
                FilterText = Str(item["filterText"]) ?? "",
                SortText = Str(item["sortText"]),
            });
        }
        return parsed;
    }

    public async Task<LspPrepareRename?> PrepareRenameAsync(string filePath, LspPosition position, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync("textDocument/prepareRename", PositionParameters(filePath, position), cancellationToken).ConfigureAwait(false);
        if (result is not JsonObject item || item["range"] is not JsonObject range) return null;
        return new LspPrepareRename
        {
            Range = ParseRange(range),
            Placeholder = Str(item["placeholder"]) ?? "",
        };
    }

    public async Task<LspWorkspaceEdit?> RenameAsync(string filePath, LspPosition position, string newName, CancellationToken cancellationToken = default)
    {
        var parameters = PositionParameters(filePath, position);
        parameters["newName"] = newName;
        var result = await RequestAsync("textDocument/rename", parameters, cancellationToken).ConfigureAwait(false);
        return result is JsonObject edit ? ParseWorkspaceEdit(edit) : null;
    }

    public async Task<JsonNode?> RequestAsync(string method, JsonNode? parameters, CancellationToken cancellationToken = default)
    {
        var id = Interlocked.Increment(ref _nextRequestId);
        var answer = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = answer;
        try
        {
            await SendAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["method"] = method,
                ["params"] = parameters,
            }, cancellationToken).ConfigureAwait(false);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            return await answer.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _pending.TryRemove(id, out _);
            throw;
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    public Task NotifyAsync(string method, JsonNode? parameters, CancellationToken cancellationToken = default)
        => SendAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = method,
            ["params"] = parameters,
        }, cancellationToken);

    private async Task SendAsync(JsonObject message, CancellationToken cancellationToken)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(LanguageServerSession));
        var body = Encoding.UTF8.GetBytes(message.ToJsonString());
        var header = Encoding.ASCII.GetBytes("Content-Length: " + body.Length + "\r\n\r\n");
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
                    {
                        _ = Task.Run(() => AnswerServerRequestAsync(requestId, methodValue.GetValue<string>(), message["params"]));
                    }
                    else
                    {
                        DispatchNotification(methodValue.GetValue<string>(), message["params"]);
                    }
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
        if (method == "textDocument/publishDiagnostics" && parameters is JsonObject published)
        {
            var uri = Str(published["uri"]);
            if (string.IsNullOrEmpty(uri)) return;
            var path = FilePathFromUri(uri);
            if (path == null) return;
            var version = Int(published["version"]);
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
                    diagnostics.Add(new LspDiagnostic
                    {
                        FilePath = path,
                        Range = range,
                        Severity = Int(item["severity"]) ?? 1,
                        Message = Str(item["message"]) ?? "",
                        Code = code,
                        Source = Str(item["source"]),
                    });
                }
            }
            DiagnosticsPublished?.Invoke(uri, version, diagnostics);
        }
        else if (method == "window/showMessage" && parameters is JsonObject message)
        {
            ShowMessage?.Invoke(Int(message["type"]) ?? 3, Str(message["message"]) ?? "");
        }
    }

    private async Task AnswerServerRequestAsync(JsonNode id, string method, JsonNode? parameters)
    {
        JsonNode? result = null;
        if (method == "workspace/configuration" && parameters?["items"] is JsonArray items)
        {
            var answers = new JsonArray();
            foreach (var _ in items) answers.Add((JsonNode)new JsonObject { ["diagnostics"] = true });
            result = answers;
        }
        else if (method == "workspace/applyEdit")
        {
            result = new JsonObject { ["applied"] = false };
        }

        var response = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id.DeepClone(),
            ["result"] = result,
        };
        try
        {
            var body = Encoding.UTF8.GetBytes(response.ToJsonString());
            await _writeGate.WaitAsync(_reading.Token).ConfigureAwait(false);
            try
            {
                await _toServer.WriteAsync(Encoding.ASCII.GetBytes("Content-Length: " + body.Length + "\r\n\r\n"), _reading.Token).ConfigureAwait(false);
                await _toServer.WriteAsync(body, _reading.Token).ConfigureAwait(false);
                await _toServer.FlushAsync(_reading.Token).ConfigureAwait(false);
            }
            finally
            {
                _writeGate.Release();
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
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
                contentLength = int.Parse(line["Content-Length:".Length..].Trim(), System.Globalization.CultureInfo.InvariantCulture);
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
        return new LspRange(
            new LspPosition(Int(start?["line"]) ?? 0, Int(start?["character"]) ?? 0),
            new LspPosition(Int(end?["line"]) ?? 0, Int(end?["character"]) ?? 0));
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
        JsonNode? range = item["targetSelectionRange"] ?? item["range"] ?? item["targetRange"];
        if (range is not JsonObject rangeObject) return;
        locations.Add(new LspLocation
        {
            Uri = uri,
            FilePath = FilePathFromUri(uri),
            Range = ParseRange(rangeObject),
        });
    }

    private static LspWorkspaceEdit ParseWorkspaceEdit(JsonObject edit)
    {
        var workspaceEdit = new LspWorkspaceEdit();
        if (edit["changes"] is JsonObject changes)
        {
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
                if (item["kind"] is JsonValue)
                {
                    workspaceEdit.HasFileOperations = true;
                    continue;
                }
                var uri = Str(item["textDocument"]?["uri"]);
                if (!string.IsNullOrEmpty(uri) && item["edits"] is JsonArray edits)
                    AddChanges(workspaceEdit, uri, edits);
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
            target.TextChanges.Add(new LspTextChange
            {
                FilePath = path,
                Range = ParseRange(range),
                NewText = Str(edit["newText"]) ?? "",
            });
        }
    }

    private static string Documentation(JsonNode? node)
    {
        return node switch
        {
            null => "",
            JsonValue value => Str(value) ?? "",
            JsonArray array => string.Join("\n\n", array.Select(Documentation).Where(text => text.Length > 0)),
            JsonObject markup => Str(markup["value"]) ?? Str(markup["language"]) ?? "",
            _ => "",
        };
    }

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
                catch
                {
                }
                try { await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
                catch { }
                if (!_process.HasExited)
                {
                    try { _process.Kill(entireProcessTree: true); } catch { }
                }
            }
        }
        finally
        {
            _disposed = true;
            _reading.Cancel();
            try { _toServer.Dispose(); } catch { }
            try { _fromServer.Dispose(); } catch { }
            try { await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); } catch { }
            _process.Dispose();
        }
    }
}
