using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Arazor.Generator;
using Arazor.LanguageServer.Projects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;

namespace Arazor.LanguageServer;

/// <summary>
/// Where a name is written in the project: the file, the offset it starts at, and how many characters it is. The first
/// line of a component's file is where a component is "declared": its class is named nowhere in it, the file is it.
/// <see cref="Markup"/> says what a name in the markup is: what is to be written anew in its place depends on it.
/// </summary>
internal readonly record struct Use(string Path, int Offset, int Length, bool Declaration = false)
{
    public MarkupName? Markup { get; init; }
}

/// <summary>
/// The project as Roslyn's own search looks through it (<see cref="SymbolFinder"/>): a Solution made of the compilation
/// the C# of the .arazor files was checked in, one per snapshot of the project. A symbol is of one compilation: what
/// the compiler bound a name to there is found again in the compilation of this one, by the tokens it was read off and
/// by the id the compiler gives a declaration (<see cref="Naming.In"/>).
///
/// What the search finds is said where the file has it: in a .arazor file by the emitter's map, and only where a name
/// is the user's own from its first character to its last — what is made here around the user's C# is not written
/// where it could be written anew.
/// </summary>
internal sealed class Searched
{
    private static readonly ConditionalWeakTable<MarkupSnapshot, Pending> Kept = new();

    private readonly MarkupSnapshot _markup;
    private readonly Dictionary<string, SyntaxTree> _trees;
    private readonly HashSet<string> _sources;

    private Searched(MarkupSnapshot markup, Solution solution, Compilation compilation)
    {
        _markup = markup;
        _sources = [.. markup.Project.Sources];
        Solution = solution;
        Compilation = compilation;
        _trees = compilation.SyntaxTrees.Where(tree => !string.IsNullOrEmpty(tree.FilePath)).GroupBy(tree => tree.FilePath!, Paths.Comparison)
            .ToDictionary(group => group.Key, group => group.First(), Paths.Comparison);
    }

    /// <summary>What the search looks through. Its project is the one compilation was made of, whole.</summary>
    public Solution Solution { get; }

    /// <summary>The compilation of that project: the one symbols are of that are looked for.</summary>
    public Compilation Compilation { get; }

    /// <summary>The search for a snapshot of a project: made the first time it is asked for, and kept as long as the snapshot is.</summary>
    public static Task<Searched> Find(MarkupSnapshot markup, CancellationToken cancellation)
    {
        var pending = Kept.GetValue(markup, static _ => new Pending());
        lock (pending)
        {
            if (!pending.Started)
            {
                pending.Started = true;
                _ = Make(markup, pending);
            }
        }
        return pending.Done.Task.WaitAsync(cancellation);
    }

    private sealed class Pending
    {
        public readonly TaskCompletionSource<Searched> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Started;
    }

    private static async Task Make(MarkupSnapshot markup, Pending pending)
    {
        try
        {
            pending.Done.SetResult(await Build(markup).ConfigureAwait(false));
        }
        catch (Exception ex)
        {
            // Said to whoever asked; the snapshot is made anew before this is asked of it again, most likely.
            pending.Done.SetException(ex);
        }
    }

    private static async Task<Searched> Build(MarkupSnapshot markup)
    {
        var compiled = markup.Compiled ?? throw new InvalidOperationException("The C# of the project was not compiled.");
        var workspace = new AdhocWorkspace();
        var id = ProjectId.CreateNewId();
        var options = compiled.SyntaxTrees.Select(tree => tree.Options).OfType<CSharpParseOptions>().FirstOrDefault() ?? CSharpParseOptions.Default;
        var solution = workspace.CurrentSolution.AddProject(ProjectInfo.Create(id, VersionStamp.Create(), "Project", compiled.AssemblyName ?? "Project", LanguageNames.CSharp,
            compilationOptions: compiled.Options,
            parseOptions: options,
            documents: compiled.SyntaxTrees.Select((tree, index) => DocumentInfo.Create(DocumentId.CreateNewId(id), tree.FilePath ?? "Made" + index + ".cs",
                loader: TextLoader.From(TextAndVersion.Create(tree.GetText(), VersionStamp.Create(), tree.FilePath)), filePath: tree.FilePath)),
            metadataReferences: compiled.ExternalReferences.ToArray()));
        workspace.TryApplyChanges(solution);
        var project = workspace.CurrentSolution.GetProject(id)!;
        return new Searched(markup, workspace.CurrentSolution, (await project.GetCompilationAsync().ConfigureAwait(false))!);
    }

