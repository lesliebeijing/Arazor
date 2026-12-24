using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.LanguageServer.Client;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using StreamJsonRpc;

namespace Arazor.VisualStudio
{
    /// <summary>
    /// What the server gives that Visual Studio's own LSP client does not take as it is:
    ///
    /// - A definition that lands in a referenced assembly is a document the server makes, addressed by the
    ///   <c>arazor-metadata:</c> scheme (as in VS Code). Visual Studio only opens files on disk, so the document is
    ///   asked for here (<c>arazor/metadata</c>) and put in a temporary file; the location is changed to that file.
    ///   Its name keeps the shape the server gives it, <c>Button [Avalonia.Controls].cs</c>.
    /// - A completion item may carry the <c>arazor.suggestValue</c> command, which the VS Code extension registers,
    ///   and insert its text as a snippet with the cursor between the quotes of the value it writes. Visual Studio
    ///   has no such command, and its own completion broker will not start while the snippet is still active, so
    ///   the item is made plain text with the place for the cursor as the command's argument; when the editor sends
    ///   that command here as workspace/executeCommand, the extension puts the cursor there and starts completion.
    /// </summary>
    internal sealed class ArazorMiddleLayer : ILanguageClientMiddleLayer
    {
        private const string MetadataScheme = "arazor-metadata:";
        private const string MetadataMethod = "arazor/metadata";
        private const string SuggestValueCommand = "arazor.suggestValue";

        private readonly object _gate = new object();
        private readonly Dictionary<string, string> _files = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, CompletionOrder> _completions = new Dictionary<string, CompletionOrder>(StringComparer.Ordinal);
        private long _completionNumber;
        private JsonRpc _rpc;

        /// <summary>
        /// The completion request the editor last saw an answer for, for one document. Visual Studio sends a new
        /// request for every key typed in the same word, and the answer to the first key can be much larger (and so
        /// slower to send) than the answer to the next: without this the older list can arrive last and replace the
        /// one narrowed by what was typed. As in "last write wins", a stale answer is answered with the newest answer.
        /// </summary>
        private sealed class CompletionOrder
        {
            public long Returned;
            public JToken Response;
        }

        public JsonRpc Rpc
        {
            get { lock (_gate) return _rpc; }
            set { lock (_gate) _rpc = value; }
        }

        public bool CanHandle(string methodName)
        {
            if (methodName == "textDocument/definition" || methodName == "workspace/executeCommand" ||
                methodName == "textDocument/completion" || methodName == "completionItem/resolve") return true;
            // These are only looked at when a protocol trace was asked for (ARAZOR_LSP_LOG=1).
            return ArazorLog.Protocol && (methodName == "textDocument/rename" || methodName == "textDocument/prepareRename" ||
                                          methodName == "textDocument/hover" || methodName == "textDocument/references" ||
                                          methodName == "textDocument/documentHighlight");
        }

