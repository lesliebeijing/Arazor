using System;
using System.Collections.Generic;
using System.Linq;
using Arazor.Generator;
using Arazor.LanguageServer.Projects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Arazor.LanguageServer;

/// <summary>Where a name is written in a file: the offset it starts at, and how many characters it is.</summary>
internal readonly record struct Written(int Offset, int Length);

/// <summary>
/// A name in the markup: of a tag, of an attribute, of the property a <c>@bind-</c> is to, of an event of a control, of a
/// callback of a component.
/// </summary>
internal enum MarkupName { Tag, Attribute, Binding, Event, Callback }

/// <summary>
/// The name the cursor is on, and what it names. Answered from what the file was bound to, as a hover is; a name in the
/// C# the user wrote is answered by the compiler, from the compilation that C# was checked in. Where what is named is
/// declared is said by <see cref="Definition"/>; where else it is named, by <see cref="References"/>; what it takes to
/// write it anew, by <see cref="Rename"/>.
/// </summary>
internal sealed record Named(Written Written)
{
    /// <summary>
    /// What the name names: the type behind a tag, the property behind an attribute, what the compiler binds a name in the
    /// user's C# to. Null where it names nothing the compiler knows, and for a name in a <c>@using</c> line (<see cref="Imported"/>).
    /// </summary>
    public ISymbol? Symbol { get; init; }

    /// <summary>
    /// The tree the class of the file was made into, and in it the tokens that are the name where the cursor is, or — for
    /// the item of a <c>@foreach</c> — the parameter of each lambda the loop is made into. What the name is there is
    /// read off the tree again where it is asked about (<see cref="Naming.WhatNames"/>).
    /// </summary>
    public SyntaxTree? Tree { get; init; }

    public IReadOnlyList<SyntaxToken> Tokens { get; init; } = Array.Empty<SyntaxToken>();

    /// <summary>The kind of the name where it is in the markup; null where it is in the C# the user wrote.</summary>
    public MarkupName? Markup { get; init; }

    /// <summary>What the element the name is in was bound to.</summary>
    public ArzTag? Tag { get; init; }

    /// <summary>The property or its setter an attribute was bound to.</summary>
    public ArzMember? Property { get; init; }

    /// <summary>The file whose class a tag names, where it is a component's: the file is where it is declared.</summary>
    public ArzDeclaration? Component { get; init; }

    /// <summary>
    /// True for the item of a <c>@foreach</c> or the row of a <c>@template</c>: Arazor declares it in the code it makes, in
    /// the words the user wrote (<see cref="Declared"/>).
    /// </summary>
    public bool Loop { get; init; }

    /// <summary>Where the name of a variable is declared in the file, where the user wrote it and not in their own C#.</summary>
    public Written? Declared { get; init; }

    /// <summary>The namespace or the type a <c>@using</c> or a <c>@namespace</c> line names, or null where it names nothing.</summary>
    public INamespaceOrTypeSymbol? Imported { get; init; }

    /// <summary>True where what the name names is declared in a referenced assembly: there is no file to go to.</summary>
    public bool FromAssembly => Naming.InAssembly(Symbol);
}

/// <summary>What the cursor is on the name of, which every answer about a name starts with.</summary>
internal static class Naming
{
    public static Named? At(MarkupSnapshot markup, ArzFile file, string text, int offset)
    {
        // A name in a @using or a @namespace line is where it is whether or not the rest of the file parses.
        if (Usings.At(text, offset, file.Document?.Root) is { } imported)
        {
            var binder = markup.Compilation.Binder;
            INamespaceOrTypeSymbol? named = imported.IsTypeParameter ? binder?.TypeParameterOf(file, imported.Name)
                : imported.OfTheClass ? binder?.TypeIn(file, imported.Name) : Usings.Named(markup.Compiled ?? markup.UserCompilation, imported.Name);
            if (named == null && imported.Whole) return null;
            return new Named(new Written(imported.Offset, imported.Length)) { Imported = named };
        }
        if (file.Document is not { } document) return null;
        // Where a name ends the cursor is on it still: that is where it is after a word was typed, or double-clicked.
        if (offset > 0 && offset <= text.Length && Site.IsName(text[offset - 1]) && (offset == text.Length || !Site.IsName(text[offset]))) offset--;
        return Site.Find(document, offset, text) is { } site ? InMarkup(markup, file, site) : InCode(markup, file, text, offset);
    }

