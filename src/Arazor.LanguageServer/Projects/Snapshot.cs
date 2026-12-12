using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Arazor.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Arazor.LanguageServer.Projects;

/// <summary>Every .arazor file of one project, compiled together the way the build compiles them.</summary>
internal sealed class MarkupSnapshot
{
    private readonly Dictionary<string, ArzFile> _byPath;

    public MarkupSnapshot(ProjectSnapshot project, IReadOnlyList<ArzFile> files, ArzCompilation compilation, Compilation userCompilation)
    {
        Project = project;
        Files = files;
        Compilation = compilation;
        UserCompilation = userCompilation;
        _byPath = files.ToDictionary(file => file.Path, Paths.Comparison);
    }

    public ProjectSnapshot Project { get; }

    public IReadOnlyList<ArzFile> Files { get; }

    public ArzCompilation Compilation { get; }

    /// <summary>The project's own C#, as the compilation the .arazor files were bound against.</summary>
    public Compilation UserCompilation { get; }

    /// <summary>True when Arazor's runtime is among the references: without it nothing can be bound.</summary>
    public bool ArazorReferenced => UserCompilation.GetTypeByMetadataName("Arazor.Runtime.ArazorComponent") != null;

    public ArzFile? File(string path) => _byPath.TryGetValue(path, out var file) ? file : null;

    public ArzOutput? Output(string path) => Compilation.Outputs.FirstOrDefault(output => Paths.Comparison.Equals(output.File.Path, path));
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

    private ProjectSnapshot? _project;
    private ProjectOptions? _options;
    private List<SyntaxTree> _trees = new();
    private Compilation? _compilation;

    /// <param name="openDocuments">Full path to text, for the files the editor has open in this project.</param>
    public MarkupSnapshot Build(ProjectSnapshot project, IReadOnlyDictionary<string, string> openDocuments, CancellationToken token)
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

        var compilation = CompilationOf(project, token);
        return new MarkupSnapshot(project, files, ArzCompiler.Run(files, compilation, token), compilation);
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

    private Compilation CompilationOf(ProjectSnapshot project, CancellationToken token)
    {
        var options = new CSharpParseOptions(LanguageVersionOf(project.Options.LangVersion), preprocessorSymbols: project.Options.Defines,
            documentationMode: DocumentationMode.Parse);
        var trees = new List<SyntaxTree>(project.Sources.Count);
        foreach (var path in project.Sources)
        {
            token.ThrowIfCancellationRequested();
            if (Tree(path, options) is { } tree) trees.Add(tree);
        }
        // The options have to be seen even by a project without C# files of its own.
        if (trees.Count == 0) trees.Add(CSharpSyntaxTree.ParseText("// This project has no C# of its own; this file only carries the options.", options));

        if (_compilation == null || !ReferenceEquals(_project, project) || _options != project.Options)
        {
            var references = _references.GetValue(project, current => current.References
                .Where(File.Exists)
                .Select(path => MetadataReference.CreateFromFile(path, documentation: XmlDocumentation.For(path))).ToArray());
            _compilation = CSharpCompilation.Create(Path.GetFileNameWithoutExtension(project.Path), trees, references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true,
                    nullableContextOptions: NullableOf(project.Options.Nullable)));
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

    private SyntaxTree? Tree(string path, CSharpParseOptions options)
    {
        if (Read(path) is not { } source) return null;
        if (!_sources.TryGetValue(path, out var cached) || cached.Stamp != source.Stamp)
        {
            _sources[path] = (source.Stamp, CSharpSyntaxTree.ParseText(source.Text, options, path));
        }
        return _sources[path].Tree;
    }

    private static LanguageVersion LanguageVersionOf(string text)
    {
        try
        {
            // The compiler's own reading of the switch: "latest", "preview", "14.0", "default".
            return CSharpCommandLineParser.Default.Parse(new[] { "/langversion:" + text }, string.Empty, string.Empty).ParseOptions.LanguageVersion;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // Something this Roslyn does not know (a newer SDK's name for its newest): the newest there is here.
            return LanguageVersion.Latest;
        }
    }

    private static NullableContextOptions NullableOf(string text) => text switch
    {
        "enable" or "warnings" => NullableContextOptions.Warnings,
        "annotations" => NullableContextOptions.Annotations,
        _ => NullableContextOptions.Disable,
    };
}
