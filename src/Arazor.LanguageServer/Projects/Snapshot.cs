using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Arazor.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Arazor.LanguageServer.Projects;

/// <summary>One thing the C# compiler said about a .arazor file, and where in the file it belongs.</summary>
internal readonly record struct SourceDiagnostic(string Id, string Message, int Offset, int Length, DiagnosticSeverity Severity)
{
    public MessageKind Kind => Severity switch
    {
        DiagnosticSeverity.Warning => MessageKind.Warning,
        DiagnosticSeverity.Info => MessageKind.Info,
        _ => MessageKind.Error,
    };
}

/// <summary>
/// What asking the C# compiler came to for a project: what it said of each .arazor file that was asked about, or
/// why it was not asked. With what it was asked about, for whatever else is read off the same compilation (where
/// a name is declared, for an editor that is asked to go there): the compilation, and the tree made of each file.
/// Both are null when it was not asked.
/// </summary>
internal sealed record CSharpAnswer(IReadOnlyDictionary<string, IReadOnlyList<SourceDiagnostic>> Diagnostics, string? NotAsked,
    long GeneratorsMilliseconds, long AskingMilliseconds, Compilation? Compiled, IReadOnlyDictionary<string, SyntaxTree> Trees)
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<SourceDiagnostic>> Nothing = new Dictionary<string, IReadOnlyList<SourceDiagnostic>>();
    private static readonly IReadOnlyDictionary<string, SyntaxTree> NoTrees = new Dictionary<string, SyntaxTree>();

    public static CSharpAnswer Silent(string? why) => new(Nothing, why, 0, 0, null, NoTrees);
}

/// <summary>Every .arazor file of one project, compiled together the way the build compiles them.</summary>
internal sealed class MarkupSnapshot
{
    private readonly Dictionary<string, ArzFile> _byPath;
    private readonly Dictionary<SyntaxTree, ArzOutput> _outputOfTree = new();

    public MarkupSnapshot(ProjectSnapshot project, IReadOnlyList<ArzFile> files, ArzCompilation compilation, Compilation userCompilation, CSharpAnswer csharp)
    {
        Project = project;
        Files = files;
        Compilation = compilation;
        UserCompilation = userCompilation;
        CSharp = csharp;
        _byPath = files.ToDictionary(file => file.Path, Paths.Comparison);
        foreach (var output in compilation.Outputs)
        {
            if (csharp.Trees.TryGetValue(output.File.Path, out var tree)) _outputOfTree[tree] = output;
        }
    }

    public ProjectSnapshot Project { get; }

    public IReadOnlyList<ArzFile> Files { get; }

    public ArzCompilation Compilation { get; }

    /// <summary>The project's own C#, as the compilation the .arazor files were bound against.</summary>
    public Compilation UserCompilation { get; }

    /// <summary>What the C# compiler said of the generated class of each file that was asked about.</summary>
    public CSharpAnswer CSharp { get; }

    /// <summary>True when Arazor's runtime is among the references: without it nothing can be bound.</summary>
    public bool ArazorReferenced => UserCompilation.GetTypeByMetadataName("Arazor.Runtime.ArazorComponent") != null;

    public ArzFile? File(string path) => _byPath.TryGetValue(path, out var file) ? file : null;

    public ArzOutput? Output(string path) => Compilation.Outputs.FirstOrDefault(output => Paths.Comparison.Equals(output.File.Path, path));

    /// <summary>
    /// The compilation the C# of the .arazor files was checked in: the project's C#, what its other source generators
    /// make, and the class made of each .arazor file. Null when they were not (<see cref="CSharp.NotAsked"/> says why).
    /// </summary>
    public Compilation? Compiled => CSharp.Compiled;

    /// <summary>The tree the class of a .arazor file was made into in <see cref="Compiled"/>, or null.</summary>
    public SyntaxTree? TreeOf(string path) => CSharp.Trees.TryGetValue(path, out var tree) ? tree : null;

    /// <summary>The .arazor file a tree of <see cref="Compiled"/> was made of, or null for any other tree.</summary>
    public ArzOutput? OutputOf(SyntaxTree tree) => _outputOfTree.TryGetValue(tree, out var output) ? output : null;