    /// <summary>
    /// What a name names, as this compilation knows it: every symbol the name stands for — the item of a @foreach is the
    /// parameter of two lambdas where it has a key. What has no id (a local, a parameter) is read off the tokens it is
    /// known by in the tree it was found in, which is the same tree here.
    /// </summary>
    public IReadOnlyList<ISymbol> Of(Named named)
    {
        if (named.Tree != null && named.Tokens.Count > 0)
        {
            var symbols = new List<ISymbol>();
            if (_trees.TryGetValue(named.Tree.FilePath ?? string.Empty, out var tree))
            {
                var model = Compilation.GetSemanticModel(tree);
                var root = tree.GetRoot();
                foreach (var token in named.Tokens)
                {
                    var same = root.FindToken(token.SpanStart);
                    if (same.Span != token.Span) continue;
                    if (Naming.WhatNames(model, same) is { } known && !symbols.Contains(known, SymbolEqualityComparer.Default)) symbols.Add(known);
                }
            }
            return symbols;
        }
        var symbol = named.Imported ?? named.Symbol;
        if (symbol == null) return [];
        // A namespace is found by its name: the compiler's id is not asked of one that only assemblies declare.
        if (symbol is INamespaceSymbol namedNs && Usings.Named(Compilation, namedNs.ToDisplayString()) is INamespaceSymbol foundNs) return [foundNs];
        var found = Naming.In(Compilation, symbol);
        if (found == null) return [];
        // Not found by its id: found by where it is declared, if it is declared anywhere.
        if (ReferenceEquals(found, symbol) && symbol.Locations.Length > 0)
        {
            foreach (var location in symbol.Locations)
            {
                if (location.SourceTree is not { } declared || !_trees.TryGetValue(declared.FilePath ?? string.Empty, out var tree)) continue;
                var token = tree.GetRoot().FindToken(location.SourceSpan.Start);
                if (Naming.WhatNames(Compilation.GetSemanticModel(tree), token) is { } again) return [again];
            }
        }
        return [found];
    }

    /// <summary>
    /// Every place the project writes a symbol, as the compiler's own search finds them: object initializers, nameof,
    /// attributes and constructors alike. What is declared in a referenced assembly, made by another source generator,
    /// or made here in the code around the user's C#, is in no place the editor could write: it is left out.
    /// </summary>
    public async Task<List<Use>> UsesOf(ISymbol symbol, CancellationToken cancellation)
    {
        var uses = new List<Use>();
        foreach (var referenced in await SymbolFinder.FindReferencesAsync(symbol, Solution, cancellationToken: cancellation).ConfigureAwait(false))
        {
            // The search says the accessors of a property or of an event with it. They are declared as the "get" and the
            // "set" of its declaration, which are no places of the name: the property's own places are where it is written.
            if (referenced.Definition is IMethodSymbol { MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet or MethodKind.EventAdd or MethodKind.EventRemove }) continue;
            foreach (var location in referenced.Definition.Locations)
            {
                if (Place(location, true) is { } use) uses.Add(use);
            }
            foreach (var reference in referenced.Locations)
            {
                // What the compiler writes for the user (a Dispose at the end of a foreach) is nowhere to be read.
                if (reference.IsImplicit || reference.IsCandidateLocation) continue;
                if (Place(reference.Location, false) is { } use) uses.Add(use);
            }
        }
        return uses;
    }

    /// <summary>
    /// Where a place the compiler names is in a file. In a .arazor file by the emitter's map, and only a span that is
    /// one piece of the user's C# whole: a name that is to be written anew is the user's from its first character to
    /// its last. In the project's C# by the offset the compiler counts; what has no file on disk is in none.
    /// </summary>
    private Use? Place(Location location, bool declaration)
    {
        if (location.SourceTree is not { } tree || string.IsNullOrEmpty(tree.FilePath)) return null;
        // The trees here are the solution's own, parsed anew from the same text: which file a tree was made of is said by its path.
        if ((_markup.Output(tree.FilePath) ?? _markup.OutputNamed(tree.FilePath)) is { } output)
        {
            return SourceMap.Within(location.SourceSpan, output.Fragments) is { } where ? new Use(output.File.Path, where.Offset, where.Length, declaration) : null;
        }
        if (!_sources.Contains(tree.FilePath) || !System.IO.File.Exists(tree.FilePath)) return null;
        var span = location.SourceSpan;
        return new Use(tree.FilePath, span.Start, span.Length, declaration);
    }
}
