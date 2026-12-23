using System;
using System.Collections.Generic;
using System.Linq;
using Arazor.Generator;
using Arazor.LanguageServer.Projects;
using Microsoft.CodeAnalysis;

namespace Arazor.LanguageServer;

/// <summary>
/// Where something is declared: the file, and the characters of its name in it. <see cref="Path"/> is the address of a
/// document the server provides instead (<see cref="Provided"/>) for what is declared in a referenced assembly.
/// </summary>
public sealed record DefinitionPlace(string Path, TextRange Range)
{
    /// <summary>
    /// True of a document the server provides: the source of a type of a referenced assembly, as it is decompiled, or what
    /// a namespace holds. <see cref="Path"/> is its address then, not a file; the editor's extension answers for it.
    /// </summary>
    public bool Provided => Path.StartsWith(Metadata.Scheme + ":", StringComparison.Ordinal);
}

/// <summary>
/// Where what the cursor is on is declared (<see cref="Naming.At"/> says what that is). A tag or an attribute is
/// answered from what the file was bound to, as a hover is. A name in the C# the user wrote is answered by the
/// compiler, from the compilation that C# was checked in; where the compiler says it is declared is said in the file by
/// the emitter's map (<see cref="ArzFragment"/>). What is declared in a referenced assembly is shown in a document the
/// server makes (<see cref="Metadata"/>); what another source generator makes is in no file to go to.
/// </summary>
internal static class Definition
{
    /// <summary>The first line of a file: where a file that is a component is.</summary>
    private static readonly TextRange Start = new(new TextPosition(0, 0), new TextPosition(0, 0));

    /// <param name="documents">
    /// Whether what is declared in a referenced assembly is said to be in a document the service provides
    /// (<see cref="Metadata"/>). False: nowhere, and nothing is read out of any assembly.
    /// </param>
    /// <param name="others">
    /// Other projects the editor has loaded: what is declared in an assembly is in the source of one of them that makes it.
    /// </param>
    public static IReadOnlyList<DefinitionPlace>? At(MarkupSnapshot markup, ArzFile file, Named named, bool documents = true,
        IReadOnlyList<MarkupSnapshot>? others = null)
    {
        // A component is a file: there it is, from its first line.
        if (named.Component is { } component) return [new DefinitionPlace(component.File.Path, Start)];
        // What a line of the file names is of the binder's compilation, not of the one the places are read from: found there.
        var symbol = Naming.In(markup.Compiled, named.Imported ?? named.Symbol);
        var places = Places(markup, file, named, symbol);
        // Declared in an assembly another loaded project makes: in its source, before any document made of the assembly.
        if (places.Count == 0 && symbol != null && Naming.InAssembly(symbol))
        {
            foreach (var other in others ?? [])
            {
                if (other.Compiled is not { } theirs) continue;
                if (Naming.In(theirs, symbol) is not { } there || ReferenceEquals(there, symbol) || !there.Locations.Any(location => location.IsInSource)) continue;
                foreach (var location in there.Locations)
                {
                    if (Place(other, there, location) is { } place && !places.Contains(place)) places.Add(place);
                }
            }
        }
        // What is declared in a referenced assembly is in no file: the server provides a document for it.
        if (documents && places.Count == 0 && symbol != null && markup.Compiled is { } compiled)
        {
            var provided = named.Imported is INamespaceSymbol ns ? Metadata.Listing(ns.ToDisplayString(), markup.Project.Path)
                : Naming.InAssembly(named.Symbol) || Naming.InAssembly(named.Imported) ? Metadata.Place(compiled, markup.Project.Path, symbol) : null;
            if (provided != null) places.Add(provided);
        }
        return Found(places);
    }

    /// <summary>
    /// What was found, or null for nothing. A .arazor file comes before a C# file: that is where a component is, when
    /// its class is written in both.
    /// </summary>
    private static IReadOnlyList<DefinitionPlace>? Found(List<DefinitionPlace> places)
        => places.Count == 0 ? null : [.. places.OrderBy(place => place.Path.EndsWith(".arazor", StringComparison.OrdinalIgnoreCase) ? 0 : 1)];

    private static List<DefinitionPlace> Places(MarkupSnapshot markup, ArzFile file, Named named, ISymbol? symbol)
    {
        var places = new List<DefinitionPlace>();
        if (symbol == null) return places;
        foreach (var location in symbol.Locations)
        {
            if (Place(markup, symbol, location) is { } place && !places.Contains(place)) places.Add(place);
        }
        // A variable Arazor declares for the user — the item of a @foreach, the row of a @template — is declared where the
        // user wrote its name.
        if (named.Loop && named.Declared is { } written && file.Document != null)
        {
            places.Add(new DefinitionPlace(file.Path, DocumentText.Create(file.Source).RangeOf(written.Offset, written.Length)));
        }
        return places;
    }

    /// <summary>
    /// Where a place the compiler names is in a file: in a .arazor file by the emitter's map, in the project's C# by the
    /// line and the character the compiler counts (UTF-16 units, as an editor counts them). Null for what is in no file
    /// the editor can open.
    /// </summary>
    private static DefinitionPlace? Place(MarkupSnapshot markup, ISymbol symbol, Location location)
    {
        if (location.SourceTree is not { } tree) return null;
        if (markup.OutputOf(tree) is { } output)
        {
            if (SourceMap.Translate(location.SourceSpan, output.Fragments) is { } where)
                return new DefinitionPlace(output.File.Path, DocumentText.Create(output.File.Source).RangeOf(where.Offset, where.Length));
            // The class the file is made into is declared around the file's C#, not in it: the file is where it is declared.
            if (symbol is INamedTypeSymbol) return new DefinitionPlace(output.File.Path, Start);
            return null;
        }
        // What another source generator makes is in no file on disk.
        if (!markup.UserCompilation.SyntaxTrees.Contains(tree) || string.IsNullOrEmpty(tree.FilePath)) return null;
        var lines = tree.GetText().Lines;
        var start = lines.GetLinePosition(location.SourceSpan.Start);
        var end = lines.GetLinePosition(location.SourceSpan.End);
        return new DefinitionPlace(tree.FilePath, new TextRange(new TextPosition(start.Line, start.Character), new TextPosition(end.Line, end.Character)));
    }
}
