using System;
using System.Collections.Generic;
using System.Linq;
using Arazor.Generator;
using Microsoft.CodeAnalysis;
using Accessibility = Microsoft.CodeAnalysis.Accessibility;

namespace Arazor.LanguageServer;

/// <summary>
/// What can be written in a <c>@using</c> or a <c>@namespace</c> line at the top of a file, as far as the cursor is in what
/// it names (<see cref="CodeKind.Using"/>): the namespaces the project knows, one part of the name at a time — the project's
/// own first — and, after "static" or after the "=" of an alias, the types of the namespace written so far. What is chosen
/// goes in place of the part being written, whole ("<c>System.Li|</c>" becomes "<c>System.Linq</c>"); a line is ended with
/// a ";" when the file's lines are (<see cref="Usings.Terminator"/>). The lists are short, so every item comes with what it
/// is about.
/// </summary>
internal static class UsingCompletion
{
    // What the protocol counts a completion item as.
    private const int Module = 9, Keyword = 14;

    private const string Static = "**`@using static 类型`**：类型的静态成员和嵌套类型直接写名字，不用写类型名。例如 `@using static System.Math` 之后写 `Abs(-1)`。";

    public static IReadOnlyList<CompletionItem>? At(Compilation compilation, DocumentText document, int offset, ArzElement? root)
    {
        if (Usings.Typing(document.Text, offset, root) is not { } typing) return null;
        // The namespace the part is written in: everything of the name that stands before it.
        INamespaceSymbol? container = compilation.GlobalNamespace;
        // Whatever the case it is written in.
        foreach (var part in typing.Container.Split('.', StringSplitOptions.RemoveEmptyEntries))
            container = container?.GetNamespaceMembers().FirstOrDefault(member => string.Equals(member.Name, part, StringComparison.OrdinalIgnoreCase));
        if (container == null) return null;

        var range = document.RangeOf(typing.Offset, typing.Length);
        // How the name is ended once it is whole: by the ";" the line has, or by the one the file's lines end with.
        var end = typing.Terminated ? string.Empty : Usings.Terminator(document.Text);
        // The part being written is the last one when the name ends with it; a ";" behind it is written with the name then.
        var last = typing.Offset + typing.Length >= typing.End;
        string Text(string name) => (typing.Container.Length == 0 && !typing.Spaced ? " " : string.Empty) + name + (last ? end : string.Empty);
        IReadOnlyList<TextChange> additional = !last && end.Length > 0 ? [new TextChange(document.RangeOf(typing.End, 0), end)] : [];

        var items = new List<CompletionItem>();
        // That a type can be named too is worth a word, where the word can go.
        if (typing.Keyword == "using" && !typing.Types && typing.Container.Length == 0 && "static".StartsWith(typing.Typed, StringComparison.OrdinalIgnoreCase))
            items.Add(new CompletionItem("static", Keyword, null, Static, "0static", (typing.Spaced ? string.Empty : " ") + "static ", false, range) { Additional = additional });

        var own = compilation.Assembly;
        foreach (var ns in container.GetNamespaceMembers())
        {
            if (!Matches(ns.Name, typing.Typed)) continue;
            // The project's own namespaces, those something of the project is declared in, are first.
            var mine = ns.ConstituentNamespaces.Any(part => SymbolEqualityComparer.Default.Equals(part.ContainingAssembly, own));
            items.Add(new CompletionItem(ns.Name, Module, null, null, (mine ? "1" : "2") + ns.Name, Text(ns.Name), false, range) { Additional = additional });
        }
        if (typing.Types)
        {
            foreach (var type in container.GetTypeMembers())
            {
                if (type.TypeKind == TypeKind.Error || !Accessible(type, own) || !Matches(type.Name, typing.Typed)) continue;
                items.Add(new CompletionItem(type.Name, CSharpCompletion.KindOf(type), CSharpCompletion.WhereOf(type), SymbolText.Documentation(SymbolText.TypeLine(type), type), "3" + type.Name,
                    Text(type.Name), false, range) { Additional = additional });
            }
        }
        if (items.Count == 0) return null;
        items.Sort((first, second) => string.CompareOrdinal(first.SortText, second.SortText));
        return items;
    }

    /// <summary>What can be used from the file: the project's own types, and what the assemblies it references show.</summary>
    private static bool Accessible(INamedTypeSymbol type, IAssemblySymbol own)
        => type.DeclaredAccessibility == Accessibility.Public
           || (type.DeclaredAccessibility == Accessibility.Internal && SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, own));

    private static bool Matches(string label, string typed) => label.StartsWith(typed, StringComparison.OrdinalIgnoreCase);
}