        public async Task<JToken> HandleRequestAsync(string methodName, JToken methodParam, Func<JToken, Task<JToken>> sendRequest)
        {
            if (methodName == "workspace/executeCommand" && TrySuggestValueTarget(methodParam, out int line, out int character))
            {
                if (ArazorLog.Protocol) ArazorLog.Write("lsp.log", "workspace/executeCommand arazor.suggestValue at " + line + ":" + character + " -> completion broker");
                _ = ArazorCompletion.TriggerAsync(line, character);
                return JValue.CreateNull();
            }
            CompletionOrder completion = null;
            long completionNumber = 0;
            var call = methodParam as JObject;
            var completionKey = methodName == "textDocument/completion" ? call?.SelectToken("textDocument.uri")?.ToString() : null;
            if (methodName == "textDocument/completion" && !string.IsNullOrEmpty(completionKey))
            {
                lock (_gate)
                {
                    if (!_completions.TryGetValue(completionKey, out completion)) _completions[completionKey] = completion = new CompletionOrder();
                    completionNumber = ++_completionNumber;
                }
                if (ArazorLog.Protocol)
                    ArazorLog.Write("lsp.log", "textDocument/completion request #" + completionNumber + " at " +
                                                call["position"]?["line"] + ":" + call["position"]?["character"]);
            }
            // The request must be started before this method yields: so it is started right here and awaited after.
            var clock = Stopwatch.StartNew();
            var request = sendRequest(methodParam);
            var response = await request.ConfigureAwait(false);
            if (ArazorLog.Protocol) ArazorLog.Write("lsp.log", methodName + (completion == null ? string.Empty : " #" + completionNumber) + " (" + clock.ElapsedMilliseconds + " ms): " + Summary(response));
            if (methodName == "textDocument/definition") return await MetadataLocationsAsync(response).ConfigureAwait(false);
            if (methodName == "textDocument/completion")
            {
                var prepared = PrepareValueSuggestions(response);
                if (completion == null) return prepared;
                lock (_gate)
                {
                    if (completionNumber <= completion.Returned)
                    {
                        if (ArazorLog.Protocol)
                            ArazorLog.Write("lsp.log", "textDocument/completion: stale answer " + completionNumber +
                                                        " replaced by the newer answer " + completion.Returned);
                        return completion.Response?.DeepClone();
                    }
                    completion.Returned = completionNumber;
                    completion.Response = prepared;
                }
                return prepared;
            }
            if (methodName == "completionItem/resolve") return PrepareValueSuggestions(response);
            return response;
        }

        private static bool TrySuggestValueTarget(JToken methodParam, out int line, out int character)
        {
            line = character = -1;
            if (!(methodParam is JObject call) || !string.Equals(call["command"]?.Value<string>(), SuggestValueCommand, StringComparison.Ordinal)) return false;
            if (call["arguments"] is JArray arguments && arguments.Count > 0 && arguments[0] is JObject target)
            {
                line = target["line"]?.Value<int>() ?? target["Line"]?.Value<int>() ?? -1;
                character = target["character"]?.Value<int>() ?? target["Character"]?.Value<int>() ?? -1;
            }
            return true;
        }

        // --- a completion item's snippet and command, made to work in Visual Studio ---

        private static JToken PrepareValueSuggestions(JToken response)
        {
            if (response == null) return null;
            if (response is JArray array)
            {
                foreach (var item in array) RewriteValueItem(item);
            }
            else if (response is JObject list && list["items"] is JArray items)
            {
                foreach (var item in items) RewriteValueItem(item);
            }
            else if (response is JObject single)
            {
                RewriteValueItem(single);
            }
            return response;
        }

        private static void RewriteValueItem(JToken token)
        {
            if (!(token is JObject item)) return;
            if (!(item["command"] is JObject command) || !(item["textEdit"] is JObject edit) || !(edit["range"] is JObject range)) return;
            if (!string.Equals(command["command"]?.Value<string>(), SuggestValueCommand, StringComparison.Ordinal)) return;
            if (item["insertTextFormat"]?.Value<int>() == 1) return; // Already plain text, from an earlier pass.
            var label = item["label"]?.Value<string>();
            var text = edit["newText"]?.Value<string>();
            if (string.IsNullOrEmpty(label) || text != label + "=\"$1\"$0") return;
            if (!(range["start"] is JObject start)) return;
            int line = start["line"]?.Value<int>() ?? -1;
            int character = start["character"]?.Value<int>() ?? -1;
            if (line < 0 || character < 0) return;

            // The server wrote a snippet: the item's name, "=", quotes, and the cursor between them. Visual Studio
            // cannot start completion while that snippet mode is on, so write the same text without the placeholders
            // and tell the command where the cursor belongs.
            edit["newText"] = label + "=\"\"";
            item["insertTextFormat"] = 1;
            command["arguments"] = new JArray(new JObject
            {
                ["line"] = line,
                ["character"] = character + label.Length + 2,
            });
            if (command["title"] == null || command["title"].Type == JTokenType.Null || string.IsNullOrEmpty(command["title"].Value<string>())) command["title"] = "Show values";
        }

        private static string Summary(JToken response)
        {
            if (response == null) return "null";
            var text = response.ToString(Formatting.None);
            return text.Length <= 6000 ? text : text.Substring(0, 6000) + "... (" + text.Length + " characters)";
        }

