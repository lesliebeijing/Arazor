using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.Utilities;
using Newtonsoft.Json;
using StreamJsonRpc;

namespace Arazor.VisualStudio
{
    /// <summary>
    /// Arazor's part of navigation from C#. In a .cs file Visual Studio's C# language service answers F12 and
    /// Ctrl+Click, and a type or member made from a .arazor file is declared in the source-generated document:
    /// Roslyn would land there (in a generated document that can even not be shown), never in
    /// AppStyles.arazor. The language service of Arazor is not involved in .cs files. Here it is asked for the
    /// declaration with the text the C# editor has (arazor/definitionInCSharp); when it is in a .arazor file, that
    /// file is opened at the declaration. Otherwise the C# language service does what it always did.
    /// </summary>
    internal static class ArazorNavigation
    {
        private const string DefinitionMethod = "arazor/definitionInCSharp";
        internal static readonly TimeSpan HoverWait = TimeSpan.FromMilliseconds(1500);
        internal static readonly TimeSpan DefinitionWait = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Where the name at an offset in a C# snapshot is declared in a .arazor file, or null when it is not (or
        /// the server is not running, or does not answer in time). Never throws.
        /// </summary>
        public static async Task<Target> FindAsync(string path, ITextSnapshot snapshot, int offset, TimeSpan wait, CancellationToken cancellation)
        {
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) return null;
            var rpc = ArazorLanguageClient.Current?.Rpc;
            if (rpc == null) return null;
            var text = snapshot.GetText();
            var at = Math.Max(0, Math.Min(offset, text.Length));
            var line = snapshot.GetLineFromPosition(at);
            var request = new DefinitionRequest
            {
                Path = path,
                Text = text,
                Position = new SourcePosition { Line = line.LineNumber, Character = at - line.Start.Position },
            };
            try
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    timeout.CancelAfter(wait);
                    var answer = await rpc.InvokeWithParameterObjectAsync<DefinitionAnswer>(DefinitionMethod, request, timeout.Token).ConfigureAwait(false);
                    var place = answer?.Places?.FirstOrDefault(candidate =>
                        !string.IsNullOrEmpty(candidate?.Path) && candidate.Path.EndsWith(".arazor", StringComparison.OrdinalIgnoreCase));
                    if (place?.Range?.Start == null) return null;
                    return new Target(place.Path, place.Range.Start.Line, place.Range.Start.Character);
                }
            }
            catch (Exception ex) when (ex is RemoteInvocationException || ex is RemoteMethodNotFoundException || ex is OperationCanceledException ||
                                       ex is IOException || ex is ObjectDisposedException || ex is InvalidOperationException)
            {
                return null;
            }
        }

        /// <summary>Opens a file at a zero-based line and character, on the UI thread. For a position in Navigation.</summary>
        public static async Task OpenAsync(string path, int line, int character)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            try
            {
                var dte = await AsyncServiceProvider.GlobalProvider.GetServiceAsync(typeof(DTE)).ConfigureAwait(true) as DTE2;
                if (dte == null) return;
                dte.ItemOperations.OpenFile(path);
                var document = dte.ActiveDocument;
                if (document == null) return;
                document.Activate();
                if (document.Selection is TextSelection selection)
                    selection.MoveToLineAndOffset(Math.Max(1, line + 1), Math.Max(1, character + 1), false);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is ArgumentException || ex is IOException)
            {
                ArazorLog.Write("extension.log", "could not open " + path + ": " + ex.Message);
            }
        }

        internal sealed class Target
        {
            public Target(string path, int line, int character)
            {
                Path = path;
                Line = line;
                Character = character;
            }

            public string Path { get; }
            public int Line { get; }
            public int Character { get; }
        }

        private sealed class DefinitionRequest
        {
            [JsonProperty("path")] public string Path { get; set; }
            [JsonProperty("text")] public string Text { get; set; }
            [JsonProperty("position")] public SourcePosition Position { get; set; }
        }

        private sealed class SourcePosition
        {
            [JsonProperty("line")] public int Line { get; set; }
            [JsonProperty("character")] public int Character { get; set; }
        }

        private sealed class DefinitionAnswer
        {
            [JsonProperty("places")] public List<DefinitionPlace> Places { get; set; }
        }

        private sealed class DefinitionPlace
        {
            [JsonProperty("path")] public string Path { get; set; }
            [JsonProperty("range")] public DefinitionRange Range { get; set; }
        }

        private sealed class DefinitionRange
        {
            [JsonProperty("start")] public SourcePosition Start { get; set; }
        }
    }

    /// <summary>
    /// The Ctrl+Click (and Ctrl+hover underline) source for Roslyn languages. Visual Studio picks the matching
    /// provider by Order; this one is ahead of Roslyn's "NavigableSymbolService" and asks Arazor first. For every
    /// symbol that is not declared in a .arazor file it hands the question to the provider it stands before, so
    /// C# navigation is as it was.
    /// </summary>
    [Export(typeof(INavigableSymbolSourceProvider))]
    [Name("ArazorNavigableSymbolService")]
    [ContentType("Roslyn Languages")]
    [Order(Before = "NavigableSymbolService")]
    internal sealed class ArazorNavigableSymbolSourceProvider : INavigableSymbolSourceProvider
    {
        [Import]
        internal ITextDocumentFactoryService Documents = null;

        public INavigableSymbolSource TryCreateNavigableSymbolSource(ITextView textView, ITextBuffer buffer)
            => new ArazorNavigableSymbolSource(textView, buffer, Documents);

        private sealed class ArazorNavigableSymbolSource : INavigableSymbolSource
        {
            private readonly ITextView _textView;
            private readonly ITextBuffer _buffer;
            private readonly ITextDocumentFactoryService _documents;
            private readonly List<INavigableSymbolSource> _fallback = new List<INavigableSymbolSource>();
            private bool _fallbackAsked;
            private bool _disposed;

            public ArazorNavigableSymbolSource(ITextView textView, ITextBuffer buffer, ITextDocumentFactoryService documents)
            {
                _textView = textView;
                _buffer = buffer;
                _documents = documents;
            }

            public async Task<INavigableSymbol> GetNavigableSymbolAsync(SnapshotSpan triggerSpan, CancellationToken cancellationToken)
            {
                if (_disposed) return null;
                try
                {
                    var snapshot = triggerSpan.Snapshot;
                    var offset = triggerSpan.Start.Position;
                    var word = WordAt(snapshot, offset);
                    if (word.Length > 0 && _documents.TryGetTextDocument(_buffer, out var document) && document.FilePath != null &&
                        document.FilePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                    {
                        var target = await ArazorNavigation.FindAsync(document.FilePath, snapshot, word.Start, ArazorNavigation.HoverWait, cancellationToken).ConfigureAwait(false);
                        if (target != null)
                        {
                            ArazorLog.Write("extension.log", "Ctrl+Click on a name made from " + System.IO.Path.GetFileName(target.Path) + " -> " + target.Path + ":" + (target.Line + 1));
                            return new ArazorNavigableSymbol(word, target);
                        }
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException || ex is ObjectDisposedException || ex is InvalidOperationException || ex is ArgumentException)
                {
                    // Nothing of Arazor's to go to: Roslyn answers, as without the extension.
                }
                return await FallbackAsync(triggerSpan, cancellationToken).ConfigureAwait(false);
            }

            private async Task<INavigableSymbol> FallbackAsync(SnapshotSpan triggerSpan, CancellationToken cancellationToken)
            {
                if (!_fallbackAsked)
                {
                    _fallbackAsked = true;
                    try
                    {
                        // Roslyn's provider is an internal export of Visual Studio's own MEF composition, and this
                        // is the public way to reach it. Only that one is asked: another language's provider must
                        // not be called with a C# view.
                        var componentModel = await AsyncServiceProvider.GlobalProvider.GetServiceAsync(typeof(SComponentModel)).ConfigureAwait(false) as IComponentModel;
                        if (componentModel != null)
                        {
                            foreach (var provider in componentModel.GetExtensions<INavigableSymbolSourceProvider>())
                            {
                                if (provider?.GetType().FullName != "Microsoft.CodeAnalysis.Editor.NavigableSymbols.NavigableSymbolService") continue;
                                var source = provider.TryCreateNavigableSymbolSource(_textView, _buffer);
                                if (source != null) _fallback.Add(source);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        ArazorLog.Write("extension.log", "the C# navigation providers could not be reached: " + ex.Message);
                    }
                }
                foreach (var source in _fallback)
                {
                    try
                    {
                        var symbol = await source.GetNavigableSymbolAsync(triggerSpan, cancellationToken).ConfigureAwait(false);
                        if (symbol != null) return symbol;
                    }
                    catch (Exception ex) when (ex is OperationCanceledException || ex is ObjectDisposedException || ex is InvalidOperationException)
                    {
                        // Another provider's failure is not a reason to take navigation away from the rest.
                    }
                }
                return null;
            }

            /// <summary>The identifier at a position (the end of a word counts as on it), or an empty span.</summary>
            private static SnapshotSpan WordAt(ITextSnapshot snapshot, int offset)
            {
                var at = Math.Min(Math.Max(0, offset), Math.Max(0, snapshot.Length - 1));
                if (snapshot.Length == 0) return new SnapshotSpan(snapshot, 0, 0);
                if (!IsName(snapshot[at]) && at > 0 && IsName(snapshot[at - 1])) at--;
                if (!IsName(snapshot[at])) return new SnapshotSpan(snapshot, at, 0);
                var start = at;
                var end = at + 1;
                while (start > 0 && IsName(snapshot[start - 1])) start--;
                while (end < snapshot.Length && IsName(snapshot[end])) end++;
                return new SnapshotSpan(snapshot, start, end - start);
            }

            private static bool IsName(char c) => char.IsLetterOrDigit(c) || c == '_';

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                foreach (var source in _fallback)
                {
                    try { source.Dispose(); } catch { }
                }
                _fallback.Clear();
            }
        }

        private sealed class ArazorNavigableSymbol : INavigableSymbol
        {
            private readonly ArazorNavigation.Target _target;

            public ArazorNavigableSymbol(SnapshotSpan symbolSpan, ArazorNavigation.Target target)
            {
                SymbolSpan = symbolSpan;
                _target = target;
            }

            public SnapshotSpan SymbolSpan { get; }

            public IEnumerable<INavigableRelationship> Relationships
            {
                get { yield return PredefinedNavigableRelationships.Definition; }
            }

            public void Navigate(INavigableRelationship relationship)
            {
                _ = ArazorNavigation.OpenAsync(_target.Path, _target.Line, _target.Character);
            }
        }
    }

    /// <summary>
    /// F12 and the context menu's Go To Definition for C#. Visual Studio's C# navigation is not the simple
    /// VSStd97 command it once was, but the command still comes through the text view's command filters first
    /// (as every extension that takes over F12 uses). Here it waits for Arazor's answer; when the declaration is
    /// in a .arazor file it opens it, otherwise it executes the same command on the next target, which is Roslyn.
    /// </summary>
    [Export(typeof(IVsTextViewCreationListener))]
    [ContentType("csharp")]
    [TextViewRole(PredefinedTextViewRoles.Document)]
    internal sealed class ArazorGoToDefinitionCommandFilterProvider : IVsTextViewCreationListener
    {
        [Import]
        internal IVsEditorAdaptersFactoryService Adapters = null;

        [Import]
        internal ITextDocumentFactoryService Documents = null;

        public void VsTextViewCreated(IVsTextView textViewAdapter)
        {
            IWpfTextView view;
            try
            {
                view = Adapters.GetWpfTextView(textViewAdapter);
            }
            catch (Exception ex)
            {
                ArazorLog.Write("extension.log", "could not attach the Go To Definition filter: " + ex.Message);
                return;
            }
            if (view == null) return;
            var filter = new GoToDefinitionFilter(view, Documents);
            textViewAdapter.AddCommandFilter(filter, out var next);
            filter.Next = next;
        }

        private sealed class GoToDefinitionFilter : IOleCommandTarget
        {
            private readonly IWpfTextView _view;
            private readonly ITextDocumentFactoryService _documents;
            private int _busy;

            public GoToDefinitionFilter(IWpfTextView view, ITextDocumentFactoryService documents)
            {
                _view = view;
                _documents = documents;
            }

            public IOleCommandTarget Next { get; set; }

            public int QueryStatus(ref Guid pguidCmdGroup, uint cCmds, OLECMD[] prgCmds, IntPtr pCmdText)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                return Next?.QueryStatus(ref pguidCmdGroup, cCmds, prgCmds, pCmdText) ?? (int)Microsoft.VisualStudio.OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
            }

            public int Exec(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (pguidCmdGroup == VSConstants.GUID_VSStandardCommandSet97 && nCmdID == (uint)VSConstants.VSStd97CmdID.GotoDefn &&
                    Interlocked.CompareExchange(ref _busy, 1, 0) == 0)
                {
                    // The command is not run here: the answer takes a round trip to the language server. The editor
                    // gets S_OK at once and the navigation happens when the answer is there.
                    _ = RedirectAsync(nCmdID, nCmdexecopt);
                    return VSConstants.S_OK;
                }
                return Next?.Exec(ref pguidCmdGroup, nCmdID, nCmdexecopt, pvaIn, pvaOut)
                    ?? (int)Microsoft.VisualStudio.OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
            }

            private async Task RedirectAsync(uint command, uint executeOption)
            {
                try
                {
                    var snapshot = _view.TextSnapshot;
                    var caret = _view.Caret.Position.BufferPosition;
                    if (caret.Snapshot != snapshot) caret = new SnapshotPoint(snapshot, Math.Min(caret.Position, snapshot.Length));
                    var offset = caret.Position;
                    if (_documents.TryGetTextDocument(_view.TextBuffer, out var document) && document.FilePath != null &&
                        document.FilePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && ArazorLanguageClient.Current?.Rpc != null)
                    {
                        var target = await ArazorNavigation.FindAsync(document.FilePath, snapshot, offset, ArazorNavigation.DefinitionWait, CancellationToken.None).ConfigureAwait(false);
                        if (target != null)
                        {
                            ArazorLog.Write("extension.log", "Go To Definition on a name made from " + System.IO.Path.GetFileName(target.Path) + " -> " + target.Path + ":" + (target.Line + 1));
                            await ArazorNavigation.OpenAsync(target.Path, target.Line, target.Character).ConfigureAwait(false);
                            return;
                        }
                    }
                    await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                    var next = Next;
                    if (next == null || _view.IsClosed) return;
                    var group = VSConstants.GUID_VSStandardCommandSet97;
                    next.Exec(ref group, command, executeOption, IntPtr.Zero, IntPtr.Zero);
                }
                catch (Exception ex)
                {
                    ArazorLog.Write("extension.log", "Go To Definition in C# with Arazor failed: " + ex);
                    try
                    {
                        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                        var next = Next;
                        if (next != null && !_view.IsClosed)
                        {
                            var group = VSConstants.GUID_VSStandardCommandSet97;
                            next.Exec(ref group, command, executeOption, IntPtr.Zero, IntPtr.Zero);
                        }
                    }
                    catch (Exception again)
                    {
                        ArazorLog.Write("extension.log", "Go To Definition in C# could not be handed back: " + again.Message);
                    }
                }
                finally
                {
                    Volatile.Write(ref _busy, 0);
                }
            }
        }
    }
}