    // --- markup: a tag, an attribute ---

    private static Named? InMarkup(MarkupSnapshot markup, ArzFile file, Site site)
    {
        if (markup.Compilation.Binder is not { } binder) return null;
        var tag = binder.ResolveTag(file, site.Element.Tag);
        var written = new Written(site.Offset, site.Length);
        if (site.Attribute == null)
        {
            if (tag.Type is not { } type) return null;
            // A component is a file: its class is named nowhere in it, the file's name is the class's.
            return new Named(written) { Markup = MarkupName.Tag, Symbol = type, Tag = tag, Component = binder.DeclarationOf(type) };
        }
        switch (site.Attribute)
        {
            // What gives a component a type argument ("T=\"TodoItem\"") names one of its type parameters, not a property.
            case ArzLiteralAttribute when tag.Type is { TypeParameters.Length: > 0 } definition && definition.TypeParameters.FirstOrDefault(parameter => parameter.Name == site.Attribute.Name) is { } typeParameter:
                return new Named(written) { Markup = MarkupName.Attribute, Symbol = typeParameter, Tag = tag };
            case ArzLiteralAttribute or ArzBoundAttribute when tag.Type != null:
                return Member(binder.ResolveProperty(file, tag, site.Attribute.Name, out _), written, MarkupName.Attribute, tag);
            case ArzBindAttribute { Property: { } property } when tag.Type != null:
                // The name is what "@bind-" is followed by: the "@bind" in front of it is Arazor's own.
                return Member(binder.ResolveProperty(file, tag, property, out _), new Written(site.Attribute.Offset + "@bind-".Length, property.Length), MarkupName.Binding, tag);
            case ArzEventAttribute evt when tag.Type != null:
                if (tag.Kind != ArzKind.Component) return new Named(written) { Markup = MarkupName.Event, Symbol = binder.ResolveEvent(tag, evt.Event), Tag = tag };
                // A callback of a component is a property: "Tick" first, then "OnTick", as the hover says.
                var callback = new[] { evt.Event, "On" + evt.Event }.Select(name => binder.ResolveProperty(file, tag, name, out _)).FirstOrDefault(member => member != null);
                return Member(callback, written, MarkupName.Callback, tag);
            default:
                // A directive: its name is Arazor's own, and what it names is written nowhere else.
                return null;
        }
    }

    private static Named? Member(ArzMember? member, Written written, MarkupName kind, ArzTag tag)
        => MemberOf(member) is not { } symbol ? null : new Named(written) { Markup = kind, Symbol = symbol, Tag = tag, Property = member };

    /// <summary>What a property an attribute was bound to is: the property, or for an attached one the static setter behind it.</summary>
    internal static ISymbol? MemberOf(ArzMember? member) => member?.Symbol as ISymbol ?? member?.AttachedSetter;

    // --- the C# the user wrote ---

    /// <summary>
    /// The name in the user's C# that the offset is in. The piece it is in can be in the generated text more than once (a
    /// binding reads it and writes it): what the first of them names is taken.
    /// </summary>
    private static Named? InCode(MarkupSnapshot markup, ArzFile file, string text, int offset)
    {
        if (markup.Compiled is not { } compiled || markup.TreeOf(file.Path) is not { } tree || markup.Output(file.Path) is not { } output) return null;
        SemanticModel? model = null;
        foreach (var fragment in output.Fragments)
        {
            if (offset < fragment.Source || offset >= fragment.Source + fragment.Length) continue;
            model ??= compiled.GetSemanticModel(tree);
            var token = tree.GetRoot().FindToken(fragment.Start + offset - fragment.Source);
            // The token is the user's from its first character to its last: what the wrapping code adds around it is not written here.
            if (token.Span.End > fragment.Start + fragment.Length || WhatNames(model, token) is not { } symbol) continue;
            var named = new Named(new Written(fragment.Source + token.Span.Start - fragment.Start, token.Span.Length)) { Symbol = symbol, Tree = tree, Tokens = [token] };
            // What Arazor declares for the user, in the user's words, is not in any piece of the file's C#.
            if (symbol is ILocalSymbol or IParameterSymbol or IRangeVariableSymbol) named = ArazorsVariable(named, markup, file, text, offset, symbol, output);
            return named;
        }
        return VariableWritten(markup, file, text, offset);
    }

