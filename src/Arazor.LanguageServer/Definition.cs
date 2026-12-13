using System;
using System.Collections.Generic;
using System.Linq;
using Arazor.Generator;
using Arazor.LanguageServer.Projects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Arazor.LanguageServer;

/// <summary>Where something is declared: the file, and the characters of its name in it.</summary>
public sealed record DefinitionPlace(string Path, TextRange Range);

/// <summary>
/// Where what the cursor is on is declared. A tag or an attribute is answered from what the file was bound to, as a
/// hover is. A name in the C# the user wrote is answered by the compiler, from the compilation that C# was checked
/// in; where the compiler says it is declared is said in the file by the emitter's map (<see cref="ArzFragment"/>).
/// What is declared in a referenced assembly, or in what another source generator makes, is in no file to go to.
/// </summary>
internal static class Definition
{
    /// <summary>The first line of a file: where a file that is a component is.</summary>
    private static readonly TextRange Start = new(new TextPosition(0, 0), new TextPosition(0, 0));

    public static IReadOnlyList<DefinitionPlace>? At(MarkupSnapshot markup, ArzFile file, DocumentText document, int offset)
    {
        if (file.Document?.Root is not { } root) return null;
        // Where a name ends the cursor is on it still: that is where it is after a word was typed, or double-clicked.
        var text = document.Text;
        if (offset > 0 && offset <= text.Length && Site.IsName(text[offset - 1]) && (offset == text.Length || !Site.IsName(text[offset]))) offset--;
        var asked = new Asked(markup, file, offset);
        return Site.Find(root, offset) is { } site ? InMarkup(asked, site) : InCSharp(asked, offset);
    }

    // --- markup: a tag, an attribute ---

    private static IReadOnlyList<DefinitionPlace>? InMarkup(Asked asked, Site site)
    {
        var binder = asked.Markup.Compilation.Binder;
        if (binder == null) return null;
        var tag = binder.ResolveTag(asked.File, site.Element.Tag);
        var attribute = site.Attribute;
        if (attribute == null)
        {
            if (tag.Type is not { } type) return null;
            // A component is a file: there it is, from its first line.
            if (binder.DeclarationOf(type) is { } component) return [new DefinitionPlace(component.File.Path, Start)];
            return Found(Places(asked, type));
        }
        switch (attribute)
        {
            case ArzLiteralAttribute or ArzBoundAttribute when tag.Type != null:
                return Declared(asked, binder.ResolveProperty(asked.File, tag, attribute.Name, out _));
            case ArzBindAttribute bind when bind.Property != null && tag.Type != null:
                return Declared(asked, binder.ResolveProperty(asked.File, tag, bind.Property, out _));
            case ArzEventAttribute evt when tag.Type != null:
                if (tag.Kind != ArzKind.Component) return Found(Places(asked, binder.ResolveEvent(tag, evt.Event)));
                // A callback of a component is a property: "Tick" first, then "OnTick", as the hover says.
                var callback = new[] { evt.Event, "On" + evt.Event }.Select(name => binder.ResolveProperty(asked.File, tag, name, out _))
                    .FirstOrDefault(member => member != null);
                return Declared(asked, callback);
            default:
                // A directive: its name is Arazor's own, and what it names is written nowhere else.
                return null;
        }
    }

    /// <summary>Where a property or an event the file was bound to is declared.</summary>
    private static IReadOnlyList<DefinitionPlace>? Declared(Asked asked, ArzMember? member)
    {
        if (member == null) return null;
        if ((member.Symbol as ISymbol ?? member.AttachedSetter) is not { } symbol) return null;
        var binder = asked.Markup.Compilation.Binder!;
        // What the binder gives for a member of a component is from the shell of the component (the class without its
        // Build): its place is found again where the C# of the component's file was compiled, by name.
        if (symbol.ContainingType is { } containing && binder.DeclarationOf(containing) is { } component && asked.Markup.Compiled is { } compiled)
        {
            var type = compiled.Assembly?.GetTypeByMetadataName(component.Namespace.Length == 0 ? component.ClassName : component.Namespace + "." + component.ClassName);
            var places = new List<DefinitionPlace>();
            foreach (var declared in type?.GetMembers(member.Name) ?? []) places.AddRange(Places(asked, declared));
            return Found(places);
        }
        return Found(Places(asked, symbol));
    }

    // --- the C# the user wrote ---

    /// <summary>
    /// The name in the user's C# that the offset is in, and where it is declared. The piece it is in can be in the
    /// generated text more than once (a binding reads it and writes it): what the first of them names is taken.
    /// </summary>
    private static IReadOnlyList<DefinitionPlace>? InCSharp(Asked asked, int offset)
    {
        if (asked.Markup.Compiled is not { } compiled || asked.Tree is not { } tree || asked.Markup.Output(asked.File.Path) is not { } output) return null;
        SemanticModel? model = null;
        foreach (var fragment in output.Fragments)
        {
            if (offset < fragment.Source || offset >= fragment.Source + fragment.Length) continue;
            model ??= compiled.GetSemanticModel(tree);
            if (Symbol(model, tree.GetRoot().FindToken(fragment.Start + offset - fragment.Source)) is not { } symbol) continue;
            return Found(Places(asked, symbol));
        }
        return NamedHere(asked, offset);
    }

