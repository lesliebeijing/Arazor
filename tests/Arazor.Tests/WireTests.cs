using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.Json;
using JsonConvert = Newtonsoft.Json.JsonConvert;
using System.Threading;
using System.Threading.Tasks;
using Arazor.LanguageServer;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// The server as an editor sees it, over the pipes an extension host gives it: the protocol from initialize
/// to exit, the framing included.
/// </summary>
public sealed class WireTests
{
    /// <summary>An editor, as far as the protocol goes: it talks, it listens, it answers what the server asks.</summary>
    private sealed class Editor : IDisposable
    {
        private readonly AnonymousPipeServerStream _serverInput;
        private readonly AnonymousPipeServerStream _serverOutput;
        private Stream _toServer; // the editor's end of the pipe to the server; a Racing one where Start was asked for that
        private readonly Stream _fromServer;
        private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _answers = new();
        private readonly BlockingCollection<(string Method, JsonElement Params)> _incoming = new();
        private readonly StringWriter _log = new();
        private readonly ConcurrentQueue<string> _seen = new();
        private int _nextId;
        private Racing? _racing;
        private Task<int>? _exited;

        private Editor(AnonymousPipeServerStream serverInput, AnonymousPipeServerStream serverOutput, Stream toServer, Stream fromServer)
        {
            _serverInput = serverInput;
            _serverOutput = serverOutput;
            _toServer = toServer;
            _fromServer = fromServer;
        }

