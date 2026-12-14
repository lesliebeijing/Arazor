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
    /// - A completion item may carry the <c>arazor.suggestValue</c> command, which the VS Code extension registers.
    ///   Visual Studio has no such command; the item is left without it (the list still has everything the server
    ///   offered, it just is not reopened by itself after an attribute with a value is accepted).
    /// </summary>
    internal sealed class ArazorMiddleLayer : ILanguageClientMiddleLayer
    {
        private const string MetadataScheme = "arazor-metadata:";
        private const string MetadataMethod = "arazor/metadata";
        private const string SuggestValueCommand = "arazor.suggestValue";

        private readonly object _gate = new object();
        private readonly Dictionary<string, string> _files = new Dictionary<string, string>(StringComparer.Ordinal);
        private JsonRpc _rpc;

        public JsonRpc Rpc
        {
            get { lock (_gate) return _rpc; }
            set { lock (_gate) _rpc = value; }
        }

        public bool CanHandle(string methodName)
        {
            if (methodName == "textDocument/definition" || methodName == "textDocument/completion") return true;
            // These are only looked at when a protocol trace was asked for (ARAZOR_LSP_LOG=1).
            return ArazorLog.Protocol && (methodName == "textDocument/rename" || methodName == "textDocument/prepareRename" ||
                                          methodName == "textDocument/hover" || methodName == "textDocument/references" ||
                                          methodName == "textDocument/documentHighlight");
        }

        public async Task<JToken> HandleRequestAsync(string methodName, JToken methodParam, Func<JToken, Task<JToken>> sendRequest)
        {
            // The request must be started before this method yields: so it is started right here and awaited after.
            var clock = Stopwatch.StartNew();
            var request = sendRequest(methodParam);
            var response = await request.ConfigureAwait(false);
            if (ArazorLog.Protocol) ArazorLog.Write("lsp.log", methodName + " (" + clock.ElapsedMilliseconds + " ms): " + Summary(response));
            if (methodName == "textDocument/definition") return await MetadataLocationsAsync(response).ConfigureAwait(false);
            if (methodName == "textDocument/completion") return WithoutSuggestValue(response);
            return response;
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

        // --- completion items the VS Code extension completes itself ---

        private static JToken WithoutSuggestValue(JToken response)
        {
            if (response == null) return null;
            if (response is JArray direct) Items(direct);
            else if (response is JObject list && list["items"] is JArray items) Items(items);
            return response;
        }

        private static void Items(JArray items)
        {
            foreach (var item in items)
            {
                if (item is JObject objectItem && objectItem["command"] is JObject command &&
                    string.Equals(command["command"]?.Value<string>(), SuggestValueCommand, StringComparison.Ordinal))
                {
                    objectItem.Remove("command");
                }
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