    /// <summary>
    /// The name a @foreach gives its item, or a @template its row, where the cursor is on it: it is declared where it is
    /// written, by Arazor itself. It is not among the pieces of C# the file gave, so the compiler is not asked about it.
    /// </summary>
    private static IReadOnlyList<DefinitionPlace>? NamedHere(Asked asked, int offset)
    {
        if (asked.File.Document?.Root is not { } root) return null;
        var text = asked.File.Source;
        bool within(int at, int length) => at >= 0 && offset >= at && offset < at + length;
        foreach (var node in Under(root))
        {
            int at, length;
            switch (node)
            {
                case ArzForeach loop:
                    (at, length) = (ItemNameAt(text, loop) ?? -1, loop.ItemName.Length);
                    break;
                case ArzElement element:
                    var template = element.Attributes.OfType<ArzDirectiveAttribute>().FirstOrDefault(attribute => attribute.Kind == "template" && attribute.ValueOffset >= 0);
                    (at, length) = (template?.ValueOffset ?? -1, template?.Value.Length ?? 0);
                    break;
                default:
                    continue;
            }
            if (within(at, length)) return [new DefinitionPlace(asked.File.Path, DocumentText.Create(text).RangeOf(at, length))];
        }
        return null;
    }

    /// <summary>A node and every node under it, in the order the file has them.</summary>
    private static IEnumerable<ArzNode> Under(ArzNode node)
    {
        yield return node;
        IEnumerable<ArzNode> Children(ArzNode child) => child switch
        {
            ArzElement element => element.Children,
            ArzIf ifNode => ifNode.Branches.SelectMany(branch => branch.Children),
            ArzForeach loop => loop.Children,
            _ => [],
        };
        foreach (var child in Children(node))
        {
            foreach (var under in Under(child)) yield return under;
        }
    }

    /// <summary>What a token of the user's C# names: what it declares where it is a declaration, else what it refers to.</summary>
    private static ISymbol? Symbol(SemanticModel model, SyntaxToken token)
    {
        var node = token.Parent;
        if (node == null) return null;
        if (node is VariableDeclaratorSyntax variable) return model.GetDeclaredSymbol(variable);
        if (node is MethodDeclarationSyntax method) return model.GetDeclaredSymbol(method);
        if (node is LocalFunctionStatementSyntax function) return model.GetDeclaredSymbol(function);
        if (node is ConstructorDeclarationSyntax constructor) return model.GetDeclaredSymbol(constructor);
        if (node is PropertyDeclarationSyntax property) return model.GetDeclaredSymbol(property);
        if (node is IndexerDeclarationSyntax indexer) return model.GetDeclaredSymbol(indexer);
        if (node is EventDeclarationSyntax @event) return model.GetDeclaredSymbol(@event);
        if (node is EnumMemberDeclarationSyntax member) return model.GetDeclaredSymbol(member);
        if (node is ParameterSyntax parameter) return model.GetDeclaredSymbol(parameter);
        if (node is TypeParameterSyntax typeParameter) return model.GetDeclaredSymbol(typeParameter);
        if (node is BaseTypeDeclarationSyntax type) return model.GetDeclaredSymbol(type);
        if (node is DelegateDeclarationSyntax @delegate) return model.GetDeclaredSymbol(@delegate);
        if (node is ForEachStatementSyntax forEach) return model.GetDeclaredSymbol(forEach);
        if (node is SingleVariableDesignationSyntax designated) return model.GetDeclaredSymbol(designated);
        if (node is not ExpressionSyntax expression) return null;
        // The name of an attribute is the class of it.
        if (node.Parent is AttributeSyntax attribute) return (model.GetSymbolInfo(attribute).Symbol as IMethodSymbol)?.ContainingType;
        var info = model.GetSymbolInfo(expression);
        return info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
    }

    // --- where what is declared is ---

    /// <summary>
    /// What was found, or null for nothing. A .arazor file comes before a C# file: that is where a component is, when
    /// its class is written in both.
    /// </summary>
    private static IReadOnlyList<DefinitionPlace>? Found(List<DefinitionPlace> places)
        => places.Count == 0 ? null : [.. places.OrderBy(place => place.Path.EndsWith(".arazor", StringComparison.OrdinalIgnoreCase) ? 0 : 1)];

    private static List<DefinitionPlace> Places(Asked asked, ISymbol? symbol)
    {
        var places = new List<DefinitionPlace>();
        if (symbol == null) return places;
        foreach (var location in symbol.Locations)
        {
            if (Place(asked, symbol, location) is { } place && !places.Contains(place)) places.Add(place);
        }
        return places;
    }