        public static Editor Start(bool racing = false)
        {
            // Two pipes, one each way, and real ones (in the kernel, as between an extension host and the
            // server process). A stream in memory would do if its data were not already waiting: a read that
            // comes back at once makes the server's pipe reader keep on reading instead of handing over what it
            // has, so a message already written is never answered.
            var input = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.None);
            var output = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.None);
            var pipe = new AnonymousPipeClientStream(PipeDirection.Out, input.ClientSafePipeHandle);
            var editor = new Editor(input, output, pipe, new AnonymousPipeClientStream(PipeDirection.In, output.ClientSafePipeHandle));
            if (racing) editor._toServer = editor._racing = new Racing(pipe);
            editor._exited = CommandLine.ServeAsync(null, editor._log, input, output);
            _ = Task.Run(editor.Listen);
            return editor;
        }

        /// <summary>How many times two writers were inside the pipe to the server at once, where <see cref="Racing"/> stands in for it; 0 otherwise.</summary>
        public int Met => _racing?.Met ?? 0;

        public Task<int> Exited => _exited!;

        public string Log => _log.ToString();

        public string[] Seen => _seen.ToArray();

        public async Task<JsonElement> RequestAsync(string method, object? parameters)
        {
            var response = await RequestRawAsync(method, parameters);
            if (response.ValueKind == JsonValueKind.Object && response.TryGetProperty("error", out var error))
                Assert.Fail(method + " failed: " + error.GetRawText());
            return response.GetProperty("result");
        }

        /// <summary>The whole response, an error included.</summary>
        public async Task<JsonElement> RequestRawAsync(string method, object? parameters)
        {
            var id = Interlocked.Increment(ref _nextId);
            var answer = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
            _answers[id] = answer;
            Send(method, parameters, id);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            // The answer, or the server giving up trying: the second is said at once, with the reason.
            var finished = await Task.WhenAny(answer.Task, _exited!, Task.Delay(TimeSpan.FromSeconds(30), timeout.Token)).ConfigureAwait(false);
            if (finished != answer.Task)
            {
                throw new TimeoutException("The server did not answer \"" + method + "\" in 30 seconds. " + State());
            }
            return await answer.Task.ConfigureAwait(false);
        }

        /// <summary>Why the editor is still waiting: what the server said in its log, and whether it is still there.</summary>
        public string State()
        {
            var state = new StringBuilder("Server log: ");
            lock (_log) state.Append(_log.ToString() is { Length: 0 } ? "(nothing)" : _log.ToString());
            if (_exited!.IsCompleted)
            {
                state.Append(" The server has exited: ").Append(_exited.Status);
                if (_exited.IsFaulted) state.Append(". The exceptions, oldest cause last: ").Append(string.Join(string.Empty, Flatten(_exited.Exception!)));
            }
            return state.ToString();

            // Every exception in the tree; of each message only the lines that say what went wrong.
            static IEnumerable<string> Flatten(Exception exception)
            {
                yield return " [" + exception.GetType().Name + "] ";
                foreach (var line in exception.Message.Split('\n').Select(line => line.Trim())
                             .Where(line => line.StartsWith("Unable", StringComparison.Ordinal) || line.Contains("dependency", StringComparison.OrdinalIgnoreCase) ||
                                            line.Contains("condition", StringComparison.OrdinalIgnoreCase) || line.Contains("not registered", StringComparison.OrdinalIgnoreCase)))
                {
                    yield return line + " / ";
                }
                if (exception is AggregateException aggregate)
                {
                    foreach (var inner in aggregate.InnerExceptions)
                    {
                        yield return " <- ";
                        foreach (var part in Flatten(inner)) yield return part;
                    }
                }
                else if (exception.InnerException is { } inner)
                {
                    yield return " <- ";
                    foreach (var part in Flatten(inner)) yield return part;
                }
            }
        }

        public void Notify(string method, object? parameters) => Send(method, parameters, null);

        /// <summary>
        /// Waits for the next message of a kind (others are kept for later): a notification the server sent, or
        /// a request it asked (which was answered the moment it arrived). Only one that <paramref name="matching"/>
        /// accepts counts.
        /// </summary>
        public async Task<JsonElement> NextAsync(string method, Func<JsonElement, bool>? matching = null)
        {
            var later = new List<(string Method, JsonElement Params)>();
            try
            {
                while (true)
                {
                    (string Seen, JsonElement Params) next;
                    using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
                    {
                        timeout.CancelAfter(TimeSpan.FromSeconds(30));
                        try
                        {
                            next = await Task.Run(() => _incoming.Take(timeout.Token), timeout.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
                        {
                            throw new TimeoutException("No \"" + method + "\" (that matches) came from the server in 30 seconds. What came: " +
                                                        string.Join(", ", _seen) + ". " + State());
                        }
                    }
                    if (next.Seen == method && (matching == null || matching(next.Params))) return next.Params;
                    later.Add(next);
                }
            }
            finally
            {
                foreach (var kept in later) _incoming.Add(kept);
            }
        }

        private void Send(string method, object? parameters, int? id)
        {
            // A notification has no id at all: with "id": null it would be a request, and be answered.
            var message = new Dictionary<string, object?> { ["jsonrpc"] = "2.0", ["method"] = method };
            if (id is { } number) message["id"] = number;
            if (parameters != null) message["params"] = parameters;
            var body = JsonSerializer.SerializeToUtf8Bytes(message);
            Write(body);
        }

        // A message whole, and one writer at a time. The editor writes from two sides — the test, and the listener
        // answering what the server asks — and two messages written half and half at the same moment reach the
        // server interleaved, which is nothing it can frame. It was two writes, a header and then a body, without
        // a lock: on a runner slower than the one the tests were written on, the server's asking for its file
        // watchers right after it answered "initialize" met the test's "initialized", and the server went down.
        public void Write(byte[] body)
        {
            var head = Encoding.ASCII.GetBytes("Content-Length: " + body.Length + "\r\n\r\n");
            var whole = new byte[head.Length + body.Length];
            head.CopyTo(whole, 0);
            body.CopyTo(whole, head.Length);
            _racing?.Begun();
            try
            {
                lock (_toServer) _toServer.Write(whole, 0, whole.Length);
            }
            finally
            {
                _racing?.Done();
            }
        }

        /// <summary>All that comes from the server within a time. For saying that nothing did.</summary>
        public async Task<JsonElement[]> WithinAsync(TimeSpan wait)
        {
            await Task.Delay(wait, TestContext.Current.CancellationToken).ConfigureAwait(false);
            var came = new List<JsonElement>();
            while (_incoming.TryTake(out var message)) came.Add(message.Params);
            return came.ToArray();
        }

        private async Task Listen()
        {
            try
            {
                while (true)
                {
                    var length = 0;
                    string? line;
                    while ((line = await LineAsync().ConfigureAwait(false)) is { Length: > 0 })
                    {
                        if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(line["Content-Length:".Length..].Trim(), System.Globalization.CultureInfo.InvariantCulture);
                    }
                    var body = new byte[length];
                    for (var read = 0; read < length;)
                    {
                        var got = await _fromServer.ReadAsync(body, read, length - read, CancellationToken.None).ConfigureAwait(false);
                        if (got == 0) return;
                        read += got;
                    }
                    using var message = JsonDocument.Parse(body);
                    var root = message.RootElement;
                    if (root.TryGetProperty("method", out var called))
                    {
                        var name = called.GetString() ?? string.Empty;
                        var parameters = root.TryGetProperty("params", out var raw) ? raw.Clone() : default;
                        if (root.TryGetProperty("id", out var requestId)) Answer(requestId, name);
                        _seen.Enqueue(name);
                        _incoming.Add((name, parameters));
                    }
                    else if (root.TryGetProperty("id", out var answered) && answered.ValueKind == JsonValueKind.Number && _answers.TryRemove(answered.GetInt32(), out var answer))
                    {
                        answer.TrySetResult(root.Clone());
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or JsonException or InvalidOperationException or ObjectDisposedException)
            {
                // The server is gone; a test that still waited for something will say so by timing out.
            }
        }

        private async Task<string?> LineAsync()
        {
            var line = new StringBuilder();
            var one = new byte[1];
            while (true)
            {
                if (await _fromServer.ReadAsync(one, 0, 1, CancellationToken.None).ConfigureAwait(false) == 0) return null;
                if (one[0] == '\n') return line.ToString().TrimEnd('\r');
                line.Append((char)one[0]);
            }
        }

        /// <summary>What the editor answers to a request of the server, by method, as JSON. A method that is not here gets nothing.</summary>
        public Dictionary<string, string> Answers { get; } = new(StringComparer.Ordinal);

        /// <summary>What an editor answers when the server asks: nothing, in the shape each question expects.</summary>
        private void Answer(JsonElement id, string method)
        {
            var result = Answers.TryGetValue(method, out var set) ? set : method == "workspace/configuration" ? "[null]" : "null";
            var body = JsonSerializer.SerializeToUtf8Bytes(new { jsonrpc = "2.0", id, result = JsonSerializer.Deserialize<JsonElement>(result) });
            Write(body);
        }

        /// <summary>
        /// The editor's end of the pipe to the server, made to bring two writers together: the first one inside is
        /// held while no other writer is waiting, for a moment. What one side writes in several goes comes out then
        /// with a part of the other's message between its parts — the way it once did on a runner slower than the
        /// one the tests were written on — unless a writer is kept waiting outside the pipe, one at a time.
        /// <see cref="Met"/> says how many times two writers were inside at once.
        /// </summary>
        private sealed class Racing(Stream inner) : Stream
        {
            private int _inside;
            private int _waiting; // the writers that have begun a message and not finished it

            public int Met { get; private set; }

            /// <summary>A writer has begun a message.</summary>
            public void Begun() => Interlocked.Increment(ref _waiting);

            /// <summary>A writer has written its message.</summary>
            public void Done() => Interlocked.Decrement(ref _waiting);

            public override void Write(byte[] buffer, int offset, int count)
            {
                if (Interlocked.Increment(ref _inside) > 1) Met++;
                else
                {
                    for (var waited = 0; waited < 200 && Volatile.Read(ref _waiting) < 2; waited++) Thread.Sleep(1);
                }
                try
                {
                    inner.Write(buffer, offset, count);
                }
                finally
                {
                    Interlocked.Decrement(ref _inside);
                }
            }

            public override bool CanRead => inner.CanRead;
            public override bool CanSeek => inner.CanSeek;
            public override bool CanWrite => inner.CanWrite;
            public override long Length => inner.Length;
            public override long Position { get => inner.Position; set => inner.Position = value; }
            public override void Flush() => inner.Flush();
            public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
            public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
            public override void SetLength(long value) => inner.SetLength(value);
            protected override void Dispose(bool disposing)
            {
                if (disposing) inner.Dispose();
                base.Dispose(disposing);
            }
        }

        /// <summary>Closing the editor's ends of the pipes: for the server, that is the editor going away.</summary>
        public void Dispose()
        {
            _toServer.Dispose();
            _fromServer.Dispose();
            _serverInput.Dispose();
            _serverOutput.Dispose();
        }
    }

    private const string Broken = "<StackPanel>\n    <TextBlock Text=\"x\"\n</StackPanel>\n";

    private static string LooseFile => Path.Combine(Path.GetTempPath(), "arazor-wire-" + Guid.NewGuid().ToString("N"), "Loose.arazor");

    private static object Document(string path) => new { uri = new Uri(path).AbsoluteUri };

    /// <summary>What an editor that can be asked about its settings says it can do.</summary>
    private static object Capabilities => JsonSerializer.Deserialize<JsonElement>("""{"textDocument":{"publishDiagnostics":{"versionSupport":true}},"workspace":{"configuration":true,"didChangeConfiguration":true}}""");

    private static object Open(string path) => new { textDocument = new { uri = new Uri(path).AbsoluteUri, languageId = "arazor", version = 1, text = Broken } };

    private static bool HasDiagnostics(JsonElement published) => published.GetProperty("diagnostics").GetArrayLength() > 0;

    private static object Settings(bool diagnostics) => new { arazor = new { diagnostics } };

    [Fact]
    public async Task The_server_speaks_the_protocol_from_initialize_to_exit()
    {
        using var editor = Editor.Start();

        var initialized = await editor.RequestAsync("initialize", new
        {
            processId = Environment.ProcessId,
            rootUri = (string?)null,
            capabilities = new
            {
                window = new { workDoneProgress = true },
                textDocument = new { publishDiagnostics = new { versionSupport = true } },
                workspace = new { configuration = true, didChangeWatchedFiles = new { dynamicRegistration = true } },
            },
        });

        Assert.Equal("arazor-language-server", initialized.GetProperty("serverInfo").GetProperty("name").GetString());
        var capabilities = initialized.GetProperty("capabilities");
        // Incremental sync (2), a hover provider, where a name is declared, and completion: said to be asked for after
        // these characters, with something left that the editor may ask for again.
        Assert.Equal(2, capabilities.GetProperty("textDocumentSync").GetProperty("change").GetInt32());
        Assert.Contains(capabilities.GetProperty("hoverProvider").ValueKind, new[] { JsonValueKind.True, JsonValueKind.Object });
        Assert.Contains(capabilities.GetProperty("definitionProvider").ValueKind, new[] { JsonValueKind.True, JsonValueKind.Object });
        var completion = capabilities.GetProperty("completionProvider");
        Assert.Equal(ArazorSession.CompletionTriggers, completion.GetProperty("triggerCharacters").EnumerateArray().Select(item => item.GetString()));
        Assert.True(completion.GetProperty("resolveProvider").GetBoolean());
        // Where else a name is written, what is to be typed over (asked before a name is typed), and the marks of one file.
        Assert.Contains(capabilities.GetProperty("referencesProvider").ValueKind, new[] { JsonValueKind.True, JsonValueKind.Object });
        Assert.True(capabilities.GetProperty("renameProvider").GetProperty("prepareProvider").GetBoolean());
        Assert.Contains(capabilities.GetProperty("documentHighlightProvider").ValueKind, new[] { JsonValueKind.True, JsonValueKind.Object });
        // The editor asks before it renames .arazor files: a component is named as its file is. For those only.
        var willRename = capabilities.GetProperty("workspace").GetProperty("fileOperations").GetProperty("willRename");
        Assert.Equal("**/*.arazor", Assert.Single(willRename.GetProperty("filters").EnumerateArray()).GetProperty("pattern").GetProperty("glob").GetString());
        // What takes a squiggle away, and formatting: the whole document or a range of it, for .arazor documents.
        Assert.Equal("quickfix", Assert.Single(capabilities.GetProperty("codeActionProvider").GetProperty("codeActionKinds").EnumerateArray()).GetString());
        Assert.Contains(capabilities.GetProperty("documentFormattingProvider").ValueKind, new[] { JsonValueKind.True, JsonValueKind.Object });
        Assert.Contains(capabilities.GetProperty("documentRangeFormattingProvider").ValueKind, new[] { JsonValueKind.True, JsonValueKind.Object });

        editor.Notify("initialized", new { });

        var path = LooseFile;
        editor.Notify("textDocument/didOpen", Open(path));
        var published = await editor.NextAsync("textDocument/publishDiagnostics");
        Assert.Equal(new Uri(path).AbsoluteUri, published.GetProperty("uri").GetString());
        Assert.Equal(1, published.GetProperty("version").GetInt32());
        var diagnostic = Assert.Single(published.GetProperty("diagnostics").EnumerateArray());
        Assert.Equal("ARZ0001", diagnostic.GetProperty("code").GetString());
        Assert.Equal("Arazor", diagnostic.GetProperty("source").GetString());
        // The element that never closes, from its < to the end of its name.
        var range = diagnostic.GetProperty("range");
        Assert.Equal((1, 4, 1, 14), (range.GetProperty("start").GetProperty("line").GetInt32(), range.GetProperty("start").GetProperty("character").GetInt32(),
            range.GetProperty("end").GetProperty("line").GetInt32(), range.GetProperty("end").GetProperty("character").GetInt32()));

        // No project around this file, so no types: nothing to hover, and an honest null.
        var hover = await editor.RequestAsync("textDocument/hover", new { textDocument = Document(path), position = new { line = 0, character = 3 } });
        Assert.Equal(JsonValueKind.Null, hover.ValueKind);
        // Nor anywhere to go to.
        var definition = await editor.RequestAsync("textDocument/definition", new { textDocument = Document(path), position = new { line = 0, character = 3 } });
        Assert.Equal(JsonValueKind.Null, definition.ValueKind);

        // Completion is answered where a directive is being written, types or no types: each one whole, with
        // the place its text goes.
        editor.Notify("textDocument/didChange", new
        {
            textDocument = new { uri = new Uri(path).AbsoluteUri, version = 2 },
            contentChanges = new[] { new { text = "<StackPanel>\n    <TextBlock @\n</StackPanel>\n" } },
        });
        // The change is looked at first: what is wrong with it is published before anything is asked about it.
        var changed = await editor.NextAsync("textDocument/publishDiagnostics", published => published.GetProperty("version").GetInt32() == 2);
        Assert.Equal(new Uri(path).AbsoluteUri, changed.GetProperty("uri").GetString());
        var items = await editor.RequestAsync("textDocument/completion", new { textDocument = Document(path), position = new { line = 1, character = 16 } });
        var offered = items.EnumerateArray().ToArray();
        Assert.Equal(new[] { "@autofocus", "@content", "@ref", "@slot" }, offered.Select(item => item.GetProperty("label").GetString()));
        var directive = offered[1];
        Assert.Equal(14, directive.GetProperty("kind").GetInt32());
        Assert.Equal("markdown", directive.GetProperty("documentation").GetProperty("kind").GetString());
        Assert.Contains("@content", directive.GetProperty("documentation").GetProperty("value").GetString(), StringComparison.Ordinal);
        Assert.Equal(2, directive.GetProperty("insertTextFormat").GetInt32());
        var edit = directive.GetProperty("textEdit");
        Assert.Equal("@content=\"$1\"$0", edit.GetProperty("newText").GetString());
        // In place of the "@" typed so far, from it up to the cursor.
        Assert.Equal((1, 15, 1, 16), At(edit.GetProperty("range")));
        // The directive takes a value from a list: once it is written, the editor is to run this, which asks for the list.
        var command = directive.GetProperty("command");
        Assert.Equal(ArazorSession.SuggestValueCommand, command.GetProperty("command").GetString());
        // A flag takes no value: there is nothing to ask for once it is written.
        Assert.False(offered[0].TryGetProperty("command", out _));

        // Asked about an item of the markup's again, the editor gets the same item: it came whole.
        var resolved = await editor.RequestAsync("completionItem/resolve", directive);
        Assert.Equal("@content", resolved.GetProperty("label").GetString());

        // No project around this file: nowhere else a name is written, nothing to type over, no marks in the file, and
        // nothing a rename of its name comes to. Honest nulls, one and all.
        var on = new { textDocument = Document(path), position = new { line = 1, character = 6 } };
        Assert.Equal(JsonValueKind.Null, (await editor.RequestAsync("textDocument/references", new { on.textDocument, on.position, context = new { includeDeclaration = true } })).ValueKind);
        Assert.Equal(JsonValueKind.Null, (await editor.RequestAsync("textDocument/prepareRename", on)).ValueKind);
        Assert.Equal(JsonValueKind.Null, (await editor.RequestAsync("textDocument/rename", new { on.textDocument, on.position, newName = "Tally" })).ValueKind);
        Assert.Equal(JsonValueKind.Null, (await editor.RequestAsync("textDocument/documentHighlight", on)).ValueKind);
        Assert.Equal(JsonValueKind.Null, (await editor.RequestAsync("workspace/willRenameFiles", new { files = new[] { new { oldUri = new Uri(path).AbsoluteUri, newUri = new Uri(Path.ChangeExtension(path, ".other.arazor")).AbsoluteUri } } })).ValueKind);
        // A document the server never said it provides has no text.
        Assert.Equal(JsonValueKind.Null, (await editor.RequestAsync("arazor/metadata", new { uri = "arazor-metadata://nowhere/Nowhere.cs" })).GetProperty("text").ValueKind);

        // A request for something the server does not do is an error, not silence.
        var unsupported = await editor.RequestRawAsync("textDocument/typeDefinition", new { textDocument = Document(path), position = new { line = 0, character = 3 } });
        Assert.Equal(-32601, unsupported.GetProperty("error").GetProperty("code").GetInt32());

        static (int, int, int, int) At(JsonElement range) => (range.GetProperty("start").GetProperty("line").GetInt32(), range.GetProperty("start").GetProperty("character").GetInt32(),
            range.GetProperty("end").GetProperty("line").GetInt32(), range.GetProperty("end").GetProperty("character").GetInt32());

        await editor.RequestAsync("shutdown", new { });
        editor.Notify("exit", null);
        Assert.Equal(0, await editor.Exited.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task What_takes_a_squiggle_away_and_formatting_are_answered_as_the_protocol_says_them()
    {
        using var editor = Editor.Start();
        await editor.RequestAsync("initialize", new { processId = Environment.ProcessId, rootUri = (string?)null, capabilities = Capabilities });
        editor.Notify("initialized", new { });

        // A file with a comment of C# in its markup, a closing tag that does not match, and markup that lies anywhere.
        const string page = "<StackPanel>\n// a note\n  <TextBlock Text=\"x\"></TextBox>\n   </StackPanel>\n";
        var path = LooseFile;
        editor.Notify("textDocument/didOpen", new { textDocument = new { uri = new Uri(path).AbsoluteUri, languageId = "arazor", version = 1, text = page } });
        var published = await editor.NextAsync("textDocument/publishDiagnostics");
        var said = published.GetProperty("diagnostics").EnumerateArray().ToArray();
        Assert.Equal(["ARZ0014", "ARZ0003"], said.Select(diagnostic => diagnostic.GetProperty("code").GetString()));

        // Asked about the whole file: one action per fix, each with the diagnostic it takes away and the edit it makes.
        var on = new { textDocument = Document(path), range = new { start = new { line = 0, character = 0 }, end = new { line = 4, character = 0 } } };
        var actions = (await editor.RequestAsync("textDocument/codeAction", on)).EnumerateArray().ToArray();
        Assert.Equal(["改成 Razor 注释 @* … *@", "改成 </TextBlock>"], actions.Select(action => action.GetProperty("title").GetString()));
        Assert.All(actions, action => Assert.Equal("quickfix", action.GetProperty("kind").GetString()));
        var comment = actions[0];
        var diagnostic = Assert.Single(comment.GetProperty("diagnostics").EnumerateArray());
        Assert.Equal("ARZ0014", diagnostic.GetProperty("code").GetString());
        Assert.Equal(2, diagnostic.GetProperty("severity").GetInt32()); // a warning
        Assert.Equal((1, 0, 1, 9), At(diagnostic.GetProperty("range")));
        var edit = Assert.Single(Assert.Single(comment.GetProperty("edit").GetProperty("documentChanges").EnumerateArray()).GetProperty("edits").EnumerateArray());
        Assert.Equal("@* a note *@", edit.GetProperty("newText").GetString());
        Assert.Equal((1, 0, 1, 9), At(edit.GetProperty("range")));
        // A version the editor gave the document travels with the change, so that an old text is not edited.
        Assert.Equal(1, Assert.Single(comment.GetProperty("edit").GetProperty("documentChanges").EnumerateArray()).GetProperty("textDocument").GetProperty("version").GetInt32());
        var tag = Assert.Single(Assert.Single(actions[1].GetProperty("edit").GetProperty("documentChanges").EnumerateArray()).GetProperty("edits").EnumerateArray());
        Assert.Equal("TextBlock", tag.GetProperty("newText").GetString());
        Assert.Equal((2, 24, 2, 31), At(tag.GetProperty("range")));

        // Asked about a range where nothing is said: an honest null. Asked about a document that is not open: the same.
        Assert.Equal(JsonValueKind.Null, (await editor.RequestAsync("textDocument/codeAction", new { on.textDocument, range = new { start = new { line = 3, character = 0 }, end = new { line = 3, character = 4 } } })).ValueKind);
        Assert.Equal(JsonValueKind.Null, (await editor.RequestAsync("textDocument/codeAction", new { textDocument = Document(path + ".other"), range = on.range })).ValueKind);

        // Formatting: the lines that are not as they should be, each with the indentation that replaces its own.
        var options = new { tabSize = 4, insertSpaces = true };
        var edits = (await editor.RequestAsync("textDocument/formatting", new { textDocument = Document(path), options, workDoneToken = (int?)null })).EnumerateArray().ToArray();
        Assert.Equal(["    <TextBlock Text=\"x\"></TextBox>", "</StackPanel>"], edits.Select(change => change.GetProperty("newText").GetString()));
        var lines = page.Split('\n');
        Assert.Equal([(2, 0, 2, lines[2].Length), (3, 0, 3, lines[3].Length)], edits.Select(change => At(change.GetProperty("range"))));
        // The same for a range of it, the lines it touches only.
        var within = (await editor.RequestAsync("textDocument/rangeFormatting", new { textDocument = Document(path), range = new { start = new { line = 3, character = 0 }, end = new { line = 3, character = lines[3].Length } }, options })).EnumerateArray().ToArray();
        Assert.Equal("</StackPanel>", Assert.Single(within).GetProperty("newText").GetString());
        // A document as it should be: nothing to change is null, as the protocol says.
        editor.Notify("textDocument/didChange", new { textDocument = new { uri = new Uri(path).AbsoluteUri, version = 2 }, contentChanges = new[] { new { text = "<StackPanel>\n    @* a note *@\n    <TextBlock Text=\"x\"></TextBlock>\n</StackPanel>\n" } } });
        await editor.NextAsync("textDocument/publishDiagnostics", later => later.GetProperty("version").GetInt32() == 2);
        Assert.Equal(JsonValueKind.Null, (await editor.RequestAsync("textDocument/formatting", new { textDocument = Document(path), options })).ValueKind);
        Assert.Equal(JsonValueKind.Null, (await editor.RequestAsync("textDocument/formatting", new { textDocument = Document(path + ".other"), options })).ValueKind);

        await editor.RequestAsync("shutdown", new { });
        editor.Notify("exit", null);
        Assert.Equal(0, await editor.Exited.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        static (int, int, int, int) At(JsonElement range) => (range.GetProperty("start").GetProperty("line").GetInt32(), range.GetProperty("start").GetProperty("character").GetInt32(),
            range.GetProperty("end").GetProperty("line").GetInt32(), range.GetProperty("end").GetProperty("character").GetInt32());
    }

    [Fact]
    public async Task Settings_are_followed_however_they_arrive()
    {
        using var editor = Editor.Start();

        // 1. Carried at start: diagnostics are off, so nothing is shown for a broken file.
        await editor.RequestAsync("initialize", new { processId = Environment.ProcessId, rootUri = (string?)null, capabilities = Capabilities, initializationOptions = Settings(false) });
        editor.Notify("initialized", new { });
        var path = LooseFile;
        editor.Notify("textDocument/didOpen", Open(path));
        Assert.Empty(await editor.WithinAsync(TimeSpan.FromMilliseconds(600)));

        // 2. The editor says its settings changed and carries nothing (the reference client does): it is asked.
        editor.Answers["workspace/configuration"] = "[{ \"diagnostics\": true }]";
        editor.Notify("workspace/didChangeConfiguration", new { settings = (string?)null });
        var shown = await editor.NextAsync("textDocument/publishDiagnostics", HasDiagnostics);
        Assert.Equal(new Uri(path).AbsoluteUri, shown.GetProperty("uri").GetString());
        var asked = await editor.NextAsync("workspace/configuration");
        Assert.Equal("arazor", asked.GetProperty("items")[0].GetProperty("section").GetString());

        // 3. The notification carries the settings (editors that push them): taken back, then shown again.
        editor.Notify("workspace/didChangeConfiguration", new { settings = Settings(false) });
        var cleared = await editor.NextAsync("textDocument/publishDiagnostics", published => !HasDiagnostics(published));
        Assert.Equal(new Uri(path).AbsoluteUri, cleared.GetProperty("uri").GetString());
        Assert.Equal(1, cleared.GetProperty("version").GetInt32());
        editor.Notify("workspace/didChangeConfiguration", new { settings = Settings(true) });
        Assert.Equal("ARZ0001", Assert.Single((await editor.NextAsync("textDocument/publishDiagnostics", HasDiagnostics)).GetProperty("diagnostics").EnumerateArray())
            .GetProperty("code").GetString());
    }

    [Fact]
    public async Task Settings_are_asked_for_when_nothing_is_carried_at_start()
    {
        using var editor = Editor.Start();
        editor.Answers["workspace/configuration"] = "[{ \"diagnostics\": false }]";

        await editor.RequestAsync("initialize", new { processId = Environment.ProcessId, rootUri = (string?)null, capabilities = Capabilities });
        editor.Notify("initialized", new { });

        // Asked before anything else, and answered: nothing is shown for a broken file.
        Assert.Equal("arazor", (await editor.NextAsync("workspace/configuration")).GetProperty("items")[0].GetProperty("section").GetString());
        await Task.Delay(TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken);
        var path = LooseFile;
        editor.Notify("textDocument/didOpen", Open(path));
        Assert.Empty(await editor.WithinAsync(TimeSpan.FromMilliseconds(600)));

        // And with nothing set any more, the defaults are back.
        editor.Answers["workspace/configuration"] = "[null]";
        editor.Notify("workspace/didChangeConfiguration", new { settings = (string?)null });
        Assert.Single((await editor.NextAsync("textDocument/publishDiagnostics", HasDiagnostics)).GetProperty("diagnostics").EnumerateArray());
    }

    /// <summary>The folder of the solution: up from where the tests run until it is found.</summary>
    private static string Repo()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Arazor.slnx"))) return directory.FullName;
        }
        throw new FileNotFoundException("Arazor.slnx", AppContext.BaseDirectory);
    }

    [Fact]
    public async Task What_the_C_sharp_compiler_says_of_a_file_is_published_as_the_compiler_says_it()
    {
        using var editor = Editor.Start();
        await editor.RequestAsync("initialize", new { processId = Environment.ProcessId, rootUri = (string?)null, capabilities = Capabilities });
        editor.Notify("initialized", new { });

        // A file of the demo project, as an editor has it: the project is loaded for it, as it is for anyone.
        var uri = new Uri(Path.Combine(Repo(), "demo", "Arazor.Demo", "Components", "Card.arazor")).AbsoluteUri;
        editor.Notify("textDocument/didOpen", new { textDocument = new { uri, languageId = "arazor", version = 1, text = "<TextBlock Text=\"@nosuch\" />\n" } });
        var published = await editor.NextAsync("textDocument/publishDiagnostics", HasDiagnostics);
        var error = Assert.Single(published.GetProperty("diagnostics").EnumerateArray());
        Assert.Equal(uri, published.GetProperty("uri").GetString());
        Assert.Equal("CS0103", error.GetProperty("code").GetString());
        Assert.Equal("Arazor", error.GetProperty("source").GetString());
        Assert.Equal(1, error.GetProperty("severity").GetInt32());
        Assert.Equal((0, 18, 0, 24), At(error.GetProperty("range")));

        // A warning is 2 to the protocol, as it is to the compiler.
        editor.Notify("textDocument/didChange", new
        {
            textDocument = new { uri, version = 2 },
            contentChanges = new[] { new { text = "<TextBlock />\n\n@code {\n    [System.Obsolete] public void Old() { }\n    public void New() { Old(); }\n}\n" } },
        });
        published = await editor.NextAsync("textDocument/publishDiagnostics", published => published.GetProperty("version").GetInt32() == 2 && HasDiagnostics(published));
        var warning = Assert.Single(published.GetProperty("diagnostics").EnumerateArray());
        Assert.Equal("CS0612", warning.GetProperty("code").GetString());
        Assert.Equal(2, warning.GetProperty("severity").GetInt32());
        Assert.Equal((4, 24, 4, 29), At(warning.GetProperty("range")));

        await editor.RequestAsync("shutdown", new { });
        editor.Notify("exit", null);
        Assert.Equal(0, await editor.Exited.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        static (int, int, int, int) At(JsonElement range) => (range.GetProperty("start").GetProperty("line").GetInt32(), range.GetProperty("start").GetProperty("character").GetInt32(),
            range.GetProperty("end").GetProperty("line").GetInt32(), range.GetProperty("end").GetProperty("character").GetInt32());
    }

    [Fact]
    public async Task Where_a_name_is_declared_is_answered_with_the_place_as_the_protocol_says_it()
    {
        using var editor = Editor.Start();
        await editor.RequestAsync("initialize", new { processId = Environment.ProcessId, rootUri = (string?)null, capabilities = Capabilities });
        editor.Notify("initialized", new { });

        // A file of the demo project, as an editor has it. What is wrong in it is published once the project is loaded,
        // which is when there is anything to answer from.
        var components = Path.Combine(Repo(), "demo", "Arazor.Demo", "Components");
        var card = Path.Combine(components, "Card.arazor");
        var counter = Path.Combine(components, "Counter.arazor");
        const string text = "<StackPanel>\n    <Counter Title=\"@Title\" Noisy=\"@nope\" />\n</StackPanel>\n\n@code {\n    [Param] public string Title { get; set; }\n}\n";
        editor.Notify("textDocument/didOpen", new { textDocument = new { uri = new Uri(card).AbsoluteUri, languageId = "arazor", version = 1, text } });
        await editor.NextAsync("textDocument/publishDiagnostics", HasDiagnostics);

        // The cursor on a piece of the text, so many characters into it.
        object Cursor(string piece, int into = 0)
        {
            var at = DocumentText.Create(text).PositionAt(text.IndexOf(piece, StringComparison.Ordinal) + into);
            return new { line = at.Line, character = at.Character };
        }
        async Task<(string Uri, (int, int, int, int) Range)[]> Where(object position)
        {
            var answered = await editor.RequestAsync("textDocument/definition", new { textDocument = Document(card), position });
            // One place is a location, as the protocol allows a single one to be said without a list around it.
            var places = answered.ValueKind == JsonValueKind.Array ? answered.EnumerateArray().ToArray() : answered.ValueKind == JsonValueKind.Null ? [] : [answered];
            return [.. places.Select(place => (place.GetProperty("uri").GetString()!, At(place.GetProperty("range"))))];
        }
        // Where a name is written in a declaration, as an editor counts lines and characters.
        (int, int, int, int) Declared(string file, string declaration, string name)
        {
            var at = file.IndexOf(declaration, StringComparison.Ordinal);
            Assert.True(at >= 0, declaration + " is not in the file");
            at += declaration.IndexOf(name, StringComparison.Ordinal);
            var range = DocumentText.Create(file).RangeOf(at, name.Length);
            return (range.Start.Line, range.Start.Character, range.End.Line, range.End.Character);
        }

        Assert.Equal([(new Uri(counter).AbsoluteUri, (0, 0, 0, 0))], await Where(Cursor("<Counter", 1)));
        var counterText = File.ReadAllText(counter);
        Assert.Equal([(new Uri(counter).AbsoluteUri, Declared(counterText, "public string Title", "Title"))], await Where(Cursor("Title=\"@Title\"")));
        // What the file's own C# names: where the file declares it, in the file the editor has.
        Assert.Equal([(new Uri(card).AbsoluteUri, Declared(text, "public string Title", "Title"))], await Where(Cursor("\"@Title\"", 2)));
        // A control of Avalonia's is in a document the server provides: said by its address, and where its name is in it.
        // The editor asks for the text by that address, and gets it with the name where it was said to be.
        var panel = Assert.Single(await Where(Cursor("<StackPanel", 1)));
        Assert.StartsWith("arazor-metadata://", panel.Uri);
        var source = (await editor.RequestAsync("arazor/metadata", new { uri = panel.Uri })).GetProperty("text").GetString()!;
        Assert.StartsWith("public class StackPanel", source.Split('\n')[panel.Range.Item1].TrimStart(), StringComparison.Ordinal);
        Assert.Equal("StackPanel", DocumentText.Create(source).Text.Substring(DocumentText.Create(source).OffsetAt(new TextPosition(panel.Range.Item1, panel.Range.Item2)), panel.Range.Item4 - panel.Range.Item2));
        // Asked again, it is there at once.
        Assert.Equal(source, (await editor.RequestAsync("arazor/metadata", new { uri = panel.Uri })).GetProperty("text").GetString());

        // A member of one, and a type of .NET's the same way: the real assembly is read for each.
        var text2 = "<StackPanel>\n    <TextBlock Text=\"@System.Math.Abs(-1)\" Noisy=\"@nope\" />\n</StackPanel>\n";
        editor.Notify("textDocument/didChange", new { textDocument = new { uri = new Uri(card).AbsoluteUri, version = 2 }, contentChanges = new[] { new { text = text2 } } });
        await editor.NextAsync("textDocument/publishDiagnostics", published => published.GetProperty("version").GetInt32() == 2 && HasDiagnostics(published));
        async Task<(string Name, string Text, (int, int, int, int) Range)> Shown(string piece, int into)
        {
            var position = DocumentText.Create(text2).PositionAt(text2.IndexOf(piece, StringComparison.Ordinal) + into);
            var place = Assert.Single(await editor.RequestAsync("textDocument/definition", new { textDocument = Document(card), position = new { line = position.Line, character = position.Character } }).ContinueWith(task => task.Result.ValueKind == JsonValueKind.Array ? task.Result.EnumerateArray().ToArray() : [task.Result]));
            var address = place.GetProperty("uri").GetString()!;
            var text = (await editor.RequestAsync("arazor/metadata", new { uri = address })).GetProperty("text").GetString()!;
            return (Uri.UnescapeDataString(address), text, At(place.GetProperty("range")));
        }
        var property = await Shown("Text=", 0);
        Assert.Contains("TextBlock [Avalonia.Controls].cs", property.Name, StringComparison.Ordinal);
        var math = await Shown("Math.", 0);
        Assert.Contains("Math [System].cs", math.Name, StringComparison.Ordinal);
        Assert.Equal("Math", DocumentText.Create(math.Text).Text.Substring(DocumentText.Create(math.Text).OffsetAt(new TextPosition(math.Range.Item1, math.Range.Item2)), math.Range.Item4 - math.Range.Item2));

        await editor.RequestAsync("shutdown", new { });
        editor.Notify("exit", null);
        Assert.Equal(0, await editor.Exited.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        static (int, int, int, int) At(JsonElement range) => (range.GetProperty("start").GetProperty("line").GetInt32(), range.GetProperty("start").GetProperty("character").GetInt32(),
            range.GetProperty("end").GetProperty("line").GetInt32(), range.GetProperty("end").GetProperty("character").GetInt32());
    }

    [Fact]
    public async Task An_item_of_C_sharp_comes_with_what_to_tell_it_by_and_is_told_what_it_is_about_when_asked()
    {
        using var editor = Editor.Start();
        await editor.RequestAsync("initialize", new { processId = Environment.ProcessId, rootUri = (string?)null, capabilities = Capabilities });
        editor.Notify("initialized", new { });

        // A file of the demo project, as an editor has it. What is wrong in it is published once the project is loaded,
        // which is when there is anything to answer from.
        var card = Path.Combine(Repo(), "demo", "Arazor.Demo", "Components", "Card.arazor");
        const string text = "<StackPanel>\n    <Counter Title=\"@presses\" Noisy=\"@nope\" />\n</StackPanel>\n\n@code {\n    [Param] public string Title { get; set; }\n    private int presses = 0;\n}\n";
        editor.Notify("textDocument/didOpen", new { textDocument = new { uri = new Uri(card).AbsoluteUri, languageId = "arazor", version = 1, text } });
        await editor.NextAsync("textDocument/publishDiagnostics", HasDiagnostics);

        // The cursor so many characters into a piece of the text.
        object Cursor(string piece, int into)
        {
            var at = DocumentText.Create(text).PositionAt(text.IndexOf(piece, StringComparison.Ordinal) + into);
            return new { line = at.Line, character = at.Character };
        }
        async Task<JsonElement> Asked(string piece, int into, string label)
        {
            var items = await editor.RequestAsync("textDocument/completion", new { textDocument = Document(card), position = Cursor(piece, into) });
            return Assert.Single(items.EnumerateArray(), item => item.GetProperty("label").GetString() == label);
        }

        // An item of the C#: the list does not carry what each one is about, which is too much to send for a thousand
        // of them; it carries what to tell the one asked about by — the document as a number, as a list says so in
        // every one of its items, and not by its path.
        var presses = await Asked("@presses", 3, "presses");
        Assert.Equal(5, presses.GetProperty("kind").GetInt32());
        Assert.Equal("int", presses.GetProperty("detail").GetString());
        Assert.False(presses.TryGetProperty("documentation", out _));
        var data = presses.GetProperty("data");
        Assert.InRange(data.GetProperty("document").GetInt32(), 0, 100000);
        Assert.InRange(data.GetProperty("number").GetInt32(), 0, 100000);

        // Asked about it, the editor gets what it is about.
        var resolved = await editor.RequestAsync("completionItem/resolve", presses);
        Assert.Equal("presses", resolved.GetProperty("label").GetString());
        var documentation = resolved.GetProperty("documentation");
        Assert.Equal("markdown", documentation.GetProperty("kind").GetString());
        Assert.Contains("private int", documentation.GetProperty("value").GetString(), StringComparison.Ordinal);
        Assert.Contains("presses", documentation.GetProperty("value").GetString(), StringComparison.Ordinal);

        // Asked about one it knows nothing of, the item comes back as it went, with nothing made up about it.
        var stranger = await editor.RequestAsync("completionItem/resolve",
            new { label = "nowhere", kind = 5, data = new { document = 100000, number = 100000 } });
        Assert.Equal("nowhere", stranger.GetProperty("label").GetString());
        Assert.False(stranger.TryGetProperty("documentation", out _));

        // An item of the markup's comes whole, with nothing to tell it by.
        var counter = await Asked("<Counter", 3, "Counter");
        Assert.Equal("markdown", counter.GetProperty("documentation").GetProperty("kind").GetString());
        Assert.True(!counter.TryGetProperty("data", out var none) || !none.TryGetProperty("document", out _), counter.GetRawText());

        await editor.RequestAsync("shutdown", new { });
        editor.Notify("exit", null);
        Assert.Equal(0, await editor.Exited.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task An_editor_that_goes_away_takes_the_server_with_it()
    {
        var editor = Editor.Start();
        await editor.RequestAsync("initialize", new { processId = Environment.ProcessId, rootUri = (string?)null, capabilities = new { } });

        // Not "using": closing the editor's end of the pipe is the test.
        editor.Dispose();

        Assert.Equal(0, await editor.Exited.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_request_before_initialize_does_not_take_the_server_down()
    {
        using var editor = Editor.Start();

        // Nothing comes back for it, and the editor never does it; what matters is that the server is whole after.
        _ = editor.RequestRawAsync("textDocument/hover", new { textDocument = Document(LooseFile), position = new { line = 0, character = 0 } });
        Assert.Empty(await editor.WithinAsync(TimeSpan.FromMilliseconds(300)));
        await editor.RequestAsync("initialize", new { processId = Environment.ProcessId, rootUri = (string?)null, capabilities = new { } });
        editor.Notify("initialized", new { });

        var hover = await editor.RequestAsync("textDocument/hover", new { textDocument = Document(LooseFile), position = new { line = 0, character = 0 } });
        Assert.Equal(JsonValueKind.Null, hover.ValueKind);
    }

    [Fact]
    public async Task What_two_sides_of_the_editor_write_at_once_goes_to_the_server_one_message_at_a_time()
    {
        // The editor writes from two sides: the test, and the listener answering what the server asks. Here two tasks
        // of the test's own, so that they certainly meet on a pipe made to bring writers together. A writer kept
        // waiting outside the pipe, one at a time, is what a message needs to go whole.
        using var editor = Editor.Start(racing: true);
        var said = JsonSerializer.SerializeToUtf8Bytes(new { jsonrpc = "2.0", method = "$/nothingAtAll" });
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 10; i++) editor.Write(said);
        })));
        Assert.Equal(0, editor.Met);

        // And the server is whole: nothing came to it that it could not frame.
        await editor.RequestAsync("initialize", new { processId = Environment.ProcessId, rootUri = (string?)null, capabilities = new { } });
        editor.Notify("initialized", new { });
        var hover = await editor.RequestAsync("textDocument/hover", new { textDocument = Document(LooseFile), position = new { line = 0, character = 3 } });
        Assert.Equal(JsonValueKind.Null, hover.ValueKind);
    }

    [Fact]
    public async Task A_change_that_cannot_be_read_is_said_and_the_server_goes_on()
    {
        using var editor = Editor.Start();
        await editor.RequestAsync("initialize", new { processId = Environment.ProcessId, rootUri = (string?)null, capabilities = new { } });
        editor.Notify("initialized", new { });
        editor.Notify("textDocument/didOpen", Open(LooseFile));

        // A range put in as the editor's own object makes it to JSON as four numbers, where the protocol asks
        // for a start and an end. Nothing comes back for a notification: that it was dropped is said in the log
        // only. (An editor extension did this once, and every change typed was lost without a word.)
        editor.Notify("textDocument/didChange", new
        {
            textDocument = new { uri = new Uri(LooseFile).AbsoluteUri, version = 2 },
            contentChanges = new[] { new { range = new[] { 0, 4, 0, 7 }, text = "x" } },
        });

        // What matters is that the server is whole after. It is also what makes the log final: the server takes
        // what the editor sends in the order it was sent, so a request sent after the change is taken only once
        // the change has been read through. By then what the server said of it is in the log, however busy the
        // server was when the change came.
        var hover = await editor.RequestAsync("textDocument/hover", new { textDocument = Document(LooseFile), position = new { line = 0, character = 3 } });
        Assert.Equal(JsonValueKind.Null, hover.ValueKind);

        // Each said with the whole of the server's log, and whether the server is still there: a run on CI once had
        // no line to show and nothing else to go by.
        Assert.True(editor.Log.Contains("Unknown error handling notification", StringComparison.Ordinal),
            "The server answered a request sent after the change, so it read the change, and its log does not say that it could not. " +
            editor.State() + " From the server: " + string.Join(", ", editor.Seen));
        Assert.True(editor.Log.Contains("params.contentChanges[0].range", StringComparison.Ordinal),
            "The server said the change could not be read, and not where. " + editor.State());
    }
    // --- what is said of names, in the words of the protocol ---

    [Fact]
    public async Task Where_else_a_name_is_written_and_what_renaming_it_comes_to_are_answered_as_the_protocol_says_it()
    {
        using var editor = Editor.Start();
        await editor.RequestAsync("initialize", new { processId = Environment.ProcessId, rootUri = (string?)null, capabilities = Capabilities });
        editor.Notify("initialized", new { });

        var components = Path.Combine(Repo(), "demo", "Arazor.Demo", "Components");
        var card = Path.Combine(components, "Card.arazor");
        var counter = Path.Combine(components, "Counter.arazor");
        // With something wrong in it, for what is wrong to be published is to know the project is loaded.
        const string text = "<StackPanel>\n    <Counter Title=\"a\" Noisy=\"1\" />\n    <Counter Title=\"b\" />\n</StackPanel>\n";
        editor.Notify("textDocument/didOpen", new { textDocument = new { uri = new Uri(card).AbsoluteUri, languageId = "arazor", version = 1, text } });
        await editor.NextAsync("textDocument/publishDiagnostics", HasDiagnostics);

        // The cursor on a piece of the text, the last time it is in it, so many characters into it.
        object Cursor(string piece, int into = 0)
        {
            var at = DocumentText.Create(text).PositionAt(text.LastIndexOf(piece, StringComparison.Ordinal) + into);
            return new { line = at.Line, character = at.Character };
        }
        // Where a name is written in a declaration, as an editor counts lines and characters.
        (int, int, int, int) Declared(string file, string declaration, string name)
        {
            var at = file.IndexOf(declaration, StringComparison.Ordinal) + declaration.IndexOf(name, StringComparison.Ordinal);
            var range = DocumentText.Create(file).RangeOf(at, name.Length);
            return (range.Start.Line, range.Start.Character, range.End.Line, range.End.Character);
        }
        async Task<JsonElement[]> List(string method, object position, bool? withDeclaration = null)
        {
            var parameters = withDeclaration == null
                ? (object)new { textDocument = Document(card), position }
                : new { textDocument = Document(card), position, context = new { includeDeclaration = withDeclaration } };
            return (await editor.RequestAsync(method, parameters)).EnumerateArray().ToArray();
        }

        // What is to be typed over: the name, and what to show in its place.
        var spot = await editor.RequestAsync("textDocument/prepareRename", new { textDocument = Document(card), position = Cursor("<Counter", 1) });
        Assert.Equal((2, 5, 2, 12), At(spot.GetProperty("range")));
        Assert.Equal("Counter", spot.GetProperty("placeholder").GetString());

        // A name of Avalonia's is not to be: an error that says why, as the editor shows it.
        var refused = await editor.RequestRawAsync("textDocument/prepareRename", new { textDocument = Document(card), position = Cursor("<StackPanel", 1) });
        Assert.Equal(-32602, refused.GetProperty("error").GetProperty("code").GetInt32());
        Assert.Contains("Avalonia", refused.GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);

        // Where else it is written: on both uses here, where the component declares it, and wherever else the demo writes it.
        var title = Cursor("Title=", 0);
        var references = await List("textDocument/references", title, true);
        Assert.Contains(references, place => place.GetProperty("uri").GetString() == new Uri(counter).AbsoluteUri && At(place.GetProperty("range")) == Declared(File.ReadAllText(counter), "public string Title", "Title"));
        Assert.Equal(2, references.Count(place => place.GetProperty("uri").GetString() == new Uri(card).AbsoluteUri));
        // Without the declaration: one place fewer.
        Assert.Equal(references.Length - 1, (await List("textDocument/references", title, false)).Length);

        // The marks of this file: both uses of it.
        Assert.Equal([(1, 13, 1, 18), (2, 13, 2, 18)], (await List("textDocument/documentHighlight", title)).Select(mark => At(mark.GetProperty("range"))));

        // What renaming the component comes to: both tags, and its file — after the edits, which are made while the file still has its name.
        var renamed = await editor.RequestAsync("textDocument/rename", new { textDocument = Document(card), position = Cursor("<Counter", 1), newName = "Tally" });
        var changes = renamed.GetProperty("documentChanges").EnumerateArray().ToArray();
        var tags = Assert.Single(changes, change => change.TryGetProperty("edits", out _) && change.GetProperty("textDocument").GetProperty("uri").GetString() == new Uri(card).AbsoluteUri);
        Assert.Equal(1, tags.GetProperty("textDocument").GetProperty("version").GetInt32());
        Assert.Equal([(1, 5, 1, 12), (2, 5, 2, 12)], tags.GetProperty("edits").EnumerateArray().Select(edit => At(edit.GetProperty("range"))));
        var file = Assert.Single(changes, change => change.TryGetProperty("kind", out _));
        Assert.Equal("rename", file.GetProperty("kind").GetString());
        Assert.Equal(new Uri(counter).AbsoluteUri, file.GetProperty("oldUri").GetString());
        Assert.Equal(new Uri(Path.Combine(components, "Tally.arazor")).AbsoluteUri, file.GetProperty("newUri").GetString());

        // Renaming the file in the editor's explorer comes to the same tags; the file itself is the editor's to rename.
        var will = await editor.RequestAsync("workspace/willRenameFiles", new { files = new[] { new { oldUri = new Uri(counter).AbsoluteUri, newUri = new Uri(Path.Combine(components, "Tally.arazor")).AbsoluteUri } } });
        var tagsAgain = Assert.Single(will.GetProperty("documentChanges").EnumerateArray(), change => change.TryGetProperty("edits", out _) && change.GetProperty("textDocument").GetProperty("uri").GetString() == new Uri(card).AbsoluteUri);
        Assert.Equal([(1, 5, 1, 12), (2, 5, 2, 12)], tagsAgain.GetProperty("edits").EnumerateArray().Select(edit => At(edit.GetProperty("range"))));
        Assert.DoesNotContain(will.GetProperty("documentChanges").EnumerateArray(), change => change.TryGetProperty("kind", out _));

        await editor.RequestAsync("shutdown", new { });
        editor.Notify("exit", null);
        Assert.Equal(0, await editor.Exited.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        static (int, int, int, int) At(JsonElement range) => (range.GetProperty("start").GetProperty("line").GetInt32(), range.GetProperty("start").GetProperty("character").GetInt32(),
            range.GetProperty("end").GetProperty("line").GetInt32(), range.GetProperty("end").GetProperty("character").GetInt32());
    }

    [Fact]
    public async Task What_a_using_line_and_a_type_out_of_scope_are_written_with_comes_as_edits_beside_the_item()
    {
        using var editor = Editor.Start();
        await editor.RequestAsync("initialize", new { processId = Environment.ProcessId, rootUri = (string?)null, capabilities = Capabilities });
        editor.Notify("initialized", new { });

        // A file of the demo project, as an editor has it: its @using lines end with a ";" where it writes one.
        var card = Path.Combine(Repo(), "demo", "Arazor.Demo", "Components", "Card.arazor");
        const string text = "@using System.Linq;\n@using System.Tex\n<StackPanel>\n    <Counter Title=\"a\" Noisy=\"1\" />\n    <Ellipse />\n    <TextBlock Text=\"@Stri\" />\n</StackPanel>\n";
        editor.Notify("textDocument/didOpen", new { textDocument = new { uri = new Uri(card).AbsoluteUri, languageId = "arazor", version = 1, text } });
        await editor.NextAsync("textDocument/publishDiagnostics", HasDiagnostics);

        // The cursor so many characters behind a piece of the text.
        object Behind(string piece, int into)
        {
            var at = DocumentText.Create(text).PositionAt(text.IndexOf(piece, StringComparison.Ordinal) + into);
            return new { line = at.Line, character = at.Character };
        }
        async Task<JsonElement> Asked(string piece, int into, string label)
        {
            var items = await editor.RequestAsync("textDocument/completion", new { textDocument = Document(card), position = Behind(piece, into) });
            return Assert.Single(items.EnumerateArray(), item => item.GetProperty("label").GetString() == label);
        }
        static (int, int, int, int) At(JsonElement range) => (range.GetProperty("start").GetProperty("line").GetInt32(), range.GetProperty("start").GetProperty("character").GetInt32(),
            range.GetProperty("end").GetProperty("line").GetInt32(), range.GetProperty("end").GetProperty("character").GetInt32());

        // On a @using line: the part being written is replaced whole, and the line ends as the file's lines do — with the
        // name when it is the last part.
        var text_ = await Asked("System.Tex", "System.Tex".Length, "Text");
        Assert.Equal("Text;", text_.GetProperty("textEdit").GetProperty("newText").GetString());
        Assert.Equal((1, 14, 1, 17), At(text_.GetProperty("textEdit").GetProperty("range")));
        Assert.False(text_.TryGetProperty("additionalTextEdits", out _), text_.GetRawText());
        // Not the last part: the ";" is an edit of its own, behind the name.
        var system = await Asked("System.Tex", 3, "System");
        Assert.Equal((1, 7, 1, 13), At(system.GetProperty("textEdit").GetProperty("range")));
        var semicolon = Assert.Single(system.GetProperty("additionalTextEdits").EnumerateArray());
        Assert.Equal((";", (1, 17, 1, 17)), (semicolon.GetProperty("newText").GetString(), At(semicolon.GetProperty("range"))));

        // A control no file sees, offered as a tag, and a type not in scope: each with the @using line that brings it in
        // scope, behind the last @using of the file.
        var ellipse = await Asked("<Ell", 4, "Ellipse");
        Assert.Equal("Avalonia.Controls.Shapes", ellipse.GetProperty("detail").GetString());
        // The whole word the cursor is in, as the markup's items do.
        Assert.Equal((4, 5, 4, 12), At(ellipse.GetProperty("textEdit").GetProperty("range")));
        var imported = Assert.Single(ellipse.GetProperty("additionalTextEdits").EnumerateArray());
        Assert.Equal(("@using Avalonia.Controls.Shapes;\n", (2, 0, 2, 0)), (imported.GetProperty("newText").GetString(), At(imported.GetProperty("range"))));

        var builder = await Asked("@Stri", 5, "StringBuilder");
        Assert.Equal("System.Text.StringBuilder", builder.GetProperty("detail").GetString());
        var line = Assert.Single(builder.GetProperty("additionalTextEdits").EnumerateArray());
        Assert.Equal(("@using System.Text;\n", (2, 0, 2, 0)), (line.GetProperty("newText").GetString(), At(line.GetProperty("range"))));
        // The list does not say what it is about; asked, it does, and what choosing it writes.
        Assert.False(builder.TryGetProperty("documentation", out _), builder.GetRawText());
        var about = await editor.RequestAsync("completionItem/resolve", builder);
        var documentation = about.GetProperty("documentation").GetProperty("value").GetString();
        Assert.Contains("System.Text.StringBuilder", documentation, StringComparison.Ordinal);
        Assert.EndsWith("`@using System.Text;`。", documentation, StringComparison.Ordinal);

        // An item that is only its own text says nothing of other edits.
        var stack = await Asked("<StackPanel", 5, "StackPanel");
        Assert.False(stack.TryGetProperty("additionalTextEdits", out _), stack.GetRawText());

        await editor.RequestAsync("shutdown", new { });
        editor.Notify("exit", null);
        Assert.Equal(0, await editor.Exited.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void The_text_of_a_listed_namespace_is_there_before_the_project_is_loaded()
    {
        var text = Metadata.Text("arazor-metadata://namespace/System.Linq%20%5Bnamespace%5D.cs?namespace=System.Linq&project=%2FUsers%2Fme%2FApp%2FApp.csproj", null);

        Assert.Equal("// 命名空间 System.Linq" + Environment.NewLine + "// Arazor：工程 /Users/me/App/App.csproj 还没有加载，列不出这个命名空间里的类型。", text);
    }
}
