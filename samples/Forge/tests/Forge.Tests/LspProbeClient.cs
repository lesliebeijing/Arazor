using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Forge.Tests;

/// <summary>Minimal LSP client for the M0 subprocess probe. Not the Forge product client.</summary>
internal sealed class LspProbeClient : IAsyncDisposable
{
    private readonly Process _process;
    private readonly Stream _toServer;
    private readonly Stream _fromServer;
    private readonly CancellationTokenSource _reading = new();
    private readonly Task _reader;
    private readonly Task _stderrReader;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonNode>> _pending = new();
    private readonly List<(string Method, JsonNode? Params)> _notifications = new();
    private readonly object _gate = new();
    private readonly StringBuilder _stderr = new();
    private int _nextId;

    private LspProbeClient(Process process, string logPath)
    {
        _process = process;
        _toServer = process.StandardInput.BaseStream;
        _fromServer = process.StandardOutput.BaseStream;
        LogPath = logPath;
        _reader = Task.Run(ReadLoopAsync);
        _stderrReader = Task.Run(async () =>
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

    public string LogPath { get; }

    public string Stderr
    {
        get { lock (_stderr) return _stderr.ToString(); }
    }

    public static string RepoRoot()
    {
        var directory = AppContext.BaseDirectory;
        while (directory != null && !File.Exists(Path.Combine(directory, "Arazor.slnx")))
            directory = Path.GetDirectoryName(directory);
        return directory ?? throw new FileNotFoundException("Arazor.slnx");
    }

    public static string DotnetPath()
    {
        var root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (root != null)
        {
            var candidate = Path.Combine(root, "dotnet");
            if (File.Exists(candidate)) return candidate;
        }
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', ';'))
        {
            var candidate = Path.Combine(folder, "dotnet");
            if (File.Exists(candidate)) return candidate;
        }
        return "dotnet";
    }

    public static async Task<LspProbeClient> StartAsync(string workingDirectory, string? serverPath = null)
    {
        var root = RepoRoot();
        var server = serverPath ?? Path.Combine(root, "src", "Arazor.LanguageServer", "bin", "Debug", "net10.0", "Arazor.LanguageServer.dll");
        if (!File.Exists(server)) throw new FileNotFoundException("Build Arazor.LanguageServer first.", server);
        var logPath = Path.Combine(Path.GetTempPath(), "forge-lsp-" + Guid.NewGuid().ToString("N") + ".log");
        var start = new ProcessStartInfo(DotnetPath())
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workingDirectory,
        };
        start.ArgumentList.Add(server);
        start.ArgumentList.Add("--stdio");
        start.ArgumentList.Add("--dotnet");
        start.ArgumentList.Add(DotnetPath());
        start.ArgumentList.Add("--log");
        start.ArgumentList.Add(logPath);
        var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the Arazor language server.");
        return new LspProbeClient(process, logPath);
    }

    public async Task<JsonNode?> InitializeAsync(string workspace)
    {
        var result = await RequestAsync("initialize", new
        {
            processId = Environment.ProcessId,
            rootUri = (string?)null,
            workspaceFolders = new[]
            {
                new { uri = new Uri(workspace).AbsoluteUri, name = Path.GetFileName(workspace) },
            },
            capabilities = new
            {
                window = new { workDoneProgress = true },
                textDocument = new
                {
                    synchronization = new { didSave = true },
                    publishDiagnostics = new { versionSupport = true },
                    hover = new { contentFormat = new[] { "markdown", "plaintext" } },
                    completion = new { completionItem = new { documentationFormat = new[] { "markdown", "plaintext" } } },
                    references = new { },
                    documentHighlight = new { },
                    rename = new { prepareSupport = true },
                },
                workspace = new
                {
                    configuration = true,
                    didChangeConfiguration = new { dynamicRegistration = false },
                },
            },
            initializationOptions = new { arazor = new { diagnostics = true } },
        });
        await NotifyAsync("initialized", new { });
        return result;
    }

    public async Task<JsonNode?> RequestAsync(string method, object? parameters, int timeoutMs = 30000)
    {
        var id = Interlocked.Increment(ref _nextId);
        var answer = new TaskCompletionSource<JsonNode>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = answer;
        await SendAsync(method, parameters, id);
        using var timeout = new CancellationTokenSource(timeoutMs);
        var finished = await Task.WhenAny(answer.Task, Task.Delay(Timeout.Infinite, timeout.Token));
        if (finished != answer.Task)
        {
            throw new TimeoutException($"The server did not answer \"{method}\" in {timeoutMs} ms. {State()}");
        }
        var message = await answer.Task;
        if (message["error"] is { } error)
            return new JsonObject { ["error"] = error.DeepClone() };
        return message["result"]?.DeepClone();
    }

    public Task NotifyAsync(string method, object? parameters) => SendAsync(method, parameters, null);

    public async Task<JsonObject> WaitForNotificationAsync(string method, Func<JsonObject, bool>? predicate = null, int timeoutMs = 30000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            lock (_gate)
            {
                foreach (var (seen, parameters) in _notifications)
                {
                    if (seen != method || parameters is not JsonObject obj) continue;
                    if (predicate == null || predicate(obj)) return obj;
                }
            }
            if (Environment.TickCount64 > deadline)
                throw new TimeoutException($"No matching \"{method}\" notification in {timeoutMs} ms. {State()}");
            await Task.Delay(20);
        }
    }