        public Task HandleNotificationAsync(string methodName, JToken methodParam, Func<JToken, Task> sendNotification)
        {
            return sendNotification(methodParam);
        }

        // --- definitions in referenced assemblies: the server's document as a file Visual Studio can open ---

        private async Task<JToken> MetadataLocationsAsync(JToken response)
        {
            if (response == null) return null;
            if (response is JArray locations)
            {
                foreach (var location in locations) await RewriteLocationAsync(location).ConfigureAwait(false);
                return locations;
            }
            await RewriteLocationAsync(response).ConfigureAwait(false);
            return response;
        }

        private async Task RewriteLocationAsync(JToken location)
        {
            if (location is not JObject objectLocation) return;
            // Location: { uri, range }; LocationLink: { targetUri, targetRange, ... }.
            foreach (var property in new[] { "uri", "targetUri" })
            {
                if (objectLocation[property] is not JValue { Type: JTokenType.String } value) continue;
                var uri = value.Value<string>();
                if (uri == null || !uri.StartsWith(MetadataScheme, StringComparison.OrdinalIgnoreCase)) continue;
                var file = await MetadataFileAsync(uri).ConfigureAwait(false);
                if (file != null) objectLocation[property] = new Uri(file).AbsoluteUri;
            }
        }

        private async Task<string> MetadataFileAsync(string uri)
        {
            string known;
            lock (_gate)
            {
                if (_files.TryGetValue(uri, out known) && File.Exists(known)) return known;
            }

            var rpc = Rpc;
            if (rpc == null) return null;
            string text;
            try
            {
                // A single object as the parameters: the server's handler reads one named parameter, not a
                // positional array (which is what InvokeAsync sends for one argument).
                var answer = await rpc.InvokeWithParameterObjectAsync<MetadataText>(MetadataMethod, new MetadataRequest { Uri = uri }).ConfigureAwait(false);
                text = answer?.Text;
            }
            catch (Exception ex) when (ex is RemoteInvocationException || ex is RemoteMethodNotFoundException || ex is IOException || ex is OperationCanceledException)
            {
                // The server gave no document: the location is left as it came, and Visual Studio says it cannot go there.
                return null;
            }
            if (text == null) return null;

            var path = WriteMetadata(uri, text);
            lock (_gate) _files[uri] = path;
            return path;
        }

        private static string WriteMetadata(string uri, string text)
        {
            Uri parsed;
            try { parsed = new Uri(uri); }
            catch (UriFormatException) { parsed = null; }

            var displayed = parsed == null ? "metadata.cs" : Uri.UnescapeDataString(parsed.AbsolutePath);
            var name = Path.GetFileName(displayed);
            if (string.IsNullOrWhiteSpace(name)) name = "metadata.cs";
            if (!name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) name += ".cs";
            name = Sanitize(name);
            if (name.Length == 0) name = "metadata.cs";

            // The same address is the same document, and a document is asked for again when a file is opened again.
            // Its own folder keeps two types of the same name in different assemblies apart; the title stays the name.
            var hash = Hash(uri);
            var folder = Path.Combine(Path.GetTempPath(), "Arazor", "metadata", hash);
            var path = Path.Combine(folder, name);
            var bytes = new UTF8Encoding(false).GetBytes(text);
            lock (typeof(ArazorMiddleLayer))
            {
                Directory.CreateDirectory(folder);
                if (File.Exists(path))
                {
                    var attributes = File.GetAttributes(path);
                    if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
                }
                File.WriteAllBytes(path, bytes);
                // Decompiled source is a place to look at, not a file of the project.
                File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
            }
            return path;
        }

        private static string Sanitize(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var builder = new StringBuilder(name.Length);
            foreach (var c in name) builder.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            return builder.ToString().Trim().TrimEnd('.');
        }

        private static string Hash(string text)
        {
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                return string.Concat(bytes.Take(10).Select(b => b.ToString("x2")));
            }
        }

        private sealed class MetadataRequest
        {
            [JsonProperty("uri")]
            public string Uri { get; set; }
        }

        private sealed class MetadataText
        {
            [JsonProperty("text")]
            public string Text { get; set; }
        }
    }
}