    private static Named ArazorsVariable(Named named, MarkupSnapshot markup, ArzFile file, string text, int offset, ISymbol symbol, ArzOutput output)
    {
        if (symbol.Locations.Length == 0 || symbol.Locations[0].SourceTree != named.Tree) return named;
        // The user's own: declared in a piece of their C#, and said to be there.
        if (SourceMap.Within(symbol.Locations[0].SourceSpan, output.Fragments) is { } own) return named with { Declared = new Written(own.Offset, own.Length) };
        // What is around the cursor names a loop of that name: that is the one declaring it, and where its name is written.
        if (file.Document?.Root is not { } root || VariableIn(root, text, offset, symbol.Name, text.Length) is not { } at || LoopAt(text, root, at) is not { } loop) return named;
        var tokens = LoopTokens(markup.Compiled!, output, named.Tree!, loop, symbol.Name);
        return tokens.Count == 0 ? named : named with { Loop = true, Declared = new Written(at, symbol.Name.Length), Tokens = tokens };
    }

    /// <summary>
    /// The name a @foreach gives its item, or a @template its row, where the cursor is on it: it is declared where it is
    /// written. It is not among the pieces of C# the file gave, so it is looked for in what the file says.
    /// </summary>
    private static Named? VariableWritten(MarkupSnapshot markup, ArzFile file, string text, int offset)
    {
        if (file.Document?.Root is not { } root) return null;
        foreach (var node in Under(root))
        {
            var (name, at) = node switch
            {
                ArzForeach each when ItemNameAt(text, each) is { } item => (each.ItemName, item),
                // The @template of the element, wherever it comes among its directives (@slot may be written before it).
                ArzElement element => element.Attributes.OfType<ArzDirectiveAttribute>()
                    .Where(attribute => attribute.Kind == "template" && attribute.ValueOffset >= 0)
                    .Select(attribute => (attribute.Value, attribute.ValueOffset))
                    .DefaultIfEmpty((string.Empty, -1)).First(),
                _ => (string.Empty, -1),
            };
            if (at < 0 || offset < at || offset >= at + name.Length) continue;
            var named = new Named(new Written(at, name.Length)) { Loop = true, Declared = new Written(at, name.Length) };
            // What the compiler knows it as: null where the file was not compiled.
            if (markup.Compiled is not { } compiled || markup.TreeOf(file.Path) is not { } tree || markup.Output(file.Path) is not { } output || LoopAt(text, root, at) is not { } loop) return named;
            var tokens = LoopTokens(compiled, output, tree, loop, name);
            return tokens.Count == 0 ? named : named with
            {
                Tree = tree,
                Tokens = tokens,
                Symbol = compiled.GetSemanticModel(tree).GetDeclaredSymbol((ParameterSyntax)tokens[0].Parent!),
            };
        }
        return null;
    }

    /// <summary>
    /// A loop and the parts of the file that say what it loops over: where its variable's tokens are found after. The
    /// content of a template parameter of a component (<see cref="BodyFrom"/> to <see cref="BodyTo"/>) is where they are
    /// found when nothing of the user's C# comes right before its lambda.
    /// </summary>
    internal readonly record struct Loop(int From, int To, int KeyFrom, int KeyTo, int BodyFrom = -1, int BodyTo = -1);

