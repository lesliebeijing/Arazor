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
    /// How the session knows an item of C#, for when the editor asks what it is about (<see cref="ArazorSession.DescribeCompletionAsync"/>):
    /// the list comes without it. Null of an item that is said whole.
    /// </summary>
    public CompletionKey? Key { get; init; }
}

public sealed class ArazorSessionOptions
{
    /// <summary>False leaves the reporting of errors to whoever else reports them (the C# extension, for instance).</summary>
    public bool Diagnostics { get; set; } = true;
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
    private static readonly TimeSpan SettleTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Typed after one of these, an editor asks for completion at once rather than when asked to.</summary>
    public static readonly IReadOnlyList<string> CompletionTriggers = new[] { "<", "@", ".", "=", "\"", "'", " " };

    /// <summary>
    /// The command an item with <see cref="CompletionItem.Suggest"/> comes with, for the editor to run once the
    /// item is written. The editor's extension knows it by this name; it does what asking for completion does.
    /// </summary>
    public const string SuggestValueCommand = "arazor.suggestValue";

    private readonly IProjectLoader _loader;
    private readonly Action<string>? _log;
    private readonly object _gate = new();
    private readonly Dictionary<string, DocumentText> _documents = new(Paths.Comparison);
    private readonly Dictionary<string, ProjectState?> _projectOfDocument = new(Paths.Comparison);
    private readonly Dictionary<string, ProjectState> _projects = new(Paths.Comparison);
    private readonly HashSet<ProjectState> _dirty = new();
    private readonly SemaphoreSlim _wake = new(0);
    // A hover, a completion and a definition read the binder, whose caches are not for two threads at once.
    private readonly SemaphoreSlim _answers = new(1, 1);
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

    private sealed class ProjectState(string path)
    {
        public string Path { get; } = path;
        public ProjectSnapshot? Snapshot { get; set; }
        public MarkupSnapshot? Markup { get; set; }

        /// <summary>True when something that says what the project contains changed since it was loaded.</summary>
        public bool Stale { get; set; }

        /// <summary>True once the project was looked at to the end, be it what it found or none: no answer waits for it after that.</summary>
        public bool Looked { get; set; }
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
        if (options != null) _diagnostics = options.Diagnostics;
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
    /// Where what is at a position is declared, in the project's own files. Null where nothing is said: no project,
    /// nothing found there (it is declared in a referenced assembly, say), or the document changed since it was looked at.
    /// </summary>
    public async Task<IReadOnlyList<DefinitionPlace>?> DefinitionAsync(string path, TextPosition position, CancellationToken cancellation = default)
    {
        path = Normalize(path);
        if (await SettledAsync(path, cancellation).ConfigureAwait(false) is not { } looked) return null;
        await _answers.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            return Definition.At(looked.Markup, looked.File, looked.Document, looked.Document.OffsetAt(position));
        }
        finally
        {
            _answers.Release();
        }
    }

    /// <summary>
    /// What a document is answered from, once everything that was changed has been looked at: the snapshot of its
    /// project and the document as the snapshot has it. Null where there is none: no project, or the document changed
    /// since (the next round looks at it).
    /// </summary>
    private async Task<(MarkupSnapshot Markup, ArzFile File, DocumentText Document)?> SettledAsync(string path, CancellationToken cancellation)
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
        await WhenSettledAsync(cancellation).ConfigureAwait(false);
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
        DocumentText? document;
        ProjectState? project;
        lock (_gate)
        {
            if (!_documents.TryGetValue(path, out document)) return null;
            project = ProjectOf(path);
        }
        var offset = document.OffsetAt(position);
        var (spot, code) = Spotter.Read(document.Text, offset);        var csharp = code != null && (spot == null || (spot.Kind == SpotKind.AttributeValue && IsCSharp(spot)));
        if (spot == null && !csharp) return null;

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
                var offered = Completion.At(binder, file, cache, spot, document);
                if (offered != null || !csharp) return offered;
            }
            IReadOnlyList<IReadOnlyList<ISymbol>>? described = null;
            var items = markup == null ? null : CSharpCompletion.At(markup, path, document, offset, code!, out described);            if (!_looked.TryGetValue(path, out var looked)) _looked[path] = looked = new Looked();
            looked.Described = described;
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
                ? CSharpCompletion.Describe(described[key.Number])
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
    public async Task WhenSettledAsync(CancellationToken cancellation = default)
    {
        Task settled;
        lock (_gate) settled = _settled.Task;
        await Task.WhenAny(settled, Task.Delay(SettleTimeout, cancellation)).ConfigureAwait(false);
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
            markup = _builder.Build(snapshot, OpenDocumentsOf(snapshot), cancellation);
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
            if (!_diagnostics || !_documents.TryGetValue(path, out var document)) return null;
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
        var diagnostics = (markup.Output(path)?.Diagnostics ?? Array.Empty<ArzDiagnostic>())
            .Select(diagnostic => new DocumentDiagnostic(diagnostic.Id, diagnostic.Message, Ranges.Of(document, diagnostic.Offset))).ToList();
        // The compiler says exactly which characters it is about.
        diagnostics.AddRange(markup.CSharpOf(path).Select(diagnostic =>
            new DocumentDiagnostic(diagnostic.Id, diagnostic.Message, document.RangeOf(diagnostic.Offset, diagnostic.Length), diagnostic.Kind)));
        Raise(new DocumentDiagnostics(path, document.Version, diagnostics));
    }

    private static DocumentDiagnostics ToDiagnostics(DocumentText document, string path, IReadOnlyList<ArzDiagnostic> diagnostics)
        => new(path, document.Version, diagnostics.Select(diagnostic =>
            new DocumentDiagnostic(diagnostic.Id, diagnostic.Message, Ranges.Of(document, diagnostic.Offset))).ToList());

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
