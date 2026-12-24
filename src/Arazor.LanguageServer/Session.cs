using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Arazor.Generator;
using Arazor.LanguageServer.Projects;
using Microsoft.CodeAnalysis;

namespace Arazor.LanguageServer;

/// <summary>
/// One thing wrong with a document, and the part of the document it belongs to. What Arazor finds in the file is
/// an error; what the C# compiler finds in the class made of it is an error or a warning, as the build has it.
/// </summary>
public sealed record DocumentDiagnostic(string Id, string Message, TextRange Range, MessageKind Severity = MessageKind.Error);

public sealed record DocumentDiagnostics(string Path, int Version, IReadOnlyList<DocumentDiagnostic> Diagnostics);

public enum MessageKind { Error, Warning, Info }

/// <summary>Something the user should know about loading their project, shown by the editor as a message.</summary>
public sealed record ServerMessage(MessageKind Kind, string Text);

public sealed record HoverResult(string Markdown, TextRange Range);

/// <summary>
/// One thing that can be written where the cursor is. <see cref="Kind"/> is what the Language Server Protocol counts
/// a completion item as (1 text … 25 type parameter), passed on to the editor as it is. <see cref="Text"/> goes in
/// place of <see cref="Range"/>; when <see cref="Snippet"/> is true it is a snippet, whose <c>$1</c> is where the
/// cursor is put and <c>$0</c> where it goes from there.
/// </summary>
public sealed record CompletionItem(string Label, int Kind, string? Detail, string? Documentation, string SortText, string Text, bool Snippet, TextRange Range)
{
    /// <summary>
    /// True of an attribute written with its value, where the cursor is put inside the quotes and the value is picked
    /// from a list: the editor asks for completion again at once, which is that list (<see cref="SuggestValueCommand"/>).
    /// </summary>
    public bool Suggest { get; init; }

    /// <summary>
    /// What else is written in the document when the item is chosen, each at its own place and none where the item's own text
    /// goes: the <c>@using</c> line a type not in scope is imported with, or the ";" of a <c>@using</c> line being written.
    /// Empty when the item is only its own text.
    /// </summary>
    public IReadOnlyList<TextChange> Additional { get; init; } = [];

    /// <summary>
    /// How the session knows an item of C#, for when the editor asks what it is about (<see cref="ArazorSession.DescribeCompletionAsync"/>):
    /// the list comes without it. Null of an item that is said whole.
    /// </summary>
    public CompletionKey? Key { get; init; }
}

public sealed class ArazorSessionOptions
{
    /// <summary>False leaves the reporting of errors to whoever else reports them (the C# extension, for instance).</summary>
    public bool Diagnostics { get; set; } = true;

    /// <summary>
    /// False has what is declared in a referenced assembly said to be nowhere (<see cref="Metadata"/>): for an editor that
    /// cannot show the documents the service provides. Reading a type out of its assembly takes a moment, and is not
    /// spent then.
    /// </summary>
    public bool MetadataDocuments { get; set; } = true;
}