    /// <summary>
    /// Where a place the compiler names is in a file: in a .arazor file by the emitter's map, in the project's C# by the
    /// line and the character the compiler counts (UTF-16 units, as an editor counts them). Null for what is in no file
    /// the editor can open.
    /// </summary>
    private static DefinitionPlace? Place(Asked asked, ISymbol symbol, Location location)
    {
        if (location.SourceTree is not { } tree) return null;
        if (asked.Markup.OutputOf(tree) is { } output)
        {
            if (SourceMap.Translate(location.SourceSpan, output.Fragments) is { } where)
                return new DefinitionPlace(output.File.Path, DocumentText.Create(output.File.Source).RangeOf(where.Offset, where.Length));
            // The class the file is made into is declared around the file's C#, not in it: the file is where it is declared.
            if (symbol is INamedTypeSymbol) return new DefinitionPlace(output.File.Path, Start);
            // A variable Arazor declares for the user (the item of a @foreach, the row of a @template) is in the code
            // made here; in the file it is where the user wrote its name.
            return tree == asked.Tree && symbol is ILocalSymbol or IParameterSymbol or IRangeVariableSymbol ? Variable(asked, symbol.Name) : null;
        }
        // What another source generator makes is in no file on disk.
        if (!asked.Markup.UserCompilation.SyntaxTrees.Contains(tree) || string.IsNullOrEmpty(tree.FilePath)) return null;
        var lines = tree.GetText().Lines;
        var start = lines.GetLinePosition(location.SourceSpan.Start);
        var end = lines.GetLinePosition(location.SourceSpan.End);
        return new DefinitionPlace(tree.FilePath, new TextRange(new TextPosition(start.Line, start.Character), new TextPosition(end.Line, end.Character)));
    }

    // --- the variables Arazor declares in the file's own words ---

    private static DefinitionPlace? Variable(Asked asked, string name)
    {
        var text = asked.File.Source;
        var at = VariableIn(asked.File.Document!.Root!, text, asked.Offset, name, text.Length);
        return at is { } offset ? new DefinitionPlace(asked.File.Path, DocumentText.Create(text).RangeOf(offset, name.Length)) : null;
    }

    /// <summary>
    /// Where what is around an offset declares a variable of that name: the item of a @foreach, or the row of a @template.
    /// A child of a block reaches from where it starts to where the next one starts, the last one to the block's end.
    /// </summary>
    private static int? VariableIn(ArzNode node, string text, int offset, string name, int end)
    {
        int? found = null;
        switch (node)
        {
            case ArzElement element:
                foreach (var attribute in element.Attributes)
                {
                    if (attribute is ArzDirectiveAttribute { Kind: "template" } template && template.Value == name && template.ValueOffset >= 0) found = template.ValueOffset;
                }
                found = VariableIn(element.Children, text, offset, name, end) ?? found;
                break;
            case ArzForeach loop:
                if (loop.ItemName == name && ItemNameAt(text, loop) is { } item) found = item;
                found = VariableIn(loop.Children, text, offset, name, end) ?? found;
                break;
            case ArzIf ifNode:
                for (var i = 0; i < ifNode.Branches.Count; i++)
                {
                    // To where the next branch starts; between two branches it is this @if that is around.
                    found = VariableIn(ifNode.Branches[i].Children, text, offset, name, i + 1 < ifNode.Branches.Count ? ifNode.Branches[i + 1].Offset : end) ?? found;
                }
                break;
        }
        return found;
    }

    private static int? VariableIn(List<ArzNode> children, string text, int offset, string name, int end)
    {
        for (var i = 0; i < children.Count; i++)
        {
            if (children[i].Offset > offset) break;
            var to = i + 1 < children.Count ? children[i + 1].Offset : end;
            if (offset < to) return VariableIn(children[i], text, offset, name, to);
        }
        return null;
    }

    /// <summary>
    /// Where a @foreach writes the name of its item: the word before the "in" that comes before what it loops over.
    /// Null for a name it cannot find that way (the item destructured: "var (a, b) in pairs").
    /// </summary>
    private static int? ItemNameAt(string text, ArzForeach loop)
    {
        var i = loop.ItemsOffset - 1;
        while (i >= 0 && char.IsWhiteSpace(text[i])) i--;
        if (i < 1 || text[i] != 'n' || text[i - 1] != 'i' || (i >= 2 && Site.IsName(text[i - 2]))) return null;
        i -= 2;
        while (i >= 0 && char.IsWhiteSpace(text[i])) i--;
        var end = i + 1;
        while (i >= 0 && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i--;
        var start = i + 1;
        return end - start == loop.ItemName.Length && string.CompareOrdinal(text, start, loop.ItemName, 0, loop.ItemName.Length) == 0 ? start : null;
    }

    /// <summary>The file that was asked about, and where in it.</summary>
    private sealed class Asked(MarkupSnapshot markup, ArzFile file, int offset)
    {
        public MarkupSnapshot Markup { get; } = markup;
        public ArzFile File { get; } = file;
        public int Offset { get; } = offset;

        /// <summary>The tree the class of the file was made into in the compilation, or null when it was not compiled.</summary>
        public SyntaxTree? Tree { get; } = markup.TreeOf(file.Path);
    }
}