    /// <summary>
    /// The loop that declares its variable at an offset: a @foreach, or the element a @template is written on (it loops over
    /// what its ItemsSource gives, or is the content of a template parameter of the component it lies in). Its ranges are
    /// where what it loops over is written, where its key is, and the element whole.
    /// </summary>
    private static Loop? LoopAt(string text, ArzNode root, int at)
    {
        foreach (var node in Under(root))
        {
            switch (node)
            {
                case ArzForeach loop when ItemNameAt(text, loop) == at:
                    return new Loop(loop.ItemsOffset, loop.ItemsOffset + loop.ItemsCode.Length,
                        loop.KeyOffset, loop.KeyOffset < 0 ? loop.KeyOffset : loop.KeyOffset + (loop.KeyCode?.Length ?? 0));
                case ArzElement element when element.Attributes.OfType<ArzDirectiveAttribute>()
                    .FirstOrDefault(attribute => attribute.Kind == "template" && attribute.ValueOffset >= 0)?.ValueOffset == at:
                    // What it loops over is written anywhere in the start tag: the ItemsSource comes before or after the @template.
                    var end = element.CloseOffset >= 0 ? text.IndexOf('>', element.CloseOffset) + 1 : EndOfStartTag(text, element.Offset);
                    return new Loop(element.Offset, EndOfStartTag(text, element.Offset), -1, -1, element.Offset, end < 0 ? text.Length : end);
            }
        }
        return null;
    }

    /// <summary>
    /// In the tree of a file, the parameters of the lambdas a loop is made into that are the loop's variable. The item of a
    /// @foreach is the last parameter of the lambda its children are made into, and the row of a @template likewise: both
    /// come right after what the loop goes through in the generated text. A @foreach with a key has a lambda of its own for
    /// the key, with the same name for the item: that one is found by what the key names.
    /// </summary>
    internal static IReadOnlyList<SyntaxToken> LoopTokens(Compilation compiled, ArzOutput output, SyntaxTree tree, Loop where, string name)
    {
        var root = tree.GetRoot();
        var tokens = new List<SyntaxToken>();
        foreach (var lambda in root.DescendantNodes().OfType<ParenthesizedLambdaExpressionSyntax>())
        {
            var count = lambda.ParameterList.Parameters.Count;
            if (count == 0) continue;
            var parameter = lambda.ParameterList.Parameters[count - 1];
            if (parameter.Identifier.ValueText != name) continue;
            // What comes right before it in the generated text is what the loop goes through.
            var before = output.Fragments.LastOrDefault(fragment => fragment.Start + fragment.Length <= parameter.SpanStart);
            if (before.Start + before.Length == 0 || before.Source < where.From || before.Source >= where.To)
            {
                // The content of a template parameter: nothing of the user's comes right before the lambda, and the first
                // of it inside is looked for in the element then.
                var first = output.Fragments.FirstOrDefault(fragment => fragment.Start >= lambda.Body.SpanStart);
                if (where.BodyFrom < 0 || first.Start + first.Length == 0 || first.Source < where.BodyFrom || first.Source >= where.BodyTo) continue;
            }
            tokens.Add(parameter.Identifier);
            break;
        }
        if (tokens.Count == 0 || where.KeyFrom < 0) return tokens;

        var model = compiled.GetSemanticModel(tree);
        foreach (var fragment in output.Fragments.Where(fragment => fragment.Source >= where.KeyFrom && fragment.Source < where.KeyTo))
        {
            var token = root.FindToken(fragment.Start);
            while (token.Span.End <= fragment.Start + fragment.Length)
            {
                if (token.ValueText == name && token.Parent is ExpressionSyntax expression && model.GetSymbolInfo(expression).Symbol is IParameterSymbol { Locations.Length: > 0 } parameter
                    && parameter.Locations[0].SourceTree == tree && SourceMap.Within(parameter.Locations[0].SourceSpan, output.Fragments) == null)
                {
                    var declared = root.FindToken(parameter.Locations[0].SourceSpan.Start);
                    if (!tokens.Contains(declared)) tokens.Add(declared);
                }
                var next = token.GetNextToken();
                if (next == token || next.SpanStart >= fragment.Start + fragment.Length) break;
                token = next;
            }
        }
        return tokens;
    }

