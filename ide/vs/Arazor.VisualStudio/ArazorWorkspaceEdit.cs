using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;
using Newtonsoft.Json.Linq;

namespace Arazor.VisualStudio
{
    internal sealed class ArazorApplyResult
    {
        public List<string> ChangedFiles { get; } = new List<string>();
        public List<string> Failures { get; } = new List<string>();
    }

    /// <summary>
    /// Applies the text edits of a WorkspaceEdit that the language server returned for a file rename. Visual Studio
    /// does not know workspace/willRenameFiles, so the extension asks the server and applies the answer itself:
    /// open documents through the editor's text buffer (so their undo stack and dirty state are kept), the other
    /// files on disk.
    /// </summary>
    internal static class ArazorWorkspaceEdit
    {
        private sealed class TextChange
        {
            public int StartLine;
            public int StartCharacter;
            public int EndLine;
            public int EndCharacter;
            public string NewText;
        }

        public static async Task<ArazorApplyResult> ApplyAsync(DTE2 dte, JToken edit, string oldPath, string newPath)
        {
            var result = new ArazorApplyResult();
            var files = Parse(edit, oldPath, newPath);
            if (files.Count == 0) return result;

            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            foreach (var file in files)
            {
                try
                {
                    var document = FindOpenDocument(dte, file.Key);
                    if (document != null)
                    {
                        ApplyToDocument(document, file.Value);
                        result.ChangedFiles.Add(file.Key);
                    }
                    else
                    {
                        ApplyToDisk(file.Key, file.Value);
                        result.ChangedFiles.Add(file.Key);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException ||
                                           ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException ||
                                           ex is ArgumentException || ex is FormatException)
                {
                    result.Failures.Add(Path.GetFileName(file.Key) + ": " + ex.Message);
                    ArazorLog.Write("extension.log", "rename sync could not edit " + file.Key + ": " + ex);
                }
            }
            return result;
        }

        private static Dictionary<string, List<TextChange>> Parse(JToken edit, string oldPath, string newPath)
        {
            var files = new Dictionary<string, List<TextChange>>(StringComparer.OrdinalIgnoreCase);
            if (edit is not JObject workspace) return files;

            if (workspace["documentChanges"] is JArray changes)
            {
                foreach (var change in changes)
                {
                    if (change is not JObject item) continue;
                    if (item["textDocument"] is JObject textDocument && item["edits"] is JArray edits)
                    {
                        Add(files, textDocument["uri"]?.Value<string>(), edits, oldPath, newPath);
                    }
                    // A rename/create/delete entry is not text to apply; the file itself was already renamed by
                    // Visual Studio before this runs.
                }
            }
            if (workspace["changes"] is JObject byUri)
            {
                foreach (var property in byUri.Properties())
                {
                    if (property.Value is JArray edits) Add(files, property.Name, edits, oldPath, newPath);
                }
            }
            return files;
        }

        private static void Add(Dictionary<string, List<TextChange>> files, string uri, JArray edits, string oldPath, string newPath)
        {
            if (string.IsNullOrEmpty(uri) || edits == null) return;
            string path;
            try
            {
                var parsed = new Uri(uri, UriKind.Absolute);
                if (!parsed.IsFile) return;
                path = Path.GetFullPath(parsed.LocalPath);
            }
            catch (UriFormatException)
            {
                return;
            }
            catch (ArgumentException)
            {
                return;
            }
            if (string.Equals(path, oldPath, StringComparison.OrdinalIgnoreCase)) path = newPath;

            if (!files.TryGetValue(path, out var list))
            {
                list = new List<TextChange>();
                files[path] = list;
            }
            foreach (var token in edits)
            {
                if (token is not JObject item) continue;
                var range = item["range"] as JObject;
                var start = range?["start"] as JObject;
                var end = range?["end"] as JObject;
                if (start == null || end == null) continue;
                list.Add(new TextChange
                {
                    StartLine = start["line"]?.Value<int>() ?? 0,
                    StartCharacter = start["character"]?.Value<int>() ?? 0,
                    EndLine = end["line"]?.Value<int>() ?? 0,
                    EndCharacter = end["character"]?.Value<int>() ?? 0,
                    NewText = item["newText"]?.Value<string>() ?? string.Empty,
                });
            }
        }

        private static Document FindOpenDocument(DTE2 dte, string path)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (dte?.Documents == null) return null;
            for (int i = 1; i <= dte.Documents.Count; i++)
            {
                Document document = null;
                try { document = dte.Documents.Item(i); }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException) { continue; }
                if (document == null) continue;
                string fullName;
                try { fullName = document.FullName; }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException) { continue; }
                if (string.Equals(fullName, path, StringComparison.OrdinalIgnoreCase)) return document;
            }
            return null;
        }

        private static void ApplyToDocument(Document document, List<TextChange> edits)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!(document.Object("TextDocument") is TextDocument textDocument))
            {
                throw new InvalidOperationException("the open document has no text buffer");
            }
            bool wasDirty;
            try { wasDirty = !document.Saved; }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException) { wasDirty = true; }

            // Last change first, so the positions of the changes before it stay valid.
            foreach (var edit in edits.OrderByDescending(e => e.StartLine)
                                       .ThenByDescending(e => e.StartCharacter)
                                       .ThenByDescending(e => e.EndLine)
                                       .ThenByDescending(e => e.EndCharacter))
            {
                EditPoint start = textDocument.StartPoint.CreateEditPoint();
                start.MoveToLineAndOffset(edit.StartLine + 1, edit.StartCharacter + 1);
                EditPoint end = start.CreateEditPoint();
                end.MoveToLineAndOffset(edit.EndLine + 1, edit.EndCharacter + 1);
                start.ReplaceText(end, edit.NewText, 0);
            }
            // What was already saved by the user is saved again with the rename in it; what was not is left for
            // the user to save, as any other edit would be.
            if (!wasDirty) document.Save();
        }

        private static void ApplyToDisk(string path, List<TextChange> edits)
        {
            string text;
            Encoding encoding;
            using (var reader = new StreamReader(path, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true))
            {
                text = reader.ReadToEnd();
                encoding = reader.CurrentEncoding;
            }

            var starts = new List<int>();
            var ends = new List<int>();
            int index = 0;
            while (true)
            {
                starts.Add(index);
                int end = index;
                while (end < text.Length && text[end] != '\r' && text[end] != '\n') end++;
                ends.Add(end);
                if (end >= text.Length) break;
                index = text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? end + 2 : end + 1;
            }

            var offsets = new List<(int Start, int End, string Text)>();
            foreach (var edit in edits)
            {
                if (edit.StartLine < 0 || edit.StartLine >= starts.Count) throw new FormatException("line " + edit.StartLine + " is past the end of the file");
                int lineLength = ends[edit.StartLine] - starts[edit.StartLine];
                int start = starts[edit.StartLine] + Math.Max(0, Math.Min(lineLength, edit.StartCharacter));
                int end = start;
                if (edit.EndLine >= starts.Count) throw new FormatException("line " + edit.EndLine + " is past the end of the file");
                int endLineLength = ends[edit.EndLine] - starts[edit.EndLine];
                end = starts[edit.EndLine] + Math.Max(0, Math.Min(endLineLength, edit.EndCharacter));
                if (end < start) throw new FormatException("the end of a range is before its start");
                offsets.Add((start, end, edit.NewText));
            }

            foreach (var edit in offsets.OrderByDescending(e => e.Start).ThenByDescending(e => e.End))
            {
                text = text.Remove(edit.Start, edit.End - edit.Start).Insert(edit.Start, edit.Text);
            }
            File.WriteAllText(path, text, encoding);
        }
    }
}