    /// <summary>
    /// The .arazor file whose class was made into a tree of that name — the name the generator gives it, "Counter.A7FB8259.g.cs"
    /// — or null for any other tree. For a tree that is not <see cref="Compiled"/>'s own: one parsed anew from the same text.
    /// </summary>
    public ArzOutput? OutputNamed(string hintName) => Compilation.Outputs.FirstOrDefault(output => output.HintName == hintName);

    public IReadOnlyList<SourceDiagnostic> CSharpOf(string path)
        => CSharp.Diagnostics.TryGetValue(path, out var diagnostics) ? diagnostics : Array.Empty<SourceDiagnostic>();
}

/// <summary>
/// Makes snapshots of a project, keeping what does not change from one to the next: parsed files from disk are
/// kept while the file is not touched, C# syntax trees likewise, and a new compilation is derived from the one
/// before so that Roslyn does not bind every file again on every keystroke.
/// </summary>
internal sealed class SnapshotBuilder
{
    private readonly Dictionary<string, (string Stamp, ArzFile File)> _markup = new(Paths.Comparison);
    private readonly Dictionary<string, (string Stamp, SyntaxTree Tree)> _sources = new(Paths.Comparison);
    private readonly ConditionalWeakTable<ProjectSnapshot, MetadataReference[]> _references = new();
    private readonly ConditionalWeakTable<ProjectSnapshot, CSharpCheck> _checks = new();

    private ProjectSnapshot? _project;
    private ProjectOptions? _options;
    private List<SyntaxTree> _trees = new();
    private Compilation? _compilation;

    /// <param name="openDocuments">Full path to text, for the files the editor has open in this project.</param>
    /// <param name="everything">Ask the C# compiler about every .arazor file of the project, not only the open ones.</param>
    public MarkupSnapshot Build(ProjectSnapshot project, IReadOnlyDictionary<string, string> openDocuments, CancellationToken token, bool everything = false)
    {
        var rootNamespace = project.Options.RootNamespace;
        var paths = new SortedSet<string>(project.MarkupFiles, Paths.Comparison);
        // A file that is open is compiled from what the editor has, listed by the project or not.
        foreach (var path in openDocuments.Keys)
        {
            if (path.EndsWith(".arazor", StringComparison.OrdinalIgnoreCase) && project.Contains(path)) paths.Add(path);
        }

        var files = new List<ArzFile>(paths.Count);
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            if (openDocuments.TryGetValue(path, out var text)) files.Add(ArzFile.Parse(path, text, rootNamespace));
            else if (MarkupFromDisk(path, rootNamespace) is { } fromDisk) files.Add(fromDisk);
        }

