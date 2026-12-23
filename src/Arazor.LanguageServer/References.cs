using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Arazor.Generator;
using Arazor.LanguageServer.Projects;
using Microsoft.CodeAnalysis;

namespace Arazor.LanguageServer;

/// <summary>
/// One place a name is written in the project: the file, and the characters of the name in it. <see cref="Declaration"/>
/// is true of the place it is declared — a member's declaration in <c>@code</c>, a type's in C#, a namespace's where
/// a file says it, and the first line of a component's file.
/// </summary>
public sealed record ReferencePlace(string Path, TextRange Range, bool Declaration = false);

/// <summary>
/// Every place the project writes a name (<see cref="Naming.At"/> says what the name at the cursor is). Two layers,
/// because the project says a name in two ways. In the C# the user wrote it is found by the compiler's own search
/// (<see cref="Searched"/>), which knows what a name refers to: object initializers, nameof and attributes alike. In
/// the markup — the name of a tag, of an attribute, of what a binding is to, of an event, of a callback — there is no
/// C# of the user's to ask, for the code made of it is made here: every file is walked there, and what each name was
/// bound to (<see cref="ArzBinder"/>) is compared, by what says which symbol it is (<see cref="Naming.Key"/>), with
/// what the name at the cursor names. What a <c>@using</c> line names is compared by its name.
///
/// The binder is asked here, so this is not for two threads at once (<see cref="ArazorSession"/> keeps it so).
/// </summary>
internal static class References
{
    /// <summary>
    /// Where the name is written in the project, declarations among them, each place once — and in <paramref name="others"/>,
    /// other projects the editor has loaded that know the symbol: one that references this one knows it from the assembly,
    /// one this one references declares it. Null where the name names nothing the compiler knows.
    /// </summary>
    public static async Task<IReadOnlyList<Use>?> Of(MarkupSnapshot markup, ArzFile file, Named named, CancellationToken cancellation,
        IReadOnlyList<MarkupSnapshot>? others = null)
    {
        var searched = await Searched.Find(markup, cancellation).ConfigureAwait(false);
        var symbols = searched.Of(named);
        if (symbols.Count == 0) return null;
        var uses = new List<Use>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var symbol in symbols)
        {
            if (Naming.Key(symbol) is { } key) keys.Add(key);
            var foundNow = await searched.UsesOf(symbol, cancellation).ConfigureAwait(false);
            uses.AddRange(foundNow);
        }
        if (keys.Count > 0) uses.AddRange(InMarkup(markup, keys));
        // The same symbol as each of them knows it, by the id the compiler gives its declaration; what has none (a local, a
        // parameter) is of this file only.
        foreach (var other in others ?? [])
        {
            if (other.Compiled is not { } compiled) continue;
            var keysThere = new HashSet<string>(StringComparer.Ordinal);
            foreach (var symbol in symbols)
            {
                if (Naming.Key(symbol) is not { } key) continue;
                // Not found there — it does not reference this one, or it declares nothing of it — is the same symbol given back.
                if (Naming.In(compiled, symbol) is not { } there || ReferenceEquals(there, symbol)) continue;
                keysThere.Add(key);
                uses.AddRange(await (await Searched.Find(other, cancellation).ConfigureAwait(false)).UsesOf(there, cancellation).ConfigureAwait(false));
            }
            if (keysThere.Count > 0) uses.AddRange(InMarkup(other, keysThere));
        }
        // What Arazor declares for the user is declared where the user wrote its name; a component is declared by its file.
        if (named.Loop && named.Declared is { } written) uses.Add(new Use(file.Path, written.Offset, written.Length, true));
        if (named.Component is { } component) uses.Add(new Use(component.File.Path, 0, 0, true));
        return [.. uses.DistinctBy(use => (use.Path, use.Offset, use.Length)).OrderBy(use => use.Path, Paths.Comparison).ThenBy(use => use.Offset)];
    }

    /// <summary>
    /// The places in the markup of every file of the project where a symbol is named: the tags, the attributes, the
    /// bindings, the events, the callbacks, and the <c>@using</c> lines.
    /// </summary>
    private static IEnumerable<Use> InMarkup(MarkupSnapshot markup, HashSet<string> keys)
    {
        if (markup.Compilation.Binder is not { } binder) yield break;
        var names = new Dictionary<ISymbol, string?>(SymbolEqualityComparer.Default);
        bool TheSame(ISymbol? symbol)
        {
            if (symbol == null) return false;
            if (!names.TryGetValue(symbol, out var key)) names[symbol] = key = Naming.Key(symbol);
            return key != null && keys.Contains(key);
        }

        var compilation = markup.Compiled ?? markup.UserCompilation;
        foreach (var file in markup.Files)
        {
            var text = file.Source;
            // What a @using or a @namespace line names is said by its name: it is not bound to anything. What @inherits and
            // @implements name is bound as a tag is.
            foreach (var line in Usings.Lines(text, file.Document?.Root))
            {
                INamespaceOrTypeSymbol? named = line.IsTypeParameter ? binder.TypeParameterOf(file, line.Name) : line.OfTheClass ? binder.TypeIn(file, line.Name) : Usings.Named(compilation, line.Name);
                if (named != null && TheSame(named)) yield return new Use(file.Path, line.NameOffset, line.Name.Length, line.Keyword == "namespace");
            }
            if (file.Document is not { } document) continue;
            var rules = document.Styles.SelectMany(rule => Naming.Under(rule)).ToHashSet();
            foreach (var element in Naming.Under(document).OfType<ArzElement>())
            {
                var tag = binder.ResolveTag(file, element.Tag);
                if (tag?.Type is { } type && TheSame(type))
                {
                    yield return new Use(file.Path, element.Offset + 1, element.Tag.Length) { Markup = MarkupName.Tag };
                    var close = element.CloseOffset;
                    if (close >= 0 && string.CompareOrdinal(text, close, element.Tag, 0, element.Tag.Length) == 0) yield return new Use(file.Path, close, element.Tag.Length) { Markup = MarkupName.Tag };
                }
                foreach (var attribute in element.Attributes)
                {
                    var at = attribute.Offset;
                    var length = attribute.Name.Length;
                    ISymbol? symbol;
                    MarkupName kind;
                    // Of a rule, Classes and Name say what it selects: they name no property.
                    if (rules.Contains(element) && attribute is ArzLiteralAttribute { Name: ArzTarget.ClassesAttribute or ArzTarget.NameAttribute }) continue;
                    switch (attribute)
                    {
                        case ArzLiteralAttribute or ArzBoundAttribute when tag?.Type != null:
                            // What gives a component a type argument names one of its type parameters, not a property.
                            symbol = tag.Type.TypeParameters.FirstOrDefault(parameter => parameter.Name == attribute.Name) ?? (ISymbol?)Naming.MemberOf(binder.ResolveProperty(file, tag, attribute.Name, out _));
                            kind = MarkupName.Attribute;
                            break;
                        case ArzBindAttribute bind when bind.Property != null && tag?.Type != null:
                            symbol = Naming.MemberOf(binder.ResolveProperty(file, tag, bind.Property, out _));
                            // The name is what "@bind-" is followed by.
                            at += "@bind-".Length;
                            length = bind.Property.Length;
                            kind = MarkupName.Binding;
                            break;
                        case ArzEventAttribute evt when tag?.Type != null:
                            // A callback of a component is a property: "Tick" first, then "OnTick", as the hover says.
                            var component = tag.Kind == ArzKind.Component;
                            symbol = component
                                ? Naming.MemberOf(new[] { evt.Event, "On" + evt.Event }.Select(name => binder.ResolveProperty(file, tag, name, out _)).FirstOrDefault(member => member != null))
                                : binder.ResolveEvent(tag, evt.Event);
                            kind = component ? MarkupName.Callback : MarkupName.Event;
                            break;
                        default:
                            continue;
                    }
                    if (TheSame(symbol)) yield return new Use(file.Path, at, length) { Markup = kind };
                }
            }
        }
    }
}