    public IReadOnlyList<(string Method, JsonNode? Params)> Notifications
    {
        get
        {
            lock (_gate) return _notifications.ToArray();
        }
    }

    public string State()
    {
        lock (_gate)
        {
            return $"notifications={string.Join(',', _notifications.Select(n => n.Method).Distinct())}; " +
                   $"stderr=\"{Stderr[..Math.Min(Stderr.Length, 1200)]}\"; log={LogPath}";
        }
    }

    private async Task SendAsync(string method, object? parameters, int? id)
    {
        var message = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = method,
        };
        if (id is { } value) message["id"] = value;
        if (parameters != null) message["params"] = JsonSerializer.SerializeToNode(parameters);
        var body = Encoding.UTF8.GetBytes(message.ToJsonString());
        var header = Encoding.ASCII.GetBytes("Content-Length: " + body.Length + "\r\n\r\n");
        await _toServer.WriteAsync(header);
        await _toServer.WriteAsync(body);
        await _toServer.FlushAsync();
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (!_reading.IsCancellationRequested)
            {
                var bytes = await ReadMessageAsync(_reading.Token);
                if (bytes == null) break;
                var node = JsonNode.Parse(bytes);
                if (node is not JsonObject message) continue;
                if (message["id"] is { } id && message["method"] is JsonValue method)
                {
                    _ = Task.Run(() => AnswerServerRequestAsync(id.DeepClone(), method.GetValue<string>(), message["params"]));
                }
                else if (message["id"] is { } responseId)
                {
                    var number = responseId.GetValue<int>();
                    if (_pending.TryRemove(number, out var answer)) answer.TrySetResult(message);
                }
                else if (message["method"] is JsonValue notificationMethod)
                {
                    lock (_gate)
                    {
                        _notifications.Add((notificationMethod.GetValue<string>(), message["params"]?.DeepClone()));
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            lock (_stderr) _stderr.Append("\nLspProbeClient reader error: ").Append(ex);
        }
    }

    private async Task AnswerServerRequestAsync(JsonNode id, string method, JsonNode? parameters)
    {
        JsonNode? result = null;
        if (method == "workspace/configuration" && parameters?["items"] is JsonArray items)
        {
            var answers = new JsonArray();
            foreach (var _ in items) answers.Add(new JsonObject { ["diagnostics"] = true });
            result = answers;
        }
        var response = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["result"] = result,
        };
        try
        {
            var body = Encoding.UTF8.GetBytes(response.ToJsonString());
            await _toServer.WriteAsync(Encoding.ASCII.GetBytes("Content-Length: " + body.Length + "\r\n\r\n"));
            await _toServer.WriteAsync(body);
            await _toServer.FlushAsync();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task<byte[]?> ReadMessageAsync(CancellationToken token)
    {
        var header = new List<byte>();
        var one = new byte[1];
        while (true)
        {
            var read = await _fromServer.ReadAsync(one, token);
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
        await _fromServer.ReadExactlyAsync(body, token);
        return body;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await RequestAsync("shutdown", null, 3000);
            await NotifyAsync("exit", null);
            await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch
        {
            try { _process.Kill(entireProcessTree: true); } catch { }
        }
        finally
        {
            _reading.Cancel();
            try { _toServer.Dispose(); } catch { }
            try { _fromServer.Dispose(); } catch { }
            try { await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(1)); } catch { }
            try { _process.Dispose(); } catch { }
        }
    }
}