        var options = OptionsOf(project);
        var compilation = CompilationOf(project, options, openDocuments, token);
        var arz = ArzCompiler.Run(files, compilation, token);
        // Without the types of Arazor the generated code is not what the build compiles; that the project does not
        // reference them is said apart.
        var csharp = arz.Binder == null ? CSharpAnswer.Silent(null)
            : options.TooNew ? CSharpAnswer.Silent("工程 " + Path.GetFileName(project.Path) + " 用的 C#（LangVersion " + project.Options.LangVersion +
                                                    "）比语言服务的编译器认识的更新，.arazor 里的 C# 错误和警告先不报，以免误报。")
            : _checks.GetValue(project, _ => new CSharpCheck()).Ask(project, arz, compilation, options.Parse, everything ? null : openDocuments.Keys, token);
        return new MarkupSnapshot(project, files, arz, compilation, csharp);
    }

    private static string Stamp(FileInfo file) => file.LastWriteTimeUtc.Ticks.ToString("G") + ":" + file.Length.ToString("G");

    private ArzFile? MarkupFromDisk(string path, string rootNamespace)
    {
        if (Read(path) is not { } source) return null;
        if (!_markup.TryGetValue(path, out var cached) || cached.Stamp != source.Stamp || cached.File.RootNamespace != rootNamespace)
            _markup[path] = (source.Stamp, ArzFile.Parse(path, source.Text, rootNamespace));
        return _markup[path].File;
    }

    /// <summary>The text of a file, or null when it is gone. Unreadable text is taken as empty: the build will say so.</summary>
    private static (string Text, string Stamp)? Read(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return null;
            return (File.ReadAllText(path), Stamp(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (string.Empty, "unreadable");
        }
    }

    private Compilation CompilationOf(ProjectSnapshot project, Options options, IReadOnlyDictionary<string, string> openDocuments, CancellationToken token)
    {
        var trees = new List<SyntaxTree>(project.Sources.Count);
        foreach (var path in project.Sources)
        {
            token.ThrowIfCancellationRequested();
            if (Tree(path, options.Parse, openDocuments) is { } tree) trees.Add(tree);
        }
        // The options have to be seen even by a project without C# files of its own.
        if (trees.Count == 0) trees.Add(CSharpSyntaxTree.ParseText("// This project has no C# of its own; this file only carries the options.", options.Parse));

        if (_compilation == null || !ReferenceEquals(_project, project) || _options != project.Options)
        {
            var references = _references.GetValue(project, current => current.References
                .Where(File.Exists)
                .Select(path => MetadataReference.CreateFromFile(path, documentation: XmlDocumentation.For(path))).ToArray());
            _compilation = CSharpCompilation.Create(Path.GetFileNameWithoutExtension(project.Path), trees, references, options.Compilation);
        }
        else
        {
            // Derived from the compilation before it: only the trees that changed are bound again.
            var compilation = _compilation;
            compilation = compilation.RemoveSyntaxTrees(_trees.Where(tree => !trees.Contains(tree)).ToArray());
            _compilation = compilation.AddSyntaxTrees(trees.Where(tree => !_trees.Contains(tree)));
        }
        _project = project;
        _options = project.Options;
        _trees = trees;
        return _compilation;
    }

    private SyntaxTree? Tree(string path, CSharpParseOptions options, IReadOnlyDictionary<string, string> openDocuments)
    {
        string text;
        string stamp;
        if (openDocuments.TryGetValue(path, out var open))
        {
            // A C# file in the editor is ahead of it on disk: hover, definition and the compiler see the text the editor has.
            text = open;
            stamp = "open:" + open.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + open.GetHashCode(StringComparison.Ordinal).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        else if (Read(path) is { } source)
        {
            text = source.Text;
            stamp = source.Stamp;
        }
        else return null;
        if (!_sources.TryGetValue(path, out var cached) || cached.Stamp != stamp)
            _sources[path] = (stamp, CSharpSyntaxTree.ParseText(text, options, path));
        return _sources[path].Tree;
    }

    internal sealed record Options(CSharpParseOptions Parse, CSharpCompilationOptions Compilation, bool TooNew);

    /// <summary>
    /// How the build has the compiler read the C# of the project. For the most part the compiler reads it itself,
    /// from the switches the build passes it: it alone knows which of its warnings a name in NoWarn or
    /// WarningsAsErrors is, and what a wave of warnings has in it. What it does not take is read here as it was
    /// before: the newest language it knows, and every warning on.
    /// </summary>
    internal static Options OptionsOf(ProjectSnapshot project)
    {
        var options = project.Options;
        var (version, tooNew) = LanguageVersionOf(options.LangVersion);
        var switches = new List<string> { "/langversion:" + version.ToDisplayString(), "/warn:" + options.WarningLevel, "/unsafe+" };
        if (options.Nullable is "enable" or "disable" or "annotations" or "warnings") switches.Add("/nullable:" + options.Nullable);
        if (options.Defines.Count > 0) switches.Add("/define:" + string.Join(";", options.Defines));
        if (options.NoWarn.Count > 0) switches.Add("/nowarn:" + string.Join(";", options.NoWarn));
        if (options.TreatWarningsAsErrors) switches.Add("/warnaserror+");
        if (options.WarningsAsErrors.Count > 0) switches.Add("/warnaserror+:" + string.Join(";", options.WarningsAsErrors));
        if (options.WarningsNotAsErrors.Count > 0) switches.Add("/warnaserror-:" + string.Join(";", options.WarningsNotAsErrors));
        try
        {
            // The project file goes in as the one file compiled, for the parser to have what it looks for in a
            // command line: without a file it says so, and nothing would be read.
            var read = CSharpCommandLineParser.Default.Parse([.. switches, project.Path], project.Directory, string.Empty);
            if (!read.Errors.Any(error => error.Severity == DiagnosticSeverity.Error))
            {
                return new Options(
                    read.ParseOptions.WithDocumentationMode(options.DocumentationFile ? DocumentationMode.Diagnose : DocumentationMode.Parse),
                    read.CompilationOptions.WithOutputKind(OutputKind.DynamicallyLinkedLibrary), tooNew);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // Below.
        }
        // Something in what the project says that this compiler does not take: the warnings are as they come then.
        return new Options(new CSharpParseOptions(version, preprocessorSymbols: options.Defines, documentationMode: DocumentationMode.Parse),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableOf(options.Nullable)), tooNew);
    }

    /// <summary>The major version of the newest C# this compiler knows by name ("latest" and "preview" are not versions to it, but settings).</summary>
    private static readonly int NewestMajor = Enum.GetValues<LanguageVersion>().Where(version => version.ToString().StartsWith("CSharp", StringComparison.Ordinal))
        .Select(version => (int)version / 100).Max();

    private static (LanguageVersion Version, bool TooNew) LanguageVersionOf(string text)
    {
        try
        {
            // A version beyond the newest this compiler knows is written as a number too.
            if (Version.TryParse(text, out var asked) && asked.Major > NewestMajor) return (LanguageVersion.Latest, true);
            // The compiler's own reading of the switch: "latest", "preview", "14.0", "default".
            return (CSharpCommandLineParser.Default.Parse(new[] { "/langversion:" + text }, string.Empty, string.Empty).ParseOptions.LanguageVersion, false);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // Something this compiler does not know (a newer SDK's name for its newest): the newest there is here.
            return (LanguageVersion.Latest, true);
        }
    }

    private static NullableContextOptions NullableOf(string text) => text switch
    {
        "enable" or "warnings" => NullableContextOptions.Warnings,
        "annotations" => NullableContextOptions.Annotations,
        _ => NullableContextOptions.Disable,
    };
}

/// <summary>
/// Asks the C# compiler about the class that is made of each .arazor file of a project, over one compilation of
/// all that the project compiles: its C#, what its other source generators make (<see cref="Generators"/>), and
/// what Arazor makes of its .arazor files. It is kept from one round to the next, so that a change to one file
/// has nothing bound again but that file: a tree whose text is the same as in the round before is the tree from
/// before.
/// </summary>
internal sealed class CSharpCheck
{
    private Generators? _generators;
    private string? _unloadable;
    private Compilation? _compiled;
    private Dictionary<string, (string Source, SyntaxTree Tree)> _generated = new(Paths.Comparison);
    private readonly List<(string Text, SyntaxTree Tree)> _made = [];

    /// <param name="asked">The .arazor files to ask about, or null for all of them.</param>
    public CSharpAnswer Ask(ProjectSnapshot project, ArzCompilation arz, Compilation user, CSharpParseOptions parse, IEnumerable<string>? asked, CancellationToken token)
    {
        var wantedPaths = asked == null ? null : new HashSet<string>(asked, Paths.Comparison);
        var watch = Stopwatch.StartNew();
        _generators ??= Generators.Load(project, parse, out _unloadable);
        // What the user is told has two lines: the first says what is not done, and is the same however the details
        // differ; the second says why, in the words of what failed.
        var projectFile = Path.GetFileName(project.Path);
        if (_unloadable != null)
        {
            return CSharpAnswer.Silent("工程 " + projectFile + " 里有源生成器没能在语言服务里加载，.arazor 里的 C# 错误和警告先不报，以免误报。" +
                                       Environment.NewLine + _unloadable);
        }
        ImmutableArray<SyntaxTree> made;
        try
        {
            made = _generators.Run(user, token);
        }
        catch (Generators.GeneratorFailure ex)
        {
            return CSharpAnswer.Silent("工程 " + projectFile + " 里有源生成器运行出错（" + ex.Codes + "），.arazor 里的 C# 错误和警告先不报，以免误报。" +
                                       Environment.NewLine + ex.Message);
        }
        var generators = watch.ElapsedMilliseconds;

        var all = new List<SyntaxTree>(user.SyntaxTrees);
        for (var i = 0; i < made.Length; i++)
        {
            var text = made[i].GetText().ToString();
            if (i >= _made.Count || _made[i].Text != text)
            {
                while (_made.Count <= i) _made.Add((string.Empty, null!));
                _made[i] = (text, made[i]);
            }
            all.Add(_made[i].Tree);
        }
        // What Arazor makes, a tree for each file: the one from before where the file did not change.
        var generated = new Dictionary<string, (string Source, SyntaxTree Tree)>(Paths.Comparison);
        var ours = new Dictionary<string, SyntaxTree>(Paths.Comparison);
        foreach (var output in arz.Outputs)
        {
            token.ThrowIfCancellationRequested();
            if (output.Source == null) continue;
            if (!_generated.TryGetValue(output.File.Path, out var had) || had.Source != output.Source)
                had = (output.Source, CSharpSyntaxTree.ParseText(output.Source, parse, output.HintName ?? ""));
            generated[output.File.Path] = had;
            ours[output.File.Path] = had.Tree;
            all.Add(had.Tree);
        }
        _generated = generated;

        // Derived from the compilation before it: only the trees that are not the same are bound again.
        var wanted = all.ToHashSet();
        var compiled = _compiled;
        if (compiled == null) compiled = user.AddSyntaxTrees(all.Where(tree => !user.SyntaxTrees.Contains(tree)));
        else
        {
            var before = compiled.SyntaxTrees;
            compiled = compiled.RemoveSyntaxTrees(before.Where(tree => !wanted.Contains(tree))).AddSyntaxTrees(all.Where(tree => !before.Contains(tree)));
        }
        _compiled = compiled;

        watch.Restart();
        var diagnostics = new Dictionary<string, IReadOnlyList<SourceDiagnostic>>(Paths.Comparison);
        foreach (var output in arz.Outputs)
        {
            token.ThrowIfCancellationRequested();
            if (output.Source == null || (wantedPaths != null && !wantedPaths.Contains(output.File.Path))) continue;
            diagnostics[output.File.Path] = Of(output, ours[output.File.Path], compiled);
        }
        return new CSharpAnswer(diagnostics, null, generators, watch.ElapsedMilliseconds, compiled, ours);
    }

    private static IReadOnlyList<SourceDiagnostic> Of(ArzOutput output, SyntaxTree tree, Compilation compiled)
    {
        // Made from the name tables after something went wrong inside the generator: not what the build compiles.
        if (output.Diagnostics.Any(diagnostic => diagnostic.Id == "ARZ0999")) return [];
        var model = compiled.GetSemanticModel(tree);
        var seen = new HashSet<(string, TextSpan)>();
        var places = new HashSet<(string, int, int)>();
        var list = new List<SourceDiagnostic>();
        // What did not parse, then what did not bind. Only what is said of this file, and only errors and warnings:
        // the rest (info, hidden) is for a list in an IDE.
        foreach (var diagnostic in tree.GetDiagnostics().Concat(model.GetDiagnostics()))
        {
            if (diagnostic.Severity is not (DiagnosticSeverity.Error or DiagnosticSeverity.Warning) || diagnostic.IsSuppressed) continue;
            if (diagnostic.Location.SourceTree != tree || !seen.Add((diagnostic.Id, diagnostic.Location.SourceSpan))) continue;
            if (SourceMap.Translate(diagnostic.Location.SourceSpan, output.Fragments) is not { } where) continue;
            // One piece of the user's C# can be in the generated text more than once (a binding reads it and writes
            // it): said once, where it is written.
            if (!places.Add((diagnostic.Id, where.Offset, where.Length))) continue;
            list.Add(new SourceDiagnostic(diagnostic.Id, diagnostic.GetMessage(), where.Offset, where.Length, diagnostic.Severity));
        }
        return list;
    }
}