/// <summary>
/// The language service without any editor in it. The editor adapters (one per protocol) keep their open documents
/// in step with it and get diagnostics, hovers, completions, definitions and messages back; tests drive it as directly.
///
/// Diagnostics come in two steps. The file that changed is parsed at once (a millisecond or two), so a broken
/// tag is underlined before anything else is known. The full answer needs the project, so that attributes can be
/// checked against real types, and so that the C# the user wrote can be compiled with them: it arrives when the
/// snapshot of the project has been made again, and covers every open document of the project, because one file's
/// change may be about another file's component.
/// </summary>
public sealed class ArazorSession : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(150);
    /// <summary>How long a hover, or the marks under the cursor, waits for what changed to be looked at: no one asked for them.</summary>
    private static readonly TimeSpan SettleTimeout = TimeSpan.FromSeconds(2);
    /// <summary>
    /// How long what is asked for by name — a definition, the references, a renaming — waits for the same. Loading a
    /// project takes longer than a hover is worth waiting for, and this was asked for.
    /// </summary>
    private static readonly TimeSpan AskedTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Typed after one of these, an editor asks for completion at once rather than when asked to.</summary>
    public static readonly IReadOnlyList<string> CompletionTriggers = new[] { "<", "@", ".", "=", "\"", "'", " ", "(" };

    /// <summary>
    /// The command an item with <see cref="CompletionItem.Suggest"/> comes with, for the editor to run once the
    /// item is written. The editor's extension knows it by this name; it does what asking for completion does.
    /// </summary>
    public const string SuggestValueCommand = "arazor.suggestValue";

    private readonly IProjectLoader _loader;
    private readonly Action<string>? _log;
    private readonly object _gate = new();
    private readonly Dictionary<string, DocumentText> _documents = new(Paths.Comparison);
    /// <summary>Under <see cref="_gate"/>: documents that were opened for one question only, whose diagnostics are not to be shown.</summary>
    private readonly HashSet<string> _quiet = new(Paths.Comparison);
    private readonly Dictionary<string, ProjectState?> _projectOfDocument = new(Paths.Comparison);
    private readonly Dictionary<string, ProjectState> _projects = new(Paths.Comparison);
    private readonly HashSet<ProjectState> _dirty = new();
    private readonly SemaphoreSlim _wake = new(0);
    // A hover, a completion and a definition read the binder, whose caches are not for two threads at once.
    private readonly SemaphoreSlim _answers = new(1, 1);
    // The C# text one question carries (DefinitionInCSharpAsync) is opened and put back one question at a time.
    private readonly SemaphoreSlim _temporary = new(1, 1);
    /// <summary>Under <see cref="_answers"/>: what a document is answered from, one per open document.</summary>
    private readonly Dictionary<string, Looked> _looked = new(Paths.Comparison);
    private readonly Dictionary<string, int> _numbers = new(Paths.Comparison); // a document → its number
    private readonly List<string> _numbered = []; // a number → the document
    private readonly SnapshotBuilder _builder = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly Task _loop;
    private TaskCompletionSource _settled = Settled(true);
    private CancellationTokenSource? _building;
    private long _changes;
    private bool _diagnostics = true;
    private volatile bool _metadataDocuments = true;

    private sealed class ProjectState(string path)
    {
        public string Path { get; } = path;
        public ProjectSnapshot? Snapshot { get; set; }
        public MarkupSnapshot? Markup { get; set; }

        /// <summary>True when something that says what the project contains changed since it was loaded.</summary>
        public bool Stale { get; set; }

        /// <summary>True once the project was looked at to the end, be it what it found or none: no answer waits for it after that.</summary>
        public bool Looked { get; set; }

        /// <summary>
        /// True once a name was asked of it across projects: from then on every .arazor file of it is compiled, open or not,
        /// so that a name is found in all of them.
        /// </summary>
        public bool Whole { get; set; }
        public string? Failure { get; set; }
        public bool SaidNoArazor { get; set; }

        /// <summary>The last reason given for not asking the C# compiler about the project: another is told, the same one is not again.</summary>
        public string? SaidCSharpSilent { get; set; }
    }

    public event Action<DocumentDiagnostics>? Diagnostics;

    public event Action<ServerMessage>? Message;

    /// <summary>What the service is busy with (loading a project takes seconds), or null when it is not.</summary>
    public event Action<string?>? Status;

    public ArazorSession(IProjectLoader loader, ArazorSessionOptions? options = null, Action<string>? log = null)
    {
        _loader = loader;
        _log = log;
        if (options != null)
        {
            _diagnostics = options.Diagnostics;
            _metadataDocuments = options.MetadataDocuments;
        }
        _loop = Task.Run(LoopAsync);
    }

    /// <summary>
    /// Follows a change in the editor's settings. What was published stays in the editor until something replaces
    /// it, so turning diagnostics off takes back what is shown, and turning them on has everything looked at again.
    /// </summary>
    public void Configure(ArazorSessionOptions options)
    {
        (string Path, int Version)[] open;
        lock (_gate)
        {
            _metadataDocuments = options.MetadataDocuments;
            if (_diagnostics == options.Diagnostics) return;
            _diagnostics = options.Diagnostics;
            open = _documents.Select(pair => (pair.Key, pair.Value.Version)).ToArray();
        }
        foreach (var document in open)
        {
            if (options.Diagnostics) Changed(document.Path);
            else Raise(new DocumentDiagnostics(document.Path, document.Version, Array.Empty<DocumentDiagnostic>()));
        }
    }

    public void DidOpen(string path, string text, int version = -1)
    {
        path = Normalize(path);
        lock (_gate)
        {
            _documents[path] = DocumentText.Create(text, version);
            // The file may have been opened where there was no project to find before, or a different one.
            _projectOfDocument.Remove(path);
        }
        Changed(path);
    }

    public void DidChange(string path, int version, IReadOnlyList<TextChange> changes)
    {
        path = Normalize(path);
        lock (_gate)
        {
            if (!_documents.TryGetValue(path, out var document)) return;
            foreach (var change in changes) document = document.Apply(change, version);
            _documents[path] = document;
        }
        Changed(path);
    }

    public void DidClose(string path)
    {
        path = Normalize(path);
        ProjectState? project;
        lock (_gate)
        {
            if (!_documents.Remove(path)) return;
            project = ProjectOf(path);
            _looked.Remove(path);
        }
        Raise(new DocumentDiagnostics(path, -1, Array.Empty<DocumentDiagnostic>()));
        if (project == null) return;
        lock (_gate)
        {
            // Closed, the file is what is on disk from now on.
            _dirty.Add(project);
            Touch();
        }
    }

    /// <summary>Files changed on disk: a project file, a C# file, another .arazor file.</summary>
    public void FilesChanged(IEnumerable<string> paths)
    {
        var projects = new HashSet<ProjectState>();
        var everything = false;
        lock (_gate)
        {
            foreach (var raw in paths)
            {
                string path;
                try
                {
                    path = Normalize(raw);
                }
                catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException)
                {
                    continue;
                }
                // The copy the editor has of an open document is ahead of the disk; it changes through DidChange.
                if (_documents.ContainsKey(path)) continue;
                if (IsProjectInput(path))
                {
                    everything = true;
                }
                else if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".arazor", StringComparison.OrdinalIgnoreCase))
                {
                    projects.UnionWith(_projects.Values.Where(state => state.Snapshot?.Contains(path) == true));
                    // Made since the project was loaded: what it contains is no longer what it was loaded as. (What the
                    // build makes in obj and bin is not the project's.)
                    if (!path.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin"))
                    foreach (var state in _projects.Values)
                    {
                        if (state.Snapshot?.Contains(path) != true || state.Snapshot.Sources.Contains(path, Paths.Comparison) || state.Snapshot.MarkupFiles.Contains(path, Paths.Comparison)) continue;
                        if (File.Exists(path))
                        {
                            state.Stale = true;
                            projects.Add(state);
                        }
                    }
                }
            }
            if (!everything && projects.Count == 0) return;
            if (everything)
            {
                // A project file can change what any of them references.
                foreach (var state in _projects.Values)
                {
                    state.Stale = true;
                    projects.Add(state);
                }
                _projectOfDocument.Clear();
            }
            _dirty.UnionWith(projects);
            Touch();
        }
    }

    public async Task<HoverResult?> HoverAsync(string path, TextPosition position, CancellationToken cancellation = default)
    {
        path = Normalize(path);
        if (IsCSharpDocument(path))
        {
            if (await SettledCSharpAsync(path, SettleTimeout, cancellation).ConfigureAwait(false) is not { } document) return null;
            await _answers.WaitAsync(cancellation).ConfigureAwait(false);
            try
            {
                return CSharpDocuments.Hover(document.Markup, document.Document, path, document.Document.OffsetAt(position));
            }
            finally
            {
                _answers.Release();
            }
        }
        if (await SettledAsync(path, cancellation).ConfigureAwait(false) is not { } looked) return null;
        await _answers.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            return Hover.At(looked.Markup, looked.File, looked.Document, looked.Document.OffsetAt(position));
        }
        finally
        {
            _answers.Release();
        }
    }

    /// <summary>
    /// What takes away what is said of a range of a document, as an editor asks next to what is underlined there: the fixes
    /// the diagnostics in it came with (<see cref="CodeActions"/>). What the parser says of the text as it is now is
    /// always there; what the project's compiler says is there where the project was looked at in time for it. Null
    /// where the document is not open.
    /// </summary>
    public async Task<IReadOnlyList<CodeAction>?> CodeActionsAsync(string path, TextRange range, CancellationToken cancellation = default)
    {
        path = Normalize(path);
        DocumentText? document;
        ProjectState? project;
        string? rootNamespace;
        lock (_gate)
        {
            if (!_documents.TryGetValue(path, out document)) return null;
            project = ProjectOf(path);
            rootNamespace = project?.Snapshot?.Options.RootNamespace;
        }
        IReadOnlyList<ArzDiagnostic> said = ArzFile.Parse(path, document.Text, rootNamespace).Diagnostics;
        if (project != null && await SettledAsync(path, AskedTimeout, cancellation).ConfigureAwait(false) is { } looked)
            said = said.Concat(looked.Markup.Output(path)?.Diagnostics ?? Array.Empty<ArzDiagnostic>()).ToArray();
        await _answers.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            var actions = CodeActions.In(said, document, range).ToList();
            // A type the C# compiler cannot find in a view: offer the @using line of a type of that name, when the
            // project references one. The compiler already said where the name is; the names are the project's.
            if (path.EndsWith(".arazor", StringComparison.OrdinalIgnoreCase) &&
                project != null && await SettledAsync(path, AskedTimeout, cancellation).ConfigureAwait(false) is { } known &&
                (known.Markup.Compiled ?? known.Markup.UserCompilation) is { } compiled)
            {
                var text = document.Text;
                var lineEnd = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
                var from = document.OffsetAt(range.Start);
                var to = document.OffsetAt(range.End);
                var offered = new HashSet<string>(StringComparer.Ordinal);
                foreach (var diagnostic in known.Markup.CSharpOf(path))
                {
                    if (diagnostic.Id is not ("CS0246" or "CS0103") || diagnostic.Offset < 0 || diagnostic.Offset + diagnostic.Length > text.Length) continue;
                    if (diagnostic.Offset + diagnostic.Length < from || diagnostic.Offset > to) continue;
                    var name = text.Substring(diagnostic.Offset, diagnostic.Length).Trim();
                    if (name.Length == 0 || !name.All(ch => char.IsLetterOrDigit(ch) || ch == '_') || char.IsDigit(name[0])) continue;
                    foreach (var ns in CSharpCompletion.NamespacesWithType(compiled, name))
                    {
                        if (!offered.Add(ns)) continue;
                        var (at, head, tail) = Usings.WhereATypeIsImported(text, lineEnd);
                        actions.Add(new CodeAction("添加 " + head + ns, CodeActions.QuickFix,
                            new[] { (document.RangeOf(at, 0), head + ns + tail) },
                            new DocumentDiagnostic(diagnostic.Id, diagnostic.Message, document.RangeOf(diagnostic.Offset, diagnostic.Length),
                                diagnostic.Severity == DiagnosticSeverity.Warning ? MessageKind.Warning : MessageKind.Error)));
                    }
                }
            }
            return actions;
        }
        finally
        {
            _answers.Release();
        }
    }

    /// <summary>
    /// The document with its whitespace made even (<see cref="Formatting"/>): a change for each line that is not as it
    /// should be, in the whole document or — where a range is given — in the lines it touches, each as it would be in the
    /// whole. Null where the document is not open; empty where all is as it should be.
    /// </summary>
    public async Task<IReadOnlyList<TextChange>?> FormatAsync(string path, TextRange? range, int tabSize, bool spaces, CancellationToken cancellation = default)
    {
        path = Normalize(path);
        DocumentText? document;
        string? rootNamespace;
        lock (_gate)
        {
            if (!_documents.TryGetValue(path, out document)) return null;
            rootNamespace = ProjectOf(path)?.Snapshot?.Options.RootNamespace;
        }
        var edits = await Formatting.EditsAsync(document, ArzFile.Parse(path, document.Text, rootNamespace).Document, tabSize, spaces, cancellation).ConfigureAwait(false);
        var changes = new List<TextChange>();
        foreach (var edit in edits)
        {
            // The lines without their breaks, from the start of the first to the end of the last: leading whitespace included,
            // as the indentation replaces it.
            var lines = new TextRange(new TextPosition(edit.From, 0), document.PositionAt(document.LineEnd(edit.To)));
            if (range is { } within && (Before(lines.End, within.Start) || Before(within.End, lines.Start))) continue;
            changes.Add(new TextChange(lines, edit.Text));
        }
        return changes;

        static bool Before(TextPosition a, TextPosition b) => a.Line < b.Line || (a.Line == b.Line && a.Character < b.Character);
    }

    /// <summary>
    /// Where what is at a position is declared: in the project's own files, or in a document the service provides for what
    /// a referenced assembly declares. Null where nothing is said: no project, nothing found there, or the document
    /// changed since it was looked at.
    /// </summary>
    public async Task<IReadOnlyList<DefinitionPlace>?> DefinitionAsync(string path, TextPosition position, CancellationToken cancellation = default)
    {
        path = Normalize(path);
        if (IsCSharpDocument(path))
        {
            if (await SettledCSharpAsync(path, AskedTimeout, cancellation).ConfigureAwait(false) is not { } document) return null;
            var others = await RelatedAsync(document.Markup, cancellation).ConfigureAwait(false);
            await _answers.WaitAsync(cancellation).ConfigureAwait(false);
            try
            {
                return CSharpDocuments.Definition(document.Markup, document.Document, path, document.Document.OffsetAt(position), _metadataDocuments, others);
            }
            finally
            {
                _answers.Release();
            }
        }
        if (await SettledAsync(path, AskedTimeout, cancellation).ConfigureAwait(false) is not { } looked) return null;
        // A design variable read as var(Name) goes to its declaration in a @theme block of the project.
        if (Theme.At(looked.File, looked.Document.Text, looked.Document.OffsetAt(position)) is { Declaration: false } variable)
        {
            return Theme.Primary(Theme.Declarations(looked.Markup, variable.Name)) is { } declared
                ? [new DefinitionPlace(declared.File.Path, DocumentText.Create(declared.File.Source).RangeOf(declared.Variable.Offset, declared.Variable.Name.Length))]
                : null;
        }
        if (await NameAtAsync(looked, position, cancellation).ConfigureAwait(false) is not { } named) return null;
        return Definition.At(looked.Markup, looked.File, named, _metadataDocuments, await RelatedAsync(looked.Markup, cancellation).ConfigureAwait(false));
    }

    /// <summary>
    /// Where the name at a position in a C# document is declared, for an editor that asks with the text it has and
    /// does not keep the document open in this session (the Visual Studio extension's Ctrl+Click and F12 in C#:
    /// its language client is attached to .arazor documents only). The text is held open quietly for the question
    /// when the project has not been looked at with it: no diagnostics are shown for it and what was open before is
    /// put back afterwards. Null where nothing is said.
    /// </summary>
    public async Task<IReadOnlyList<DefinitionPlace>?> DefinitionInCSharpAsync(string path, string text, TextPosition position, CancellationToken cancellation = default)
    {
        path = Normalize(path);
        if (!IsCSharpDocument(path)) return null;
        var document = DocumentText.Create(text);
        await _temporary.WaitAsync(cancellation).ConfigureAwait(false);
        var opened = false;
        DocumentText? previous = null;
        try
        {
            // The project may already have been looked at with exactly this text: answer without opening anything.
            if (await DefinitionInAsync(path, document, position, AskedTimeout, cancellation).ConfigureAwait(false) is { } known) return known;

            lock (_gate)
            {
                _documents.TryGetValue(path, out previous);
                _quiet.Add(path);
                _documents[path] = document;
                _projectOfDocument.Remove(path);
            }
            opened = true;
            Changed(path);
            return await DefinitionInAsync(path, document, position, AskedTimeout, cancellation).ConfigureAwait(false);
        }
        finally
        {
            if (opened)
            {
                lock (_gate)
                {
                    if (previous != null) _documents[path] = previous;
                    else _documents.Remove(path);
                    _quiet.Remove(path);
                    _projectOfDocument.Remove(path);
                }
                Changed(path);
            }
            _temporary.Release();
        }
    }

    /// <summary>A definition in a C# document of the project, once the snapshot has the text given.</summary>
    private async Task<IReadOnlyList<DefinitionPlace>?> DefinitionInAsync(string path, DocumentText document, TextPosition position, TimeSpan wait,
        CancellationToken cancellation)
    {
        ProjectState? project;
        lock (_gate) project = ProjectOf(path);
        if (project == null) return null;
        await WhenSettledAsync(cancellation, DateTimeOffset.UtcNow + wait).ConfigureAwait(false);
        MarkupSnapshot? markup;
        lock (_gate) markup = project.Markup;
        if (markup == null) return null;
        var compilation = markup.Compiled ?? markup.UserCompilation;
        var tree = compilation.SyntaxTrees.FirstOrDefault(candidate => Paths.Comparison.Equals(candidate.FilePath, path));
        if (tree == null || tree.GetText().ToString() != document.Text) return null;
        var others = await RelatedAsync(markup, cancellation).ConfigureAwait(false);
        await _answers.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            // No document made of a referenced assembly: the caller is looking for a place in a .arazor file, and
            // decompiling a type it is not (FluentTheme, say) would only be in the way of the C# service's own answer.
            return CSharpDocuments.Definition(markup, document, path, document.OffsetAt(position), false, others);
        }
        finally
        {
            _answers.Release();
        }
    }

    /// <summary>
    /// The other projects the editor has loaded that this one is bound to — it references them, or they reference it —
    /// so that a name is asked of all of them. A project is looked at whole for it (every .arazor file compiled, open or
    /// not), and stays so: what is asked of one project is asked of all it is bound to, from then on.
    /// </summary>
    private async Task<IReadOnlyList<MarkupSnapshot>> RelatedAsync(MarkupSnapshot current, CancellationToken cancellation)
    {
        var asked = false;
        lock (_gate)
        {
            foreach (var state in _projects.Values)
            {
                if (state.Markup == null || ReferenceEquals(state.Markup, current) || !Bound(current.Project, state.Markup.Project)) continue;
                if (state.Whole && state.Markup.Compiled != null) continue;
                state.Whole = true;
                _dirty.Add(state);
                asked = true;
            }
            // What this one references by its project file, and the editor has not opened anything of yet: loaded for this.
            foreach (var referenced in current.Project.ProjectReferences)
            {
                if (!_projects.TryGetValue(referenced, out var state)) _projects[referenced] = state = new ProjectState(referenced);
                if (ReferenceEquals(state.Markup, current) || (state.Whole && state.Markup?.Compiled != null)) continue;
                state.Whole = true;
                _dirty.Add(state);
                asked = true;
            }
            if (asked) Touch();
        }
        if (asked) await WhenSettledAsync(cancellation, DateTimeOffset.UtcNow + AskedTimeout).ConfigureAwait(false);
        lock (_gate)
        {
            return [.. _projects.Values.Where(state => state.Whole && state.Markup?.Compiled is { } markup && !ReferenceEquals(markup, current)).Select(state => state.Markup!)];
        }
    }

    /// <summary>
    /// Whether two projects are bound to each other: what the build makes of one is among what the other references. Where
    /// the build did not say where it makes a project's assembly, an assembly in the project's folder is taken for it.
    /// </summary>
    private static bool Bound(ProjectSnapshot one, ProjectSnapshot other)
        => Points(one.References, other) || Points(other.References, one) ||
           one.ProjectReferences.Contains(other.Path, Paths.Comparison) || other.ProjectReferences.Contains(one.Path, Paths.Comparison);

    private static bool Points(IReadOnlyList<string> references, ProjectSnapshot project)
        => references.Any(reference => project.OutputAssembly is { } output && Paths.Comparison.Equals(reference, output)) ||
           references.Any(reference => reference.StartsWith(project.Directory, Paths.Start));

    /// <summary>
    /// The name at a position (<see cref="Naming.At"/>). What the file was bound to is read under <see cref="_answers"/>:
    /// the rest of the answer does not need it.
    /// </summary>
    private async Task<Named?> NameAtAsync((MarkupSnapshot Markup, ArzFile File, DocumentText Document) looked, TextPosition position, CancellationToken cancellation)
    {
        await _answers.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            return Naming.At(looked.Markup, looked.File, looked.Document.Text, looked.Document.OffsetAt(position));
        }
        finally
        {
            _answers.Release();
        }
    }

    /// <summary>
    /// The signatures of the call the cursor is in the arguments of — in an expression, in the <c>@code</c> block of a
    /// view, or in a C# file — and the parameter the cursor is in. Null where the cursor is in no argument list.
    /// </summary>
    /// <summary>
    /// The outline of a document — the blocks, rules and members of a view, the declarations of a C# file — or null
    /// where nothing of it was read.
    /// </summary>
    public async Task<IReadOnlyList<DocumentSymbolItem>?> DocumentSymbolsAsync(string path, CancellationToken cancellation = default)
    {
        path = Normalize(path);
        if (IsCSharpDocument(path))
        {
            if (await SettledCSharpAsync(path, SettleTimeout, cancellation).ConfigureAwait(false) is not { } document) return null;
            return Outline.InCSharp(document.Document.Text);
        }
        if (await SettledAsync(path, cancellation).ConfigureAwait(false) is not { } looked) return null;
        // From what is written alone: it does not wait for the compiler, and it is the same while the file does not compile.
        return Outline.InView(looked.Document.Text, looked.File, Path.GetFileName(path));
    }

    public async Task<SignatureHelpResult?> SignatureHelpAsync(string path, TextPosition position, CancellationToken cancellation = default)
    {
        path = Normalize(path);
        if (IsCSharpDocument(path))
        {
            if (await SettledCSharpAsync(path, SettleTimeout, cancellation).ConfigureAwait(false) is not { } document) return null;
            await _answers.WaitAsync(cancellation).ConfigureAwait(false);
            try
            {
                return CSharpDocuments.Signatures(document.Markup, document.Document, path, document.Document.OffsetAt(position));
            }
            finally
            {
                _answers.Release();
            }
        }
        if (await SettledAsync(path, cancellation).ConfigureAwait(false) is not { } looked) return null;
        if (looked.Markup.Compiled is not { } compiled || looked.Markup.TreeOf(path) is not { } tree || looked.Markup.Output(path) is not { } output) return null;
        await _answers.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            var offset = looked.Document.OffsetAt(position);
            // In a piece of the user's C#: the same characters in the tree the class of the file was made into. The end of a
            // piece is still in it: that is where a "(" just typed is. Only what begins in the piece is the user's: around it
            // the generated code calls things too.
            foreach (var fragment in output.Fragments)
            {
                if (offset < fragment.Source || offset > fragment.Source + fragment.Length) continue;
                return Signatures.At(compiled, tree, fragment.Start + offset - fragment.Source, fragment.Start, fragment.Start + fragment.Length);
            }
            return null;
        }
        finally
        {
            _answers.Release();
        }
    }

    /// <summary>
    /// The text of a document the service provides (<see cref="DefinitionPlace.Provided"/>), by its address. Reading a
    /// type out of an assembly takes a moment the first time; it is kept from then on. Null where the address is not one
    /// of this service's.
    /// </summary>
    public Task<string?> MetadataTextAsync(string address, CancellationToken cancellation = default)
    {
        // The project the address was made for says what the assemblies refer to, and what a namespace holds.
        MarkupSnapshot? markup = null;
        if (Metadata.Value(address, "project") is { } project)
        {
            try
            {
                project = Normalize(project);
                lock (_gate) markup = _projects.TryGetValue(project, out var state) ? state.Markup : null;
            }
            catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException)
            {
                // An address that does not name a file: what can be read of it is.
            }
        }
        return Task.Run(() => Metadata.Text(address, markup), cancellation);
    }

    /// <summary>
    /// Every place the name at a position is written: in its project, and in the other projects the editor has loaded
    /// that it is bound to (<see cref="References"/>), its declaration among them or not. Null where nothing is said: no
    /// project, or the name names nothing the compiler knows.
    /// </summary>
    public async Task<IReadOnlyList<ReferencePlace>?> ReferencesAsync(string path, TextPosition position, bool includeDeclaration, CancellationToken cancellation = default)
    {
        path = Normalize(path);
        var uses = await UsesAtAsync(path, position, cancellation, acrossProjects: true).ConfigureAwait(false);
        if (uses == null) return null;
        var textOf = Texts();
        return [.. uses.Where(use => includeDeclaration || !use.Declaration).Select(use => Placed(use, textOf)).OfType<ReferencePlace>()];
    }

    /// <summary>
    /// Every place the name at a position is written in the file it is asked of — a view or a C# file — for the editor to
    /// mark while the cursor is on it. The first line of a component's file is not a name, and is not among them.
    /// </summary>
    public async Task<IReadOnlyList<TextRange>?> HighlightsAsync(string path, TextPosition position, CancellationToken cancellation = default)
    {
        path = Normalize(path);
        var uses = await UsesAtAsync(path, position, cancellation, acrossProjects: false).ConfigureAwait(false);
        if (uses == null) return null;
        var textOf = Texts();
        return [.. uses.Where(use => use.Length > 0 && Paths.Comparison.Equals(use.Path, path)).Select(use => Placed(use, textOf)).OfType<ReferencePlace>().Select(place => place.Range).Distinct()];
    }

    /// <summary>
    /// Where the name at a position is written — in a view or in a C# file — in its project and, asked so, in the other
    /// projects the editor has loaded that it is bound to. Null where nothing is said of it.
    /// </summary>
    private async Task<IReadOnlyList<Use>?> UsesAtAsync(string path, TextPosition position, CancellationToken cancellation, bool acrossProjects)
    {
        if (!IsCSharpDocument(path))
        {
            if (await SettledAsync(path, AskedTimeout, cancellation).ConfigureAwait(false) is not { } looked) return null;
            return await UsesAsync(looked, position, cancellation, acrossProjects).ConfigureAwait(false);
        }
        if (await SettledCSharpAsync(path, AskedTimeout, cancellation).ConfigureAwait(false) is not { } document) return null;
        var others = await RelatedAsync(document.Markup, cancellation).ConfigureAwait(false);
        await _answers.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            return CSharpDocuments.At(document.Markup, document.Document, path, document.Document.OffsetAt(position)) is { } point
                ? await References.Of(document.Markup, ArzFile.None, CSharpDocuments.NamedAt(point), cancellation, others).ConfigureAwait(false)
                : null;
        }
        finally
        {
            _answers.Release();
        }
    }

    /// <summary>
    /// What renaming the name at a position would type over (<see cref="Rename.Spot"/>): null where there is no name
    /// there. <see cref="RenameRefused"/> where there is one that is not to be renamed, and why.
    /// </summary>
    public async Task<RenameSpot?> PrepareRenameAsync(string path, TextPosition position, CancellationToken cancellation = default)
    {
        path = Normalize(path);
        if (await NameAtAsync(path, position, cancellation).ConfigureAwait(false) is not { } named) return null;
        return Rename.Spot(named.Markup, named.Named, named.Text);
    }

    /// <summary>
    /// What renaming the name at a position comes to: in the project, and in the other projects the editor has loaded that
    /// it is bound to (<see cref="Rename.To"/>). Null where there is no name there. <see cref="RenameRefused"/> where it is
    /// not to be renamed, and why: nothing is changed then.
    /// </summary>
    public async Task<RenameEdits?> RenameAsync(string path, TextPosition position, string newName, CancellationToken cancellation = default)
    {
        path = Normalize(path);
        var others = await RelatedAsync(path, cancellation).ConfigureAwait(false);
        if (await NameAtAsync(path, position, cancellation).ConfigureAwait(false) is not { } named) return null;
        var edits = await Rename.To(named.Markup, named.File, named.Named, newName, Texts(), cancellation, others).ConfigureAwait(false);
        // The editor is told to rename the files: from here on the document is the file it goes to.
        foreach (var renamed in edits.Renamed) Renamed(renamed.From, renamed.To);
        return edits;
    }

    /// <summary>
    /// What renaming a .arazor file's name comes to (<see cref="Rename.FileRenamed"/>): the component is named as its
    /// file is, so its tags are renamed with it. Asked before the editor renames the file; the file is taken to be
    /// renamed then, come what may. Null where the project is not loaded in time, or the file is not a component of it.
    /// </summary>
    public async Task<RenameEdits?> FileRenamedAsync(string oldPath, string newPath, CancellationToken cancellation = default)
    {
        oldPath = Normalize(oldPath);
        newPath = Normalize(newPath);
        if (!oldPath.EndsWith(".arazor", StringComparison.OrdinalIgnoreCase) || !newPath.EndsWith(".arazor", StringComparison.OrdinalIgnoreCase)) return null;
        if (await LoadedAsync(oldPath, cancellation).ConfigureAwait(false) is not { } state) return null;
        RenameEdits? edits = null;
        await _answers.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            MarkupSnapshot? markup;
            lock (_gate) markup = state.Markup;
            if (markup != null && await Rename.FileRenamed(markup, oldPath, newPath, cancellation).ConfigureAwait(false) is { } uses)
                edits = new RenameEdits(Rename.Edits(uses, _ => Emitter.ToIdentifier(Path.GetFileName(newPath)[..^".arazor".Length]), Texts()), []);
        }
        finally
        {
            _answers.Release();
        }
        Renamed(oldPath, newPath);
        return edits;
    }

    /// <summary>
    /// The project a file is in, once it has looked at it with the file as it is now. A file that is not in what the
    /// project was loaded as — made after that, and never open — is only known once the project is loaded again, which
    /// takes seconds: it is waited for here, but not for ever. A file the project has is not looked at again for.
    /// </summary>
    private async Task<ProjectState?> LoadedAsync(string path, CancellationToken cancellation)
    {
        ProjectState? state;
        lock (_gate) state = ProjectOf(path);
        if (state == null) return null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            // Where the project has the file, only what is being looked at already is waited for — renaming a file in the
            // editor is to be over in a moment. Where it has it not — made after the project was loaded, or known by
            // another name since a renaming — the project is loaded again first.
            lock (_gate)
            {
                if (state.Markup?.File(path) == null)
                {
                    state.Stale = true;
                    _dirty.Add(state);
                    Touch();
                }
            }
            await WhenSettledAsync(cancellation, DateTimeOffset.UtcNow + TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            MarkupSnapshot? markup;
            lock (_gate) markup = state.Markup;
            // It was looked at from what there was when it was asked for, which may be from before a rename of this very file.
            if (markup?.File(path) != null) break;
        }
        return state;
    }

    /// <summary>
    /// A file was renamed: what the editor has open of it is open under its new name from now on, the project knows
    /// the file by that name, and everything is looked at again.
    /// </summary>
    private void Renamed(string oldPath, string newPath)
    {
        ProjectState? project;
        lock (_gate)
        {
            if (_documents.TryGetValue(oldPath, out var document))
            {
                _documents.Remove(oldPath);
                _documents[newPath] = document;
            }
            _projectOfDocument.Remove(oldPath);
            _projectOfDocument.Remove(newPath);
            _looked.Remove(oldPath);
            project = ProjectOf(newPath) ?? ProjectOf(oldPath);
            if (project?.Snapshot is { } snapshot)
            {
                project.Snapshot = snapshot.Renamed(oldPath, newPath);
                _dirty.Add(project);
            }
            Touch();
        }
    }

    /// <summary>The editor's number of an open document, or -1 where it is not open.</summary>
    public int VersionOf(string path)
    {
        path = Normalize(path);
        lock (_gate) return _documents.TryGetValue(path, out var open) ? open.Version : -1;
    }

    /// <summary>
    /// Where the name at a position is written in the project, once everything that was changed has been looked at. The
    /// binder is asked for the markup of every file of the project, so it is under <see cref="_answers"/> like every
    /// other question put to it.
    /// </summary>
    private async Task<IReadOnlyList<Use>?> UsesAsync((MarkupSnapshot Markup, ArzFile File, DocumentText Document) looked, TextPosition position, CancellationToken cancellation,
        bool acrossProjects = false)
    {
        // Asked of the other projects too, before the binder is held: making a project whole takes a moment, and nothing waits on that.
        var others = acrossProjects ? await RelatedAsync(looked.Markup, cancellation).ConfigureAwait(false) : null;
        await _answers.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            return Naming.At(looked.Markup, looked.File, looked.Document.Text, looked.Document.OffsetAt(position)) is { } named
                ? await References.Of(looked.Markup, looked.File, named, cancellation, others).ConfigureAwait(false)
                : null;
        }
        finally
        {
            _answers.Release();
        }
    }

    /// <summary>The name at a position of a document, a view or a C# file, with what answers for it; null where there is none.</summary>
    private async Task<(MarkupSnapshot Markup, ArzFile File, string Text, Named Named)?> NameAtAsync(string path, TextPosition position, CancellationToken cancellation)
    {
        if (!IsCSharpDocument(path))
        {
            if (await SettledAsync(path, AskedTimeout, cancellation).ConfigureAwait(false) is not { } looked) return null;
            await _answers.WaitAsync(cancellation).ConfigureAwait(false);
            try
            {
                return Naming.At(looked.Markup, looked.File, looked.Document.Text, looked.Document.OffsetAt(position)) is { } named
                    ? (looked.Markup, looked.File, looked.Document.Text, named)
                    : null;
            }
            finally
            {
                _answers.Release();
            }
        }
        if (await SettledCSharpAsync(path, AskedTimeout, cancellation).ConfigureAwait(false) is not { } document) return null;
        await _answers.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            return CSharpDocuments.At(document.Markup, document.Document, path, document.Document.OffsetAt(position)) is { } point
                ? (document.Markup, ArzFile.None, document.Document.Text, CSharpDocuments.NamedAt(point))
                : null;
        }
        finally
        {
            _answers.Release();
        }
    }

    /// <summary>The other projects bound to the one a document is of (<see cref="RelatedAsync(MarkupSnapshot, CancellationToken)"/>), or none where it is not loaded in time.</summary>
    private async Task<IReadOnlyList<MarkupSnapshot>> RelatedAsync(string path, CancellationToken cancellation)
    {
        MarkupSnapshot? current = null;
        lock (_gate) current = _projects.Values.FirstOrDefault(state => state.Markup != null && state.Snapshot?.Contains(path) == true)?.Markup;
        return current == null ? [] : await RelatedAsync(current, cancellation).ConfigureAwait(false);
    }

    /// <summary>
    /// The text of a file of the project as it is to show a place in and to change it: what the editor has where it is
    /// open, else what is on disk — read once for however many places are in it. Null where it cannot be read.
    /// </summary>
    private Func<string, string?> Texts()
    {
        var texts = new Dictionary<string, string?>(Paths.Comparison);
        return path =>
        {
            lock (texts)
            {
                if (texts.TryGetValue(path, out var known)) return known;
            }
            string? text;
            lock (_gate) text = _documents.TryGetValue(path, out var open) ? open.Text : null;
            if (text == null)
            {
                try
                {
                    text = File.Exists(path) ? File.ReadAllText(path) : null;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A file that cannot be read now has no places to show.
                }
            }
            lock (texts) texts[path] = text;
            return text;
        };
    }

    /// <summary>A place as an editor counts it. Null where the file is not there, or the place is not in it.</summary>
    private static ReferencePlace? Placed(Use use, Func<string, string?> textOf)
    {
        if (textOf(use.Path) is not { } text || use.Offset + use.Length > text.Length) return null;
        return new ReferencePlace(use.Path, DocumentText.Create(text).RangeOf(use.Offset, use.Length), use.Declaration);
    }

    /// <summary>
    /// What a document is answered from, once everything that was changed has been looked at: the snapshot of its
    /// project and the document as the snapshot has it. Null where there is none: no project, or the document changed
    /// since (the next round looks at it).
    /// </summary>
    private Task<(MarkupSnapshot Markup, ArzFile File, DocumentText Document)?> SettledAsync(string path, CancellationToken cancellation)
        => SettledAsync(path, SettleTimeout, cancellation);

    private static bool IsCSharpDocument(string path) => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A C# document of the project, once the project was looked at and its tree has the text the editor has.
    /// Unlike a .arazor document it has no markup file; the tree in the compilation is what says where names are.
    /// </summary>
    private async Task<(MarkupSnapshot Markup, DocumentText Document)?> SettledCSharpAsync(
        string path, TimeSpan wait, CancellationToken cancellation)
    {
        DocumentText? document;
        ProjectState? project;
        lock (_gate)
        {
            if (!_documents.TryGetValue(path, out document)) return null;
            project = ProjectOf(path);
        }
        if (document == null || project == null) return null;

        await WhenSettledAsync(cancellation, DateTimeOffset.UtcNow + wait).ConfigureAwait(false);
        MarkupSnapshot? markup;
        lock (_gate) markup = project.Markup;
        if (markup == null) return null;
        var compilation = markup.Compiled ?? markup.UserCompilation;
        var tree = compilation.SyntaxTrees.FirstOrDefault(candidate => Paths.Comparison.Equals(candidate.FilePath, path));
        if (tree == null || tree.GetText().ToString() != document.Text) return null;
        return (markup, document);
    }

    /// <summary>As <see cref="SettledAsync(string, CancellationToken)"/>, waiting as long as <paramref name="wait"/> for it.</summary>
    private async Task<(MarkupSnapshot Markup, ArzFile File, DocumentText Document)?> SettledAsync(string path, TimeSpan wait, CancellationToken cancellation)
    {
        DocumentText? document = null;
        ProjectState? project;
        lock (_gate)
        {
            // Out inside the lock: the rest waits, and nothing waits on the lock.
            if (_documents.TryGetValue(path, out var open)) document = open;
            project = ProjectOf(path);
        }
        if (document == null || project == null) return null;

        // The answer has to be about the text that is in the editor now, and types only come with the project.
        await WhenSettledAsync(cancellation, DateTimeOffset.UtcNow + wait).ConfigureAwait(false);
        MarkupSnapshot? markup;
        lock (_gate) markup = project.Markup;
        if (markup?.File(path) is not { } file || file.Source != document.Text) return null;
        return (markup, file, document);
    }

    /// <summary>
    /// What can be written at a position. It is read off the text as it is, so that it is answered in the middle of
    /// a tag; the types are the ones the project was last bound with. The first answer for a project waits for it to
    /// be bound, for a couple of seconds at most, as a hover does. The ones after do not wait: what a project binds
    /// changes far more slowly than the text does, and nothing is more in the way of writing than a second's pause.
    /// A name or a value of the markup's is offered where one is written. The C# the user writes — after an "@", in
    /// an expression, in <c>@code</c> — is offered where nothing of the markup's is (<see cref="CSharpCompletion"/>),
    /// and needs what the C# compiler made of the project: without it nothing is offered there.
    /// Null where nothing is written.
    /// </summary>
    public async Task<IReadOnlyList<CompletionItem>?> CompleteAsync(string path, TextPosition position, CancellationToken cancellation = default)
    {
        path = Normalize(path);
        // A C# file of the project: what can be written there is offered as it is in the @code of a component, from the
        // compilation that has the file as the editor has it.
        if (IsCSharpDocument(path))
        {
            if (await SettledCSharpAsync(path, SettleTimeout, cancellation).ConfigureAwait(false) is not { } file) return null;
            await _answers.WaitAsync(cancellation).ConfigureAwait(false);
            try
            {
                var items = CSharpCompletion.InDocument(file.Markup.Compiled ?? file.Markup.UserCompilation, path, file.Document,
                    file.Document.OffsetAt(position), out var fileDescribed, out var fileImported);
                if (!_looked.TryGetValue(path, out var looked)) _looked[path] = looked = new Looked();
                looked.Described = fileDescribed;
                looked.Imported = fileImported;
                return items;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // As below: what cannot be said is not said.
                Log("Completion in " + path + " failed:" + Environment.NewLine + ex);
                return null;
            }
            finally
            {
                _answers.Release();
            }
        }
        DocumentText? document;
        ProjectState? project;
        lock (_gate)
        {
            if (!_documents.TryGetValue(path, out document)) return null;
            project = ProjectOf(path);
        }
        var offset = document.OffsetAt(position);
        var (spot, code) = Spotter.Read(document.Text, offset);
        // What a @using or a @namespace line names is its own kind of list (<see cref="UsingCompletion"/>); the C# the user
        // writes is everything else, and for the value of an attribute only where it is C#.
        var imported = code is { Kind: CodeKind.Using };
        var csharp = code != null && !imported && (spot == null || (spot.Kind == SpotKind.AttributeValue && IsCSharp(spot)));
        if (spot == null && !csharp && !imported) return null;

        MarkupSnapshot? markup = null;
        if (project != null)
        {
            lock (_gate) markup = project.Markup;
            if (markup == null && !project.Looked)
            {
                await WhenSettledAsync(cancellation).ConfigureAwait(false);
                lock (_gate) markup = project.Markup;
            }
        }

        await _answers.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            if (spot != null)
            {
                var (file, binder, cache) = Look(path, document.Text, spot, markup);
                var offered = Completion.At(binder, file, cache, spot, document, markup?.File(path));
                if (offered != null || !csharp) return offered;
            }
            IReadOnlyList<IReadOnlyList<ISymbol>>? described = null;
            IReadOnlyList<string?>? imports = null;
            IReadOnlyList<CompletionItem>? items;
            if (imported)
            {
                // Every item comes with what it is about, there being few: nothing is kept to describe.
                var file = markup?.File(path);
                // What @inherits can name is a component's base or a store's: read of the file as its text is, for the project's
                // last look at it may be from before what makes it the one or the other was written.
                ArzFile? live = null;
                if (file != null && Usings.Typing(document.Text, offset, file.Document?.Root)?.Keyword == "inherits")
                    live = ArzFile.Parse(path, document.Text, markup!.Project.Options.RootNamespace);
                items = markup == null ? null : UsingCompletion.At(markup.Compiled ?? markup.UserCompilation, document, offset, file?.Document?.Root, markup.Compilation.Binder, file, live);
            }
            else
            {
                items = markup == null ? null : CSharpCompletion.At(markup, path, document, offset, code!, out described, out imports);
            }
            if (!_looked.TryGetValue(path, out var looked)) _looked[path] = looked = new Looked();
            looked.Described = described;
            looked.Imported = imports;
            return items;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Asked about a file that is being written. What cannot be said is not said; the rest is.
            Log("Completion in " + path + " failed:" + Environment.NewLine + ex);
            return null;
        }
        finally
        {
            _answers.Release();
        }
    }

    /// <summary>
    /// True of the value of an attribute that is C#: an expression, which begins with an "@", or the name of something
    /// of the project — a handler, what a binding is bound to, a key, a control that is handed to a field.
    /// </summary>
    private static bool IsCSharp(Spot spot)
        => spot.Prefix.Contains('@') || spot.Attribute is string name && (name.StartsWith("@on", StringComparison.Ordinal) || name.StartsWith("@bind", StringComparison.Ordinal) || name is "@ref" or "@key");

    /// <summary>
    /// What an item of C# is about, for the editor that shows one of them: its documentation, which the list came
    /// without. Null for an item that is not known any more, another list having been asked for since.
    /// </summary>
    public async Task<string?> DescribeCompletionAsync(CompletionKey key, CancellationToken cancellation = default)
    {
        var path = Normalize(key.Path);
        await _answers.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            return _looked.TryGetValue(path, out var looked) && looked.Described is { } described && key.Number >= 0 && key.Number < described.Count
                ? CSharpCompletion.Describe(described[key.Number], looked.Imported is { } imported && key.Number < imported.Count ? imported[key.Number] : null)
                : null;
        }
        finally
        {
            _answers.Release();
        }
    }

    /// <summary>
    /// The number a document is told by in what goes to the editor: a list of completion says its document in every
    /// one of its thousand items, where the path would be said a thousand times. A document has the same number for as
    /// long as the server runs, and no other has it.
    /// </summary>
    public int NumberOf(string path)
    {
        path = Normalize(path);
        lock (_gate)
        {
            if (!_numbers.TryGetValue(path, out var number))
            {
                number = _numbered.Count;
                _numbered.Add(path);
                _numbers[path] = number;
            }
            return number;
        }
    }

    /// <summary>The path a document was told by (<see cref="NumberOf"/>), or null for a number nothing was told by.</summary>
    public string? PathOf(int number)
    {
        lock (_gate) return number >= 0 && number < _numbered.Count ? _numbered[number] : null;
    }

    /// <summary>Resolves when everything that was changed has been looked at, or after a couple of seconds.</summary>
    public Task WhenSettledAsync(CancellationToken cancellation = default) => WhenSettledAsync(cancellation, DateTimeOffset.UtcNow + SettleTimeout);

    /// <summary>
    /// Resolves when everything that was changed has been looked at, or at <paramref name="until"/>, whichever comes
    /// first. Given up on — the token cancelled — it stops at once, and says so by the exception. What is waited for is
    /// taken again when it is given up on because something else changed (<see cref="Touch"/>): then what came of that
    /// is waited for, and not the moment when this would have given up.
    /// </summary>
    private async Task WhenSettledAsync(CancellationToken cancellation, DateTimeOffset until)
    {
        while (true)
        {
            Task settled;
            lock (_gate) settled = _settled.Task;
            if (!settled.IsCanceled)
            {
                var left = until - DateTimeOffset.UtcNow;
                if (settled.IsCompleted || left <= TimeSpan.Zero) return;
                var waiting = Task.Delay(left, cancellation);
                await Task.WhenAny(settled, waiting).ConfigureAwait(false);
                if (!settled.IsCompleted)
                {
                    // The moment came, or the question was given up on: the waiting says which.
                    await waiting.ConfigureAwait(false);
                    return;
                }
            }
        }
    }

    public void Dispose()
    {
        _stopping.Cancel();
        try
        {
            _loop.GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is OperationCanceledException or AggregateException)
        {
            // The loop ends by being cancelled.
        }
        _wake.Dispose();
        _answers.Dispose();
        _temporary.Dispose();
        _stopping.Dispose();
    }

    // --- what the editor asks ends here; the work happens on the loop below ---

    private static TaskCompletionSource Settled(bool done)
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (done) source.SetResult();
        return source;
    }

    private static string Normalize(string path) => Path.GetFullPath(path);

    /// <summary>The line a reason is given on: what follows is the detail of the moment.</summary>
    private static string Headline(string why) => why.Split('\n')[0].TrimEnd('\r');

    private static bool IsProjectInput(string path)
    {
        var name = Path.GetFileName(path);
        return name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".props", StringComparison.OrdinalIgnoreCase) ||
               name.EndsWith(".targets", StringComparison.OrdinalIgnoreCase) || name.Equals("project.assets.json", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("global.json", StringComparison.OrdinalIgnoreCase) || name.Equals("nuget.config", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("packages.lock.json", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Under <see cref="_gate"/>: the project a document belongs to, looked for once. Null when there is none.</summary>
    private ProjectState? ProjectOf(string path)
    {
        if (_projectOfDocument.TryGetValue(path, out var known)) return known;
        ProjectState? state = null;
        if (_loader.FindProject(path) is { } projectPath && !_projects.TryGetValue(projectPath, out state))
        {
            _projects[projectPath] = state = new ProjectState(Normalize(projectPath));
        }
        return _projectOfDocument[path] = state;
    }

    private void Changed(string path)
    {
        bool parseOnly;
        lock (_gate)
        {
            var project = ProjectOf(path);
            // Before there is anything bound (or when there never will be), the parse is all there is to show.
            parseOnly = project?.Markup == null;
            if (project != null) _dirty.Add(project);
            Touch();
        }
        if (parseOnly) PublishParse(path);
    }

    /// <summary>Under <see cref="_gate"/>: remembers that something changed and wakes the loop.</summary>
    private void Touch()
    {
        _changes++;
        // What waits to have everything looked at is not to be answered yet: it is told so, and waits for the next.
        _settled.TrySetCanceled();
        _settled = Settled(false);
        _building?.Cancel();
        _wake.Release();
    }

    private async Task LoopAsync()
    {
        try
        {
            while (true)
            {
                await _wake.WaitAsync(_stopping.Token).ConfigureAwait(false);
                // Changes come in bursts (a typed character at a time): start when they stop coming for a moment.
                long seen;
                do
                {
                    seen = Interlocked.Read(ref _changes);
                    await Task.Delay(Debounce, _stopping.Token).ConfigureAwait(false);
                } while (Interlocked.Read(ref _changes) != seen);

                while (NextBatch() is { } batch)
                {
                    try
                    {
                        foreach (var project in batch.Projects)
                        {
                            if (await RebuildAsync(project, batch.Token).ConfigureAwait(false))
                            {
                                lock (_gate) project.Looked = true;
                            }
                        }
                    }
                    finally
                    {
                        SetStatus(null);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Disposed.
        }
        catch (Exception ex)
        {
            Log("The loop of the session ended with an exception:" + Environment.NewLine + ex);
            Raise(new ServerMessage(MessageKind.Error, "Arazor：语言服务内部出错，已停止。" + Environment.NewLine + ex.Message));
        }
    }

    /// <summary>The projects to look at now, or null when none is waiting. Done with being looked at by then.</summary>
    private Batch? NextBatch()
    {
        var loading = false;
        Batch batch;
        lock (_gate)
        {
            if (_dirty.Count == 0)
            {
                _settled.TrySetResult();
                return null;
            }
            var projects = _dirty.ToArray();
            _dirty.Clear();
            _building?.Cancel();
            batch = new Batch(projects, (_building = new CancellationTokenSource()).Token);
            loading = projects.Any(project => project.Stale || project.Snapshot == null);
        }
        if (loading) SetStatus("Arazor：正在加载工程…");
        return batch;
    }

    private sealed record Batch(ProjectState[] Projects, CancellationToken Token);

    /// <returns>False when the work was cancelled because something changed under it: the next batch looks again.</returns>
    private async Task<bool> RebuildAsync(ProjectState state, CancellationToken cancellation)
    {
        var snapshot = state.Snapshot;
        if (snapshot == null || state.Stale)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            ProjectLoadResult loaded;
            try
            {
                loaded = await _loader.LoadAsync(state.Path, cancellation).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                // Whatever went wrong asking about the project, it is the project that could not be loaded; the
                // service goes on (it will be asked again when something changes).
                loaded = ProjectLoadResult.Failed("加载工程时出错：" + ex.Message + "（" + ex.GetType().Name + "）");
            }
            // Said once per load, whether it went or not: a log is read to find out why nothing shows up.
            Log(loaded.Project is { } project
                ? "Loaded " + Path.GetFileName(state.Path) + " in " + watch.ElapsedMilliseconds + " ms: " + project.Sources.Count + " C# files, " + project.MarkupFiles.Count + " .arazor files, " + project.References.Count + " references"
                : "Could not load " + state.Path + ": " + loaded.Error);
            lock (_gate)
            {
                state.Stale = false;
                snapshot = state.Snapshot = loaded.Project;
                if (snapshot == null)
                {
                    // Said once per failure: again when the project is looked at again and fails another way.
                    if (state.Failure != loaded.Error)
                    {
                        state.Failure = loaded.Error;
                        Raise(new ServerMessage(MessageKind.Warning, "Arazor：无法加载工程，只做语法诊断。" + Environment.NewLine + loaded.Error));
                    }
                }
                else
                {
                    state.Failure = null;
                    state.SaidNoArazor = false;
                    state.SaidCSharpSilent = null;
                    if (loaded.Warning != null) Raise(new ServerMessage(MessageKind.Warning, "Arazor：" + loaded.Warning));
                }
            }
            if (snapshot == null)
            {
                // Nothing more can be said than the parse. Say that much, for every open document of the project.
                foreach (var path in OpenDocumentsOf(state)) PublishParse(path);
                return true;
            }
        }

        MarkupSnapshot markup;
        try
        {
            markup = _builder.Build(snapshot, OpenDocumentsOf(snapshot), cancellation, state.Whole);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            Log("Building a snapshot of " + state.Path + " failed:" + Environment.NewLine + ex);
            Raise(new ServerMessage(MessageKind.Error, "Arazor：分析工程时出错：" + ex.Message));
            return true;
        }
        lock (_gate) state.Markup = markup;

        if (!markup.ArazorReferenced && !state.SaidNoArazor)
        {
            state.SaidNoArazor = true;
            Raise(new ServerMessage(MessageKind.Warning, "Arazor：工程 " + Path.GetFileName(state.Path) +
                " 的引用里没有 Arazor.Runtime（工程还没有 restore，或者没有引用 Arazor 的包）。只能检查语法。"));
        }
        // Why the C# of the .arazor files was not checked, when it was not: told by its first line, so that one
        // whose details change from one round to the next is told once.
        if (markup.CSharp.NotAsked is { } notAsked && state.SaidCSharpSilent != Headline(notAsked))
        {
            state.SaidCSharpSilent = Headline(notAsked);
            Raise(new ServerMessage(MessageKind.Warning, "Arazor：" + notAsked));
            Log("The C# of the .arazor files was not checked: " + notAsked.Replace(Environment.NewLine, " "));
        }
        if (markup.CSharp.GeneratorsMilliseconds + markup.CSharp.AskingMilliseconds >= 20)
        {
            Log("C# diagnostics of " + markup.CSharp.Diagnostics.Count + " .arazor files in " + markup.CSharp.AskingMilliseconds +
                " ms (the project's source generators: " + markup.CSharp.GeneratorsMilliseconds + " ms)");
        }
        foreach (var path in OpenDocumentsOf(state)) Publish(markup, path);
        return true;
    }

    /// <summary>
    /// Under <see cref="_answers"/>: the file and the binder to answer for the text of a document, made again when the
    /// project was bound anew or when the directives of the file changed. The binder is the project's, with the
    /// declaration of this file made from the text the editor has: of a file, only what lies before its first tag
    /// says what a name means, and that part is read even while the tag is half written.
    /// </summary>
    private (ArzFile File, ArzBinder? Binder, CompletionCache Cache) Look(string path, string text, Spot spot, MarkupSnapshot? markup)
    {
        var preamble = text.Substring(0, spot.PreambleEnd);
        if (!_looked.TryGetValue(path, out var looked) || !ReferenceEquals(looked.Snapshot, markup) || looked.Preamble != preamble)
        {
            looked = new Looked { Snapshot = markup, Preamble = preamble };
            if (markup?.Compilation.Binder is { } bound)
            {
                var rootNamespace = markup.Project.Options.RootNamespace;
                var file = ArzFile.Parse(path, preamble + "<X />", rootNamespace);
                // A preamble that does not read as far as a comment not closed still has what every file has.
                if (file.Document == null) file = ArzFile.Parse(path, "<X />", rootNamespace);
                looked.File = file;
                looked.Binder = bound.WithDeclaration(new Emitter(file, file.Document!).BuildDeclarations());
            }
            _looked[path] = looked;
        }
        return (looked.File, looked.Binder, looked.Cache);
    }

    /// <summary>What a document was last answered from; the file and the binder are null where there are no types.</summary>
    private sealed class Looked
    {
        public MarkupSnapshot? Snapshot;

        /// <summary>What each item of C# of the last list offered names (<see cref="CompletionItem.Key"/>), to describe it when asked.</summary>
        public IReadOnlyList<IReadOnlyList<ISymbol>>? Described;

        /// <summary>The <c>@using</c> line each of those items writes when chosen, for the types that are not in scope.</summary>
        public IReadOnlyList<string?>? Imported;

        public string Preamble = string.Empty;
        public ArzFile File = ArzFile.None;
        public ArzBinder? Binder;
        public readonly CompletionCache Cache = new();
    }

    private string[] OpenDocumentsOf(ProjectState state)
    {
        lock (_gate)
        {
            return _documents.Keys.Where(path => state.Snapshot?.Contains(path) == true).ToArray();
        }
    }

    /// <summary>Under <see cref="_gate"/>: the open documents of a project, with their text.</summary>
    private Dictionary<string, string> OpenDocumentsOf(ProjectSnapshot project)
        => _documents.Where(pair => project.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value.Text, Paths.Comparison);

    /// <summary>The open document at a path when diagnostics are wanted, with the root namespace of its project.</summary>
    private (DocumentText Document, string? RootNamespace)? OpenDocument(string path)
    {
        lock (_gate)
        {
            if (!_diagnostics || _quiet.Contains(path) || !_documents.TryGetValue(path, out var document)) return null;
            return (document, ProjectOf(path)?.Snapshot?.Options.RootNamespace);
        }
    }

    private void PublishParse(string path)
    {
        if (OpenDocument(path) is not { } open) return;
        Raise(ToDiagnostics(open.Document, path, ArzFile.Parse(path, open.Document.Text, open.RootNamespace).Diagnostics));
    }

    /// <summary>
    /// What Arazor found in the file and what the C# compiler found in the class made of it, in one answer: told
    /// apart, nothing would blink between the one and the other on every change.
    /// </summary>
    private void Publish(MarkupSnapshot markup, string path)
    {
        if (OpenDocument(path) is not { } open) return;
        var document = open.Document;
        var diagnostics = (markup.Output(path)?.Diagnostics ?? Array.Empty<ArzDiagnostic>()).Select(diagnostic => Said(document, diagnostic)).ToList();
        // The compiler says exactly which characters it is about.
        diagnostics.AddRange(markup.CSharpOf(path).Select(diagnostic =>
            new DocumentDiagnostic(diagnostic.Id, diagnostic.Message, document.RangeOf(diagnostic.Offset, diagnostic.Length), diagnostic.Kind)));
        Raise(new DocumentDiagnostics(path, document.Version, diagnostics));
    }

    private static DocumentDiagnostics ToDiagnostics(DocumentText document, string path, IReadOnlyList<ArzDiagnostic> diagnostics)
        => new(path, document.Version, diagnostics.Select(diagnostic => Said(document, diagnostic)).ToList());

    /// <summary>What Arazor found in a file: over the characters it is about where it says how many, and a warning where it is one.</summary>
    private static DocumentDiagnostic Said(DocumentText document, ArzDiagnostic diagnostic)
        => new(diagnostic.Id, diagnostic.Message, diagnostic.Length > 1 ? document.RangeOf(diagnostic.Offset, diagnostic.Length) : Ranges.Of(document, diagnostic.Offset),
            diagnostic.IsWarning ? MessageKind.Warning : MessageKind.Error);

    private void SetStatus(string? text) => Guard(() => Status?.Invoke(text));

    private void Raise(DocumentDiagnostics diagnostics) => Guard(() => Diagnostics?.Invoke(diagnostics));

    private void Raise(ServerMessage message) => Guard(() => Message?.Invoke(message));

    /// <summary>What an editor does with what it is told is its business: none of it stops the work here.</summary>
    private void Guard(Action raise)
    {
        try
        {
            raise();
        }
        catch (Exception ex)
        {
            Log("Telling the editor failed:" + Environment.NewLine + ex);
        }
    }

    /// <summary>A line for the log, from the parts of the server that are not the session itself.</summary>
    internal void Trace(string line) => Log(line);

    private void Log(string line)
    {
        try
        {
            _log?.Invoke(DateTime.Now.ToString("HH:mm:ss.fff ") + line);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // A log file that cannot be written is no reason to stop.
        }
    }
}
