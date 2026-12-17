using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace Forge.Tests;

/// <summary>Small DAP client used by the Forge M0 netcoredbg probes. Not the Forge product client.</summary>
internal sealed class DapProbeClient : IAsyncDisposable
{
    private readonly Process _process;
    private readonly Stream _toAdapter;
    private readonly Stream _fromAdapter;
    private readonly CancellationTokenSource _reading = new();
    private readonly Task _reader;
    private readonly Task _stderrReader;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _pending = new();
    private readonly Channel<JsonObject> _events = Channel.CreateUnbounded<JsonObject>();
    private readonly List<JsonObject> _allEvents = new();
    private readonly object _eventGate = new();
    private readonly StringBuilder _stderr = new();
    private int _nextSequence;

    private DapProbeClient(Process process)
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

    public static async Task<DapProbeClient> StartAsync(string netcoredbgPath)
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
        return new DapProbeClient(process);
    }

    public string Stderr
    {
        get { lock (_stderr) return _stderr.ToString(); }
    }

    public async Task<JsonObject> InitializeAsync()
    {
        var body = await RequestAsync("initialize", new
        {
            adapterID = "coreclr",
            linesStartAt1 = true,
            columnsStartAt1 = true,
            pathFormat = "path",
            clientID = "forge-m0-probe",
            supportsRunInTerminalRequest = false,
        });
        return body ?? new JsonObject();
    }

    public async Task<JsonObject?> RequestAsync(string command, object? arguments, int timeoutMs = 30000)
    {
        var sequence = Interlocked.Increment(ref _nextSequence);
        var answer = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[sequence] = answer;
        await SendAsync(new JsonObject
        {
            ["seq"] = sequence,
            ["type"] = "request",
            ["command"] = command,
            ["arguments"] = arguments == null ? null : JsonSerializer.SerializeToNode(arguments),
        });
        using var timeout = new CancellationTokenSource(timeoutMs);
        var finished = await Task.WhenAny(answer.Task, Task.Delay(Timeout.Infinite, timeout.Token));
        if (finished != answer.Task)
            throw new TimeoutException($"The debug adapter did not answer \"{command}\" in {timeoutMs} ms. {State()}");
        var response = await answer.Task;
        if (response["success"]?.GetValue<bool>() != true)
            throw new InvalidOperationException($"DAP \"{command}\" failed: {response.ToJsonString()}");
        return response["body"] as JsonObject;
    }

    public async Task<JsonObject> WaitForEventAsync(string name, Func<JsonObject, bool>? predicate = null, int timeoutMs = 30000)
    {
        using var timeout = new CancellationTokenSource(timeoutMs);
        while (await _events.Reader.WaitToReadAsync(timeout.Token))
        {
            while (_events.Reader.TryRead(out var message))
            {
                if (message["event"]?.GetValue<string>() != name) continue;
                if (predicate == null || predicate(message)) return message;
            }
        }
        throw new TimeoutException($"No matching DAP event \"{name}\" in {timeoutMs} ms. {State()}");
    }

    public IReadOnlyList<JsonObject> Events
    {
        get
        {
            lock (_eventGate) return _allEvents.ToArray();
        }
    }

    public string State()
    {
        lock (_eventGate)
        {
            return $"events={string.Join(',', _allEvents.Select(e => e["event"]?.GetValue<string>()).Where(s => s != null).Distinct())}; " +
                   $"stderr=\"{Stderr[..Math.Min(Stderr.Length, 1200)]}\"";
        }
    }

    private async Task SendAsync(JsonObject message)
    {
        var body = Encoding.UTF8.GetBytes(message.ToJsonString());
        await _toAdapter.WriteAsync(Encoding.ASCII.GetBytes("Content-Length: " + body.Length + "\r\n\r\n"));
        await _toAdapter.WriteAsync(body);
        await _toAdapter.FlushAsync();
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (!_reading.IsCancellationRequested)
            {
                var bytes = await ReadMessageAsync(_reading.Token);
                if (bytes == null) break;
                if (JsonNode.Parse(bytes) is not JsonObject message) continue;
                var type = message["type"]?.GetValue<string>();
                if (type == "response")
                {
                    var sequence = message["request_seq"]!.GetValue<int>();
                    if (_pending.TryRemove(sequence, out var answer)) answer.TrySetResult(message);
                }
                else if (type == "event")
                {
                    lock (_eventGate) _allEvents.Add(message);
                    _events.Writer.TryWrite(message);
                }
                else if (type == "request")
                {
                    _ = Task.Run(() => AnswerAdapterRequestAsync(message));
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            lock (_stderr) _stderr.Append("\nDapProbeClient reader error: ").Append(ex);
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
        };
        try
        {
            await SendAsync(response);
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
            var read = await _fromAdapter.ReadAsync(one, token);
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
        await _fromAdapter.ReadExactlyAsync(body, token);
        return body;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
            }
        }
        catch
        {
        }
        finally
        {
            _reading.Cancel();
            try { _toAdapter.Dispose(); } catch { }
            try { _fromAdapter.Dispose(); } catch { }
            try { _process.Dispose(); } catch { }
        }
    }
}