    /// <summary>Where the start tag of an element ends: after its "&gt;". Its quotes are what they are in the markup.</summary>
    private static int EndOfStartTag(string text, int from)
    {
        char quote = '\0';
        for (var i = from + 1; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
            }
            else if (c == '"' || c == '\'') quote = c;
            else if (c == '>') return i + 1;
        }
        return text.Length;
    }

    /// <summary>
    /// Where what is around an offset declares a variable of that name: the item of a @foreach, or the row of a @template.
    /// A child of a block reaches from where it starts to where the next one starts, the last one to the block's end.
    /// </summary>
    internal static int? VariableIn(ArzNode node, string text, int offset, string name, int end)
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
    internal static int? ItemNameAt(string text, ArzForeach loop)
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

    /// <summary>Every node of a file's markup, the rules of its <c>@style</c> block and those of its view, in the order the file has them.</summary>
    internal static IEnumerable<ArzNode> Under(ArzDocument document)
    {
        foreach (var part in document.Markup)
        {
            foreach (var node in Under(part)) yield return node;
        }
    }

    /// <summary>A node and every node under it, in the order the file has them.</summary>
    internal static IEnumerable<ArzNode> Under(ArzNode node)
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
    internal static ISymbol? WhatNames(SemanticModel model, SyntaxToken token)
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

    private static readonly SymbolDisplayFormat Full = SymbolDisplayFormat.FullyQualifiedFormat;

    /// <summary>
    /// What says which symbol it is, the same in every compilation made of the project: the id the compiler gives a
    /// declaration for its documentation ("P:Arazor.Counter.Title"), and for a method what it returns and how it takes
    /// its parameters, which overloads differ in without the id saying so. Null of what has no such id (a local, a
    /// parameter): those are told apart by where they are.
    /// </summary>
    internal static string? Key(ISymbol? symbol)
    {
        if (symbol == null) return null;
        symbol = symbol.OriginalDefinition;
        var id = symbol.GetDocumentationCommentId();
        // A type parameter's id is the same for every one at its place in any type ("`0"): the type declaring it is said with it.
        if (symbol is ITypeParameterSymbol parameter) return Key(parameter.ContainingType) + "<" + parameter.Ordinal + ">";
        if (id == null || symbol is not IMethodSymbol method) return id;
        return id + " " + method.ReturnType.ToDisplayString(Full) + " " + string.Join(",", method.Parameters.Select(parameter => parameter.RefKind));
    }

    /// <summary>
    /// True where a symbol is declared in a referenced assembly and nowhere else: the compiler knows it only by its metadata,
    /// and there is no file to go to.
    /// </summary>
    internal static bool InAssembly(ISymbol? symbol)
        => symbol != null && symbol.Locations.Length > 0 && symbol.Locations.All(location => location.IsInMetadata);

    /// <summary>
    /// The same symbol in another compilation made of the project: the one the C# of the .arazor files was checked in, or
    /// the one a search looks through. A symbol is of one compilation — what the binder bound a name to is not known to
    /// another — and is found there again by <see cref="Key"/>. For what has no key (a local, a parameter) the symbol
    /// itself is given back: it is of no use in another compilation, and is found there by where it is.
    /// </summary>
    internal static ISymbol? In(Compilation? compilation, ISymbol? symbol)
    {
        if (compilation == null || symbol == null) return symbol;
        // A type parameter is found by the type that declares it, found there first.
        if (symbol is ITypeParameterSymbol parameter && In(compilation, parameter.ContainingType.OriginalDefinition) is INamedTypeSymbol declaring)
            return declaring.TypeParameters.FirstOrDefault(found => found.Name == parameter.Name);
        var key = Key(symbol);
        // Asked by the id alone — what a method returns is said by the key, not by the id — and told apart by the key.
        if (symbol.GetDocumentationCommentId() is not { } id) return symbol;
        foreach (var found in DocumentationCommentId.GetSymbolsForDeclarationId(id, compilation))
        {
            if (Key(found) == key) return found;
        }
        return symbol;
    }
}
