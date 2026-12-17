using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Forge.Debugging;

public sealed class DebugRequestException : Exception
{
    public DebugRequestException(string message) : base(message)
    {
    }
}

/// <summary>
/// A netcoredbg child process and the DAP session it speaks. The UI never touches the DAP wire.
/// Events are raised from the reader task; callers marshal to their UI thread.
/// </summary>
public sealed class DebugSession : IAsyncDisposable
{
    private readonly Process _process;
    private readonly Stream _toAdapter;
    private readonly Stream _fromAdapter;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _pending = new();
    private readonly CancellationTokenSource _reading = new();
    private readonly Task _reader;
    private readonly Task _stderrReader;
    private readonly TaskCompletionSource _initialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly StringBuilder _stderr = new();
    private int _nextSequence;
    private bool _disposed;
    private bool _shuttingDown;

    private DebugSession(Process process)
    {
        _process = process;
        _toAdapter = process.StandardInput.BaseStream;
        _fromAdapter = process.StandardOutput.BaseStream;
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

    public JsonObject Capabilities { get; private set; } = new();

    public int ProcessId => _process.Id;

    public string Stderr
    {
        get { lock (_stderr) return _stderr.ToString(); }
    }

    public event Action<DebugStoppedInfo>? Stopped;

    public event Action<DebugOutputEvent>? Output;

    public event Action<DebugBreakpoint>? BreakpointChanged;

    public event Action<int>? Exited;

    public event Action? Terminated;

    public event Action<DebugSession, string>? ConnectionLost;

    public static DebugSession Start(string netcoredbgPath)
    {
        var start = new ProcessStartInfo(netcoredbgPath)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add("--interpreter=vscode");
        var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start netcoredbg.");
        return new DebugSession(process);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var body = await RequestAsync("initialize", new JsonObject
        {
            ["adapterID"] = "coreclr",
            ["linesStartAt1"] = true,
            ["columnsStartAt1"] = true,
            ["pathFormat"] = "path",
            ["clientID"] = "forge",
            ["supportsRunInTerminalRequest"] = false,
        }, 30000, cancellationToken).ConfigureAwait(false);
        Capabilities = body ?? new JsonObject();
    }

    public async Task LaunchAsync(DebugLaunchOptions options, CancellationToken cancellationToken = default)
    {
        var arguments = new JsonObject
        {
            ["program"] = options.Program,
            ["cwd"] = options.Cwd,
            ["args"] = StringArray(options.Args),
            ["justMyCode"] = false,
            ["stopAtEntry"] = options.StopAtEntry,
        };
        var environment = new JsonObject();
        foreach (var pair in options.Env) environment[pair.Key] = pair.Value;
        if (environment.Count > 0) arguments["env"] = environment;

        var launch = RequestAsync("launch", arguments, 30000, cancellationToken);
        await _initialized.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
        foreach (var breakpoints in options.Breakpoints)
            await SetBreakpointsAsync(breakpoints.Key, breakpoints.Value, cancellationToken).ConfigureAwait(false);
        await RequestAsync("configurationDone", new JsonObject(), 30000, cancellationToken).ConfigureAwait(false);
        await launch.ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DebugBreakpoint>> SetBreakpointsAsync(
        string filePath, IEnumerable<int> lines, CancellationToken cancellationToken = default)
    {
        var list = new JsonArray();
        foreach (var line in lines) list.Add((JsonNode)new JsonObject { ["line"] = line });
        var body = await RequestAsync("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = filePath },
            ["breakpoints"] = list,
        }, 30000, cancellationToken).ConfigureAwait(false);
        var result = new List<DebugBreakpoint>();
        if (body?["breakpoints"] is JsonArray array)
        {
            foreach (var node in array)
            {
                if (node is not JsonObject item) continue;
                result.Add(new DebugBreakpoint
                {
                    FilePath = filePath,
                    Line = Int(item["line"]) ?? 0,
                    Verified = Bool(item["verified"]) ?? false,
                    Message = Str(item["message"]) ?? "",
                    Id = Int(item["id"]) ?? 0,
                });
            }
        }
        return result;
    }

    public async Task<IReadOnlyList<DebugThread>> GetThreadsAsync(CancellationToken cancellationToken = default)
    {
        var body = await RequestAsync("threads", new JsonObject(), 30000, cancellationToken).ConfigureAwait(false);
        var result = new List<DebugThread>();
        if (body?["threads"] is JsonArray array)
        {
            foreach (var node in array)
            {
                if (node is not JsonObject item) continue;
                result.Add(new DebugThread { Id = Int(item["id"]) ?? 0, Name = Str(item["name"]) ?? "" });
            }
        }
        return result;
    }

    public async Task<IReadOnlyList<DebugStackFrame>> GetStackTraceAsync(int threadId, CancellationToken cancellationToken = default)
    {
        var body = await RequestAsync("stackTrace", new JsonObject
        {
            ["threadId"] = threadId,
            ["levels"] = 50,
        }, 30000, cancellationToken).ConfigureAwait(false);
        var result = new List<DebugStackFrame>();
        if (body?["stackFrames"] is JsonArray array)
        {
            foreach (var node in array)
            {
                if (node is not JsonObject item) continue;
                result.Add(new DebugStackFrame
                {
                    Id = Int(item["id"]) ?? 0,
                    Name = Str(item["name"]) ?? "",
                    FilePath = Str(item["source"]?["path"]),
                    Line = Int(item["line"]) ?? 0,
                    Column = Int(item["column"]) ?? 1,
                });
            }
        }
        return result;
    }

    public async Task<IReadOnlyList<(string Name, int VariablesReference)>> GetScopesAsync(int frameId, CancellationToken cancellationToken = default)
    {
        var body = await RequestAsync("scopes", new JsonObject { ["frameId"] = frameId }, 30000, cancellationToken).ConfigureAwait(false);
        var result = new List<(string, int)>();
        if (body?["scopes"] is JsonArray array)
        {
            foreach (var node in array)
            {
                if (node is not JsonObject item) continue;
                result.Add((Str(item["name"]) ?? "", Int(item["variablesReference"]) ?? 0));
            }
        }
        return result;
    }

    public async Task<IReadOnlyList<DebugVariable>> GetVariablesAsync(int variablesReference, CancellationToken cancellationToken = default)
    {
        var body = await RequestAsync("variables", new JsonObject
        {
            ["variablesReference"] = variablesReference,
        }, 30000, cancellationToken).ConfigureAwait(false);
        var result = new List<DebugVariable>();
        if (body?["variables"] is JsonArray array)
        {
            foreach (var node in array)
            {
                if (node is not JsonObject item) continue;
                result.Add(new DebugVariable
                {
                    Name = Str(item["name"]) ?? "",
                    Value = Str(item["value"]) ?? "",
                    Type = Str(item["type"]) ?? "",
                    VariablesReference = Int(item["variablesReference"]) ?? 0,
                    EvaluateName = Str(item["evaluateName"]),
                });
            }
        }
        return result;
    }

    public async Task<DebugEvaluation?> EvaluateAsync(string expression, int frameId, CancellationToken cancellationToken = default)
    {
        var body = await RequestAsync("evaluate", new JsonObject
        {
            ["expression"] = expression,
            ["frameId"] = frameId,
            ["context"] = "watch",
        }, 30000, cancellationToken).ConfigureAwait(false);
        if (body == null) return null;
        return new DebugEvaluation
        {
            Result = Str(body["result"]) ?? "",
            Type = Str(body["type"]) ?? "",
            VariablesReference = Int(body["variablesReference"]) ?? 0,
        };
    }

    public async Task ContinueAsync(int threadId, CancellationToken cancellationToken = default)
        => await RequestAsync("continue", new JsonObject { ["threadId"] = threadId }, 30000, cancellationToken).ConfigureAwait(false);

    public async Task NextAsync(int threadId, CancellationToken cancellationToken = default)
        => await RequestAsync("next", new JsonObject { ["threadId"] = threadId }, 30000, cancellationToken).ConfigureAwait(false);

    public async Task StepInAsync(int threadId, CancellationToken cancellationToken = default)
        => await RequestAsync("stepIn", new JsonObject { ["threadId"] = threadId }, 30000, cancellationToken).ConfigureAwait(false);

    public async Task StepOutAsync(int threadId, CancellationToken cancellationToken = default)
        => await RequestAsync("stepOut", new JsonObject { ["threadId"] = threadId }, 30000, cancellationToken).ConfigureAwait(false);

    public async Task PauseAsync(int threadId, CancellationToken cancellationToken = default)
        => await RequestAsync("pause", new JsonObject { ["threadId"] = threadId }, 30000, cancellationToken).ConfigureAwait(false);

    private async Task<JsonObject?> RequestAsync(
        string command, JsonObject? arguments, int timeoutMs, CancellationToken cancellationToken)
    {
        var sequence = Interlocked.Increment(ref _nextSequence);
        var answer = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[sequence] = answer;
        var message = new JsonObject
        {
            ["seq"] = sequence,
            ["type"] = "request",
            ["command"] = command,
        };
        if (arguments != null) message["arguments"] = arguments;
        try
        {
            await SendAsync(message, cancellationToken).ConfigureAwait(false);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(timeoutMs);
            var response = await answer.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            if (Bool(response["success"]) != true)
                throw new DebugRequestException($"DAP \"{command}\" failed: {Str(response["message"]) ?? response.ToJsonString()}");
            return response["body"] as JsonObject;
        }
        catch (OperationCanceledException)
        {
            _pending.TryRemove(sequence, out _);
            throw;
        }
        finally
        {
            _pending.TryRemove(sequence, out _);
        }
    }

    private async Task SendAsync(JsonObject message, CancellationToken cancellationToken)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(DebugSession));
        var body = Encoding.UTF8.GetBytes(message.ToJsonString());
        var header = Encoding.ASCII.GetBytes("Content-Length: " + body.Length + "\r\n\r\n");
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _toAdapter.WriteAsync(header, cancellationToken).ConfigureAwait(false);
            await _toAdapter.WriteAsync(body, cancellationToken).ConfigureAwait(false);
            await _toAdapter.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task ReadLoopAsync()
    {
        string lost = "";
        try
        {
            while (!_reading.IsCancellationRequested)
            {
                var bytes = await ReadMessageAsync(_reading.Token).ConfigureAwait(false);
                if (bytes == null) break;
                if (JsonNode.Parse(bytes) is not JsonObject message) continue;
                var type = Str(message["type"]);
                if (type == "response")
                {
                    var requestSeq = Int(message["request_seq"]) ?? -1;
                    if (_pending.TryRemove(requestSeq, out var pending)) pending.TrySetResult(message);
                }
                else if (type == "event")
                {
                    DispatchEvent(Str(message["event"]) ?? "", message["body"] as JsonObject);
                }
                else if (type == "request")
                {
                    _ = Task.Run(() => AnswerAdapterRequestAsync(message));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or JsonException)
        {
            lost = ex.Message;
        }
        finally
        {
            if (!_shuttingDown && !_disposed)
            {
                foreach (var pending in _pending.Values)
                    pending.TrySetException(new DebugRequestException("The debug adapter exited."));
                _pending.Clear();
                ConnectionLost?.Invoke(this, lost.Length == 0 ? "debug adapter closed the connection" : lost);
            }
        }
    }

    private void DispatchEvent(string name, JsonObject? body)
    {
        switch (name)
        {
            case "initialized":
                _initialized.TrySetResult();
                break;
            case "stopped":
                Stopped?.Invoke(new DebugStoppedInfo
                {
                    Reason = Str(body?["reason"]) ?? "",
                    ThreadId = Int(body?["threadId"]) ?? 0,
                    Description = Str(body?["description"]),
                });
                break;
            case "output":
                Output?.Invoke(new DebugOutputEvent
                {
                    Category = Str(body?["category"]) ?? "console",
                    Text = Str(body?["output"]) ?? "",
                });
                break;
            case "breakpoint":
                if (body?["breakpoint"] is JsonObject breakpoint)
                {
                    BreakpointChanged?.Invoke(new DebugBreakpoint
                    {
                        FilePath = Str(breakpoint["source"]?["path"]) ?? "",
                        Line = Int(breakpoint["line"]) ?? 0,
                        Verified = Bool(breakpoint["verified"]) ?? false,
                        Message = Str(breakpoint["message"]) ?? "",
                        Id = Int(breakpoint["id"]) ?? 0,
                    });
                }
                break;
            case "exited":
                Exited?.Invoke(Int(body?["exitCode"]) ?? -1);
                break;
            case "terminated":
                Terminated?.Invoke();
                break;
        }
    }

    private async Task AnswerAdapterRequestAsync(JsonObject request)
    {
        var response = new JsonObject
        {
            ["seq"] = Interlocked.Increment(ref _nextSequence),
            ["type"] = "response",
            ["request_seq"] = request["seq"]?.DeepClone(),
            ["success"] = true,
            ["command"] = request["command"]?.DeepClone(),
            ["body"] = new JsonObject(),
        };
        try
        {
            await SendAsync(response, _reading.Token).ConfigureAwait(false);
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
            var read = await _fromAdapter.ReadAsync(one, token).ConfigureAwait(false);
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
        await _fromAdapter.ReadExactlyAsync(body, token).ConfigureAwait(false);
        return body;
    }

    public async Task DisconnectAsync()
    {
        if (_disposed || _shuttingDown) return;
        _shuttingDown = true;
        try
        {
            if (!_process.HasExited)
            {
                try
                {
                    await RequestAsync("disconnect", new JsonObject
                    {
                        ["restart"] = false,
                        ["terminateDebuggee"] = true,
                    }, 5000, CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                }
                try { await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
                if (!_process.HasExited)
                {
                    try { _process.Kill(entireProcessTree: true); } catch { }
                }
            }
        }
        finally
        {
            _reading.Cancel();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        try
        {
            if (!_shuttingDown && !_process.HasExited) await DisconnectAsync().ConfigureAwait(false);
            else if (!_process.HasExited)
            {
                try { _process.Kill(entireProcessTree: true); } catch { }
            }
        }
        finally
        {
            _disposed = true;
            _reading.Cancel();
            try { _toAdapter.Dispose(); } catch { }
            try { _fromAdapter.Dispose(); } catch { }
            try { await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); } catch { }
            _process.Dispose();
        }
    }

    private static JsonArray StringArray(IEnumerable<string> values)
    {
        var array = new JsonArray();
        foreach (var value in values) array.Add((JsonNode?)JsonValue.Create(value));
        return array;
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

    private static bool? Bool(JsonNode? node)
    {
        if (node is JsonValue value && value.TryGetValue<bool>(out var boolean)) return boolean;
        return null;
    }
}
