using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Arazor.Generator;
using Arazor.LanguageServer.Projects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Arazor.LanguageServer;

/// <summary>An item of a list of completion, as the session can tell what it is about later.</summary>
public sealed record CompletionKey(string Path, int Number);

/// <summary>
/// Where the namespace of a type that is not in scope is written once the type is chosen: at <see cref="Offset"/> goes
/// <see cref="Head"/>, the namespace, and <see cref="Tail"/>, which ends the line; <see cref="Terminator"/> is how the
/// line ends as the editor is told of it.
/// </summary>
internal readonly record struct ImportSpot(int Offset, string Head, string Tail, string Terminator);

/// <summary>
/// What the C# the user writes can be where the cursor is. After a "." it is what stands before it: the members of a
/// value, the static members of a type, what a namespace holds. Elsewhere it is every name that means something
/// there — the variables around, the members of the component, the types in scope — and the words of the language
/// that fit the place: a type where a type is written, an expression where one is.
///
/// It is read from the compilation the C# of the project was checked in, as go to definition reads it, but of the
/// file as the editor has it now. A file being written does not read as a whole one, so what is compiled is the
/// file as far as the cursor, closed where it is open (<see cref="CodePlace.Closers"/>) and with the file's
/// <c>@code</c> after it; where no name is written yet one is put, that the compiler sees the place as it will be.
/// The class made of that takes the place of the last round's in the compilation.
///
/// An item comes without its documentation: what a list of two thousand would cost. Each is kept, to be described
/// when the editor asks about the one it shows (<see cref="Describe"/>).
///
/// A type that is not in scope is offered too, once three letters of its name are typed, and chosen is written with the
/// <c>@using</c> line that brings it in scope (<see cref="Making.Out"/>).
/// </summary>
internal static class CSharpCompletion
{
    // What the protocol counts a completion item as.
    private static class Kinds
    {
        public const int Method = 2, Field = 5, Variable = 6, Class = 7, Interface = 8, Module = 9, Property = 10, Enum = 13, Keyword = 14,
            EnumMember = 20, Constant = 21, Struct = 22, Event = 23, TypeParameter = 25;
    }

    private static readonly SymbolDisplayFormat Minimal = SymbolDisplayFormat.MinimallyQualifiedFormat;
    private static readonly SymbolDisplayFormat InItsType = new(typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes);

    /// <summary>As a method is called: "void Enter()", "int CompareTo(string? value)".</summary>
    private static readonly SymbolDisplayFormat Called = SymbolDisplayFormat.MinimallyQualifiedFormat.WithMemberOptions(SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeType);

    /// <summary>As a member is declared, with what it is declared in: "public void Avalonia.Controls.Control.Focus(…)", "public const int int.MaxValue = 2147483647".</summary>
    private static readonly SymbolDisplayFormat Declared = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeAccessibility | SymbolDisplayMemberOptions.IncludeRef | SymbolDisplayMemberOptions.IncludeParameters |
                        SymbolDisplayMemberOptions.IncludeType | SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeConstantValue,
        parameterOptions: SymbolDisplayParameterOptions.IncludeExtensionThis | SymbolDisplayParameterOptions.IncludeParamsRefOut | SymbolDisplayParameterOptions.IncludeType |
                          SymbolDisplayParameterOptions.IncludeName | SymbolDisplayParameterOptions.IncludeDefaultValue,
        propertyStyle: SymbolDisplayPropertyStyle.ShowReadWriteDescriptor,
        localOptions: SymbolDisplayLocalOptions.IncludeRef | SymbolDisplayLocalOptions.IncludeType | SymbolDisplayLocalOptions.IncludeConstantValue,
        kindOptions: SymbolDisplayKindOptions.IncludeMemberKeyword,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    /// <summary>The types that are written with a word of the language, by the word: "int", not "Int32".</summary>
    private static readonly Dictionary<SpecialType, string> Keywords = new()
    {
        [SpecialType.System_Int32] = "int", [SpecialType.System_String] = "string", [SpecialType.System_Boolean] = "bool", [SpecialType.System_Double] = "double",
        [SpecialType.System_Single] = "float", [SpecialType.System_Decimal] = "decimal", [SpecialType.System_Int64] = "long", [SpecialType.System_Object] = "object",
        [SpecialType.System_Byte] = "byte", [SpecialType.System_Char] = "char", [SpecialType.System_Int16] = "short", [SpecialType.System_UInt16] = "ushort",
        [SpecialType.System_UInt32] = "uint", [SpecialType.System_UInt64] = "ulong", [SpecialType.System_SByte] = "sbyte",
    };

    /// <summary>The words that are written in an expression, the most likely to be written first.</summary>
    private static readonly string[] Expressions = ["new", "null", "true", "false", "this", "nameof", "typeof", "default", "await", "is", "as", "base"];

    /// <summary>The words that begin a statement, the most likely to be written first; where statements are written they come before these.</summary>
    private static readonly string[] Statements = ["if", "foreach", "return", "var", "for", "while", "switch", "using", "try", "throw", "else", "do", "lock", "yield", "break", "continue", "case", "catch", "finally", "const"];

    /// <summary>The words that are written where a member of a type is declared.</summary>
    private static readonly string[] Declaring = ["public", "private", "protected", "internal", "static", "readonly", "const", "class", "struct", "record", "enum", "interface", "void", "event",
        "delegate", "partial", "abstract", "sealed", "virtual", "override", "async", "extern", "unsafe", "required", "new", "volatile", "operator", "implicit", "explicit", "get", "set", "init", "value",
        "params", "where", "this"];

    /// <summary>The blocks of Arazor, as they are written after an "@" in text: the cursor goes where the first thing to write is.</summary>
    private static readonly (string Word, string Snippet)[] Blocks = [("if", "if ($1) {$0}"), ("foreach", "foreach (var $1 in $2) {$0}"), ("switch", "switch ($1) {$0}")];

    public static IReadOnlyList<CompletionItem>? At(MarkupSnapshot markup, string path, DocumentText document, int offset, CodePlace place,
        out IReadOnlyList<IReadOnlyList<ISymbol>>? described, out IReadOnlyList<string?>? imported)
    {
        described = null;
        imported = null;
        // Without the C# of the project compiled there is nothing to read names from.
        if (markup.Compiled is not { } compiled || markup.TreeOf(path) is not { } had || markup.Compilation.Binder is not { } binder) return null;

        // The word being written, whole: what the cursor is in the middle of included.
        var text = document.Text;
        var start = offset;
        while (start > 0 && ArzLex.IsIdentPart(text[start - 1])) start--;
        var end = offset;
        while (end < text.Length && ArzLex.IsIdentPart(text[end])) end++;
        // A number is not a name.
        if (start > 0 && char.IsDigit(text[start - 1])) return null;

        if (Probe(text, offset, place) is not { } probe) return null;
        var file = ArzFile.Parse(path, probe, markup.Project.Options.RootNamespace);
        // The code of a component, or of a store (code and no markup); a file that is neither has nowhere its code is written.
        if (file.Document is not { } parsed || (parsed.Root == null && !parsed.IsStore)) return null;
        var emitter = new Emitter(file, parsed);
        var bound = binder.WithDeclaration(emitter.BuildDeclarations());
        ArzEmission emission;
        try
        {
            emission = emitter.Build(bound);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // As the build does: made without the types, which still says where the C# of the file is.
            emission = emitter.Build(null);
        }
        if (emission.Source == null) return null;

        // The piece of the user's C# the cursor is in, and where it is in the class made of it.
        var fragment = emission.Fragments.FirstOrDefault(f => f.Length > 0 && offset >= f.Source && offset <= f.Source + f.Length);
        if (fragment.Length == 0) return null;
        var tree = CSharpSyntaxTree.ParseText(emission.Source, SnapshotBuilder.OptionsOf(markup.Project).Parse, emission.HintName);
        var root = (CompilationUnitSyntax)tree.GetRoot();
        var position = Math.Clamp(fragment.Start + Math.Min(offset - fragment.Source, fragment.Length), 0, root.FullSpan.End - 1);
        var model = compiled.RemoveSyntaxTrees(had).AddSyntaxTrees(tree).GetSemanticModel(tree);
        var token = root.FindToken(position);

        // The word typed so far: only the items it is the beginning of are made at all, not two thousand to keep a few.
        var lineEnd = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var making = new Making(path, document, compiled, document.RangeOf(start, end - start), text.Substring(start, offset - start), Imported);
        IEnumerable<CompletionItem?> items = start > 0 && text[start - 1] == '.'
            ? making.Members(model, token, position)
            : making.In(model, token, position, place, offset > 0 && text[offset - 1] == '@', tree, new TextSpan(fragment.Start, fragment.Length));
        return Listed(making, items, out described, out imported);

        // Among the @using lines at the top of the file, read when a list has a type that is not in scope.
        ImportSpot Imported()
        {
            var (offset, head, tail) = Usings.WhereATypeIsImported(text, lineEnd);
            return new ImportSpot(offset, head, tail, Usings.Terminator(text));
        }
    }

    /// <summary>
    /// What can be written at a position in a C# file of the project: what the <c>@code</c> of a component offers
    /// (<see cref="At"/>), read from the compilation the project's C# was checked in, which has the file as the editor
    /// has it — <paramref name="compilation"/> holds a tree for <paramref name="path"/> whose text is the document's.
    /// A type that is not in scope is offered too, and chosen is written with the <c>using</c> line that brings it in
    /// scope, after the last of the file's own.
    /// </summary>
    public static IReadOnlyList<CompletionItem>? InDocument(Compilation compilation, string path, DocumentText document, int offset,
        out IReadOnlyList<IReadOnlyList<ISymbol>>? described, out IReadOnlyList<string?>? imported)
    {
        described = null;
        imported = null;
        if (compilation.SyntaxTrees.FirstOrDefault(candidate => Paths.Comparison.Equals(candidate.FilePath, path)) is not { } had) return null;
        var text = document.Text;
        // The word being written, whole: what the cursor is in the middle of included.
        var start = offset;
        while (start > 0 && ArzLex.IsIdentPart(text[start - 1])) start--;
        var end = offset;
        while (end < text.Length && ArzLex.IsIdentPart(text[end])) end++;
        // A number is not a name.
        if (start > 0 && char.IsDigit(text[start - 1])) return null;

        // A name is put where the cursor is, as in a markup file (<see cref="Probe"/>): after a "." or after the modifiers of a
        // member nothing is typed yet, and the compiler must see the place as it will be. What comes after the cursor is the
        // file's own, which closes what is open there.
        var tree = CSharpSyntaxTree.ParseText(text.Insert(offset, "x"), (CSharpParseOptions)had.Options, path);
        var root = (CompilationUnitSyntax)tree.GetRoot();
        var position = Math.Clamp(offset, 0, Math.Max(0, root.FullSpan.End - 1));
        var model = compilation.RemoveSyntaxTrees(had).AddSyntaxTrees(tree).GetSemanticModel(tree);
        var token = root.FindToken(position);
        var lineEnd = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        // The whole file is the user's own: every statement in it is one of theirs.
        var making = new Making(path, document, compilation, document.RangeOf(start, end - start), text.Substring(start, offset - start),
            () => new ImportSpot(UsingGoesAt((CompilationUnitSyntax)had.GetRoot(), text), "using ", ";" + lineEnd, ";"));
        IEnumerable<CompletionItem?> items = start > 0 && text[start - 1] == '.'
            ? making.Members(model, token, position)
            : making.In(model, token, position, new CodePlace(CodeKind.Code, string.Empty), false, tree, new TextSpan(0, text.Length));
        return Listed(making, items, out described, out imported);
    }

    /// <summary>
    /// Where a <c>using</c> line goes in a C# file: after the last of those the file begins with, past the end of its
    /// line; where there is none, before the first thing the file declares, its documentation with it.
    /// </summary>
    private static int UsingGoesAt(CompilationUnitSyntax root, string text)
    {
        if (root.Usings.LastOrDefault() is not { } last) return root.Members.FirstOrDefault()?.FullSpan.Start ?? 0;
        // Past the end of its line, and no further: an empty line after it stays where it is.
        var at = last.Span.End;
        if (at < text.Length && text[at] == '\r' && at + 1 < text.Length && text[at + 1] == '\n') return at + 2;
        return at < text.Length && (text[at] == '\r' || text[at] == '\n') ? at + 1 : at;
    }

    /// <summary>
    /// What was made, as the editor gets it: in the order the items were sorted in, what is written the same way being
    /// one item — two types of a name that are not in scope are told apart by where each is.
    /// </summary>
    private static IReadOnlyList<CompletionItem>? Listed(Making making, IEnumerable<CompletionItem?> items,
        out IReadOnlyList<IReadOnlyList<ISymbol>>? described, out IReadOnlyList<string?>? imported)
    {
        var made = items.Where(item => item != null).Select(item => item!)
            .OrderBy(item => item.SortText, StringComparer.Ordinal).DistinctBy(item => item.Label + " " + item.Detail).ToList();
        described = made.Count == 0 ? null : making.Described;
        imported = made.Count == 0 ? null : making.Imported;
        return made.Count == 0 ? null : made;
    }

    /// <summary>
    /// What an item of C# is about: each way there is to write it, with what its documentation says. For a type that is not
    /// in scope, with the <c>@using</c> line that choosing the item writes (<paramref name="imported"/>).
    /// </summary>
    public static string Describe(IReadOnlyList<ISymbol> symbols, string? imported = null)
    {
        var documentation = string.Join("\n\n", symbols.Select(symbol => symbol is INamedTypeSymbol type
            ? SymbolText.Documentation(SymbolText.TypeLine(type), type)
            : SymbolText.Documentation(symbol.ToDisplayString(Declared), symbol)));
        if (imported == null) return documentation;
        return (documentation.Length == 0 ? string.Empty : documentation + "\n\n") + "**接受后在本文件顶部加一行** `" + imported + "`。";
    }

    // --- the types that are not in scope ---

    /// <summary>
    /// The namespaces of the types of this name the project can bring into scope: what a missing type could be
    /// imported from, for a quick fix ("添加 @using System.Text").
    /// </summary>
    public static IReadOnlyList<string> NamespacesWithType(Compilation compilation, string name)
    {
        var namespaces = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var candidate in NotInScope(compilation))
        {
            if (!string.Equals(candidate.Name, name, StringComparison.Ordinal) || candidate.Type.ContainingNamespace.IsGlobalNamespace) continue;
            var ns = candidate.Type.ContainingNamespace.ToDisplayString();
            if (seen.Add(ns)) namespaces.Add(ns);
        }
        return namespaces;
    }

    private readonly record struct Importable(string Name, INamedTypeSymbol Type);

    private static readonly ConditionalWeakTable<Compilation, Importable[]> Outside = new();

    /// <summary>
    /// The types the project can bring into scope by the name they are written with: those of every assembly it references
    /// and its own — the assemblies reached only through a forwarded type included — as the compilation of the project's C#
    /// has them. Made once per compilation, the first time a list asks: what the references hold is thousands, and listing
    /// them is a few milliseconds. Left out is what only its own assembly can use, of the references.
    /// </summary>
    private static Importable[] NotInScope(Compilation compilation)
        => Outside.GetValue(compilation, static compilation =>
        {
            var assemblies = new HashSet<IAssemblySymbol>(SymbolEqualityComparer.Default);
            foreach (var module in compilation.Assembly.Modules)
                foreach (var assembly in module.ReferencedAssemblySymbols) assemblies.Add(assembly);
            assemblies.Add(compilation.Assembly);
            var types = new List<Importable>();
            foreach (var assembly in assemblies) Declared(assembly.GlobalNamespace, types);
            return [.. types];

            static void Declared(INamespaceSymbol ns, List<Importable> types)
            {
                foreach (var type in ns.GetTypeMembers())
                {
                    if (type.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal) || type.IsImplicitlyDeclared) continue;
                    types.Add(new Importable(type.Name, type.OriginalDefinition));
                }
                foreach (var child in ns.GetNamespaceMembers()) Declared(child, types);
            }
        });

    // --- the file as the cursor leaves it ---

    /// <summary>
    /// The file as far as the cursor, with a name where the cursor is (where none is written yet it is one letter, and
    /// where one is it is one more: the compiler is to see the cursor in a name, not behind one), closed as the cursor
    /// leaves it open, and with the file's <c>@code</c> after it when the cursor is before it: what the template can
    /// write is in there.
    /// </summary>
    private static string Probe(string text, int offset, CodePlace place)
    {
        var probe = new StringBuilder(text, 0, offset, offset + place.Closers.Length + 64);
        probe.Append('x');
        probe.Append(place.Closers);
        if (place.Kind != CodeKind.Code && CodeAfter(text, offset) is { } code) probe.Append("\n\n").Append(code);
        return probe.ToString();
    }

    /// <summary>
    /// The <c>@code</c> block of a file after an offset, as what reads as a whole one: "@code" at the start of a line
    /// and its "{", to the "}" that closes it, with as many "}" as are missing when it is not closed yet. Null when
    /// there is none.
    /// </summary>
    private static string? CodeAfter(string text, int offset)
    {
        for (var i = offset; i < text.Length; i++)
        {
            if (text[i] != '@' || !AtLineStart(text, i) || !Word(text, i + 1, "code")) continue;
            var brace = i + 5;
            while (brace < text.Length && char.IsWhiteSpace(text[brace])) brace++;
            if (brace >= text.Length || text[brace] != '{') continue;
            var end = CsLex.SkipBalanced(text, brace, '{', '}');
            if (end < 0)
            {
                for (var missing = 1; missing <= 64; missing++)
                {
                    if (CsLex.SkipBalanced(text + new string('}', missing), brace, '{', '}') >= 0) return text[i..] + new string('}', missing);
                }
                return null;
            }
            return text[i..end];
        }
        return null;
    }

    private static bool AtLineStart(string text, int at)
    {
        for (var i = at - 1; i >= 0 && text[i] != '\n'; i--)
        {
            if (!char.IsWhiteSpace(text[i])) return false;
        }
        return true;
    }

    private static bool Word(string text, int at, string word) => at + word.Length <= text.Length && string.CompareOrdinal(text, at, word, 0, word.Length) == 0;

    // --- what the cursor is in, as the compiler reads it ---

    private enum Where
    {
        /// <summary>A name being declared, or inside a literal or a comment: nothing is written there that means something.</summary>
        Nothing,

        /// <summary>The name of an attribute: a type, written without "Attribute".</summary>
        Attribute,

        /// <summary>A type.</summary>
        Type,

        /// <summary>A member of a type, where it is declared: a type, or a word that says what kind of member it is.</summary>
        Declaration,

        /// <summary>A property of the object made next to it: "new Row { Key = … }".</summary>
        Initializer,

        /// <summary>An expression.</summary>
        Expression,
    }

    private readonly record struct Place(Where At, bool Construct, bool Variable);

    private static Place Nothing => new(Where.Nothing, false, false);

    private static Place WhereAt(SyntaxToken token, int position)
    {
        if (token.Kind() is SyntaxKind.StringLiteralToken or SyntaxKind.CharacterLiteralToken or SyntaxKind.NumericLiteralToken or SyntaxKind.InterpolatedStringTextToken
            || InComment(token, position))
            return Nothing;
        var node = token.Parent;
        // Through what is only a name, "System.Collections" or "int?": what it is in says what is written there.
        var named = false;
        while (node is IdentifierNameSyntax or GenericNameSyntax or QualifiedNameSyntax or AliasQualifiedNameSyntax or PredefinedTypeSyntax or ArrayTypeSyntax
                   or NullableTypeSyntax or PointerTypeSyntax or TupleTypeSyntax or RefTypeSyntax or ScopedTypeSyntax or OmittedTypeArgumentSyntax)
        {
            named = true;
            node = node.Parent;
        }
        // A name all by itself is one being declared: of a variable, a parameter, a member. Nothing is suggested for it.
        if (!named) return node is VariableDeclaratorSyntax or ParameterSyntax or ForEachStatementSyntax or TypeParameterSyntax or EnumMemberDeclarationSyntax
                or SingleVariableDesignationSyntax or ParenthesizedVariableDesignationSyntax or FromClauseSyntax or JoinIntoClauseSyntax or QueryContinuationSyntax
                or UsingDirectiveSyntax or NamespaceDeclarationSyntax or MemberDeclarationSyntax or AccessorDeclarationSyntax
            ? Nothing
            : new Place(Where.Expression, false, false);
        // The name of an attribute: "[State]", "[…(.Obsolete]".
        if (node is AttributeSyntax) return new Place(Where.Attribute, false, false);
        // "new Row { Key = …", "new Row { Key": the name is a property of what is made.
        if (node is AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax initializer } ? Made(initializer.Parent)
            : node is InitializerExpressionSyntax && Made(node.Parent)) return new Place(Where.Initializer, false, false);
        // A type is written to the right of "is" and "as", after "new", and where a variable, a parameter or a member says what it holds.
        if (node is BinaryExpressionSyntax && (node.Kind() is SyntaxKind.IsExpression or SyntaxKind.AsExpression)) return new Place(Where.Type, false, false);
        if (node is ObjectCreationExpressionSyntax) return new Place(Where.Type, true, false);
        if (node is ForEachStatementSyntax) return new Place(Where.Type, false, true);
        if (node is VariableDeclarationSyntax { Parent: LocalDeclarationStatementSyntax or ForStatementSyntax or UsingStatementSyntax or FixedStatementSyntax })
            return new Place(Where.Type, false, true);
        // A member that does not read as one yet ("private ", or a line of its own): a type comes there, or another modifier.
        if (node is IncompleteMemberSyntax) return new Place(Where.Declaration, false, false);
        return node is ParameterSyntax or VariableDeclarationSyntax or TypeOfExpressionSyntax or DefaultExpressionSyntax or CastExpressionSyntax
                   or SimpleBaseTypeSyntax or TypeArgumentListSyntax or CatchDeclarationSyntax or TypePatternSyntax or DeclarationPatternSyntax or TupleElementSyntax
                   or TypeParameterConstraintSyntax or StackAllocArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax or MemberDeclarationSyntax
            ? new Place(Where.Type, false, false)
            : new Place(Where.Expression, false, false);
    }

    /// <summary>
    /// True where statements are written: in the body of a method, of an accessor, of a local function or of a lambda.
    /// The initializer of a member is not one, for all that it is in <c>@code</c>. In the template, what the cursor is
    /// in is a lambda Arazor made around the expression, where a statement is not what is written: a lambda counts
    /// only where the user wrote it, in the piece of the file the cursor is in (<paramref name="written"/>).
    /// </summary>
    private static bool WrittenStatements(SemanticModel model, int position, SyntaxTree tree, TextSpan written, bool inCode)
    {
        for (var symbol = model.GetEnclosingSymbol(position); symbol != null; symbol = symbol.ContainingSymbol)
        {
            if (symbol is not IMethodSymbol method) continue;
            if (method.MethodKind is not (MethodKind.AnonymousFunction or MethodKind.LocalFunction)) return inCode;
            // Where it begins: Arazor's lambda begins before the expression it is made around, the user's inside it.
            if (symbol.Locations.Any(where => where.SourceTree == tree && written.Contains(where.SourceSpan.Start))) return true;
        }
        return false;
    }

    /// <summary>True of a "new Type(…)" or "new()", or of the braces that say what is set in what it makes.</summary>
    private static bool Made(SyntaxNode? node) => node is ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax;

    /// <summary>True of a position in a comment: which is in the trivia around a token, not in the token itself.</summary>
    private static bool InComment(SyntaxToken token, int position)
    {
        foreach (var trivia in token.LeadingTrivia)
        {
            if (In(trivia, position)) return true;
        }
        foreach (var trivia in token.GetPreviousToken().TrailingTrivia)
        {
            if (In(trivia, position)) return true;
        }
        return false;

        static bool In(SyntaxTrivia trivia, int position)
            => trivia.Span.Contains(position) && trivia.Kind() is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia
                   or SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia;
    }

    // --- what the compiler says is there ---

    /// <summary>
    /// The symbols that can be written by name, a list for each name: what there is more than one of (the ways to
    /// call a method) is told of one item. Left out is what cannot be written by name, and what Arazor made up for
    /// the class: its names begin with two "_".
    /// </summary>
    private static IEnumerable<IReadOnlyList<ISymbol>> Named(IEnumerable<ISymbol> symbols)
    {
        var byName = new Dictionary<string, List<ISymbol>>(StringComparer.Ordinal);
        foreach (var symbol in symbols)
        {
            if (symbol.Name.StartsWith("__", StringComparison.Ordinal) || (!symbol.CanBeReferencedByName && symbol is not INamespaceSymbol)) continue;
            if (symbol is IMethodSymbol method && method.MethodKind is not (Microsoft.CodeAnalysis.MethodKind.Ordinary or Microsoft.CodeAnalysis.MethodKind.ReducedExtension)) continue;
            if (!byName.TryGetValue(symbol.Name, out var group)) byName[symbol.Name] = group = [];
            group.Add(symbol);
        }
        foreach (var group in byName.Values) yield return group;
    }

    /// <summary>The type the cursor is in, or a type it is in.</summary>
    private static INamedTypeSymbol? Own(SemanticModel model, int position)
    {
        for (var symbol = model.GetEnclosingSymbol(position); symbol != null; symbol = symbol.ContainingSymbol)
        {
            if (symbol is INamedTypeSymbol type) return type;
        }
        return null;
    }

    private static bool DeclaredIn(ISymbol symbol, INamedTypeSymbol? own)
    {
        for (var type = own; type != null; type = type.ContainingType)
        {
            if (SymbolEqualityComparer.Default.Equals(symbol.ContainingType, type)) return true;
        }
        return false;
    }

    /// <summary>Where a type is: "Avalonia.Controls.TextBox", "App.Views.Page.Row", "System.Collections.Generic.List".</summary>
    internal static string WhereOf(INamedTypeSymbol type)
        => (type.ContainingNamespace.IsGlobalNamespace ? string.Empty : type.ContainingNamespace.ToDisplayString() + ".") + type.ToDisplayString(InItsType);

    internal static int KindOf(INamedTypeSymbol type) => type.TypeKind switch
    {
        TypeKind.Interface => Kinds.Interface,
        TypeKind.Struct => Kinds.Struct,
        TypeKind.Enum => Kinds.Enum,
        _ => Kinds.Class,
    };

    private static bool IsAttribute(INamedTypeSymbol type)
    {
        for (var here = type; here != null && here.TypeKind == TypeKind.Class; here = here.BaseType)
        {
            if (here is { Name: "Attribute", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } }) return true;
        }
        return false;
    }

    /// <summary>
    /// Makes the items of one place, each with what it names kept for when the editor asks about it. Only what is
    /// typed of the name so far (<paramref name="prefix"/>) is made: what is not the beginning of it is nothing to
    /// the editor, and its details would be made for nothing. <paramref name="import"/> says where a type that is not in
    /// scope is imported by, when the list comes to have one.
    /// </summary>
    private sealed class Making(string path, DocumentText document, Compilation compilation, TextRange range, string prefix, Func<ImportSpot> import)
    {
        private bool Matches(string label) => label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

        /// <summary>What each item of C# names, in the order the items were made in.</summary>
        public readonly List<IReadOnlyList<ISymbol>> Described = [];

        /// <summary>
        /// The <c>@using</c> line choosing an item of <see cref="Described"/> writes at the top of the file, for an item that is
        /// a type not in scope; null for every other.
        /// </summary>
        public readonly List<string?> Imported = [];

        private CompletionItem? Item(string label, int kind, string? detail, string bucket, IReadOnlyList<ISymbol>? symbols, string? text = null, bool snippet = false,
            IReadOnlyList<TextChange>? additional = null, string? import = null)
        {
            if (!Matches(label)) return null;
            // Known to be described later: for the one item the editor shows, not now for two thousand.
            var describe = -1;
            if (symbols != null)
            {
                describe = Described.Count;
                Described.Add(symbols);
                Imported.Add(import);
            }
            // The list is kept in the order of the buckets; in one, what is not a method is before the methods.
            return new CompletionItem(label, kind, detail, null, bucket + label, text ?? label, snippet, range)
            {
                Key = describe < 0 ? null : new CompletionKey(path, describe),
                Additional = additional ?? [],
            };
        }

        // --- after a "." ---

        public IEnumerable<CompletionItem?> Members(SemanticModel model, SyntaxToken token, int position)
        {
            // What stands before the dot: a value, a type, a namespace.
            var receiver = token.Parent?.Parent switch
            {
                MemberAccessExpressionSyntax access => access.Expression,
                QualifiedNameSyntax qualified => qualified.Left,
                // "value?.Member": what is before the "?".
                MemberBindingExpressionSyntax { Parent: ConditionalAccessExpressionSyntax conditional } => conditional.Expression,
                _ => null,
            };
            if (receiver == null) yield break;
            var written = model.GetSymbolInfo(receiver).Symbol;
            // "using RowOf = App.Row; RowOf.Max": what the name is another name for.
            if (written is IAliasSymbol alias) written = alias.Target;
            INamespaceOrTypeSymbol? container = written as INamespaceSymbol;
            // What a "TextBox?" has is what a TextBox has: not everything in it is "?" too.
            container ??= model.GetTypeInfo(receiver).Type switch
            {
                INamedTypeSymbol named => named.WithNullableAnnotation(NullableAnnotation.None),
                IArrayTypeSymbol array => array.WithNullableAnnotation(NullableAnnotation.None),
                var other => other,
            };
            if (container == null || container is IErrorTypeSymbol) yield break;
            // A type before the dot is used through its static members; anything else is a value, and has what is not static.
            var @static = written is INamedTypeSymbol;
            var found = container is INamespaceSymbol
                ? model.LookupNamespacesAndTypes(position, container)
                : model.LookupSymbols(position, container, includeReducedExtensionMethods: true);
            foreach (var group in Named(found))
            {
                var first = group[0];
                var constant = first is IFieldSymbol { HasConstantValue: true };
                if (first is INamespaceSymbol) yield return Namespace(first);
                else if (first is INamedTypeSymbol type) yield return Type(type, "4");
                else if (@static ? first.IsStatic || constant : !first.IsStatic || constant)
                    // What the type itself declares, what the types before it have, what is added from outside.
                    yield return Member(group, first is IMethodSymbol { ReducedFrom: not null } ? "3" : DeclaredIn(first, container as INamedTypeSymbol) ? "1" : "2");
            }
        }

        // --- everywhere else ---

        public IEnumerable<CompletionItem?> In(SemanticModel model, SyntaxToken token, int position, CodePlace place, bool afterSign, SyntaxTree tree, TextSpan written)
        {
            // In the argument list of a call: the names of the parameters that can still be named.
            foreach (var named in ArgumentNames(model, token, position)) yield return named;
            // Typing "override" in a class: the members of its base type that can be overridden, with their signatures.
            if (OverrideAt(model, token, position, tree) is { } overrides) { foreach (var item in overrides) yield return item; yield break; }
            var where = WhereAt(token, position);
            switch (where.At)
            {
                case Where.Nothing:
                    yield break;
                case Where.Attribute:
                    foreach (var type in model.LookupNamespacesAndTypes(position).OfType<INamedTypeSymbol>())
                    {
                        if (!IsAttribute(type)) continue;
                        // Written without what every one of them ends in.
                        yield return Type(type, "1", type.Name.EndsWith("Attribute", StringComparison.Ordinal) ? type.Name[..^"Attribute".Length] : type.Name);
                    }
                    yield break;
                // In a list ("new List<Row> { … }") an element is written, which is an expression: read on.
                case Where.Initializer when Settable(model, token, position) is { } settable:
                    foreach (var item in settable) yield return item;
                    yield break;
                case Where.Type:
                case Where.Declaration:
                    foreach (var item in Types(model, position, where.Construct)) yield return item;
                    foreach (var item in Out(model, position, where.Construct)) yield return item;
                    if (where.Variable) yield return Item("var", Kinds.Keyword, null, "1", null);
                    if (where.At == Where.Declaration)
                    {
                        foreach (var word in Declaring.Where(Matches)) yield return Item(word, Kinds.Keyword, null, "1", null);
                    }
                    yield break;
            }

            // An expression: what is around first, then the types, then the words.
            var own = Own(model, position);
            foreach (var group in Named(model.LookupSymbols(position)))
            {
                var first = group[0];
                // The types and the namespaces in scope are told of below, the types by the name they are written with.
                if (first is INamespaceSymbol || first is INamedTypeSymbol && !DeclaredIn(first, own)) continue;
                var bucket = first switch
                {
                    ILocalSymbol or IParameterSymbol or IRangeVariableSymbol or ITypeParameterSymbol => "1",
                    _ when DeclaredIn(first, own) => "2",
                    _ => "6",
                };
                // An extension method is written after a dot; so is what the base types have that is static.
                if (bucket == "6" && (first.IsStatic || first is IMethodSymbol { IsExtensionMethod: true })) continue;
                yield return first is INamedTypeSymbol type ? Type(type, bucket) : Member(group, bucket);
            }
            foreach (var item in Types(model, position, false)) yield return item;
            // What is not in scope, behind everything that is: a letter or two more and the list is the one type looked for.
            foreach (var item in Out(model, position, false)) yield return item;
            // The words of the language, the most likely to be written first: those that begin a statement where statements are written.
            var statements = WrittenStatements(model, position, tree, written, place.Kind == CodeKind.Code);
            var rank = 0;
            foreach (var word in (statements ? Statements.Concat(Expressions) : Expressions).Where(Matches))
                yield return Item(word, Kinds.Keyword, null, "3" + (rank++).ToString("00", CultureInfo.InvariantCulture), null);
            // Right after an "@" in text a block begins too.
            if (afterSign && place.Kind == CodeKind.Text)
            {
                foreach (var (word, snippet) in Blocks.Where(block => Matches(block.Word))) yield return Item(word, Kinds.Keyword, null, "0", null, snippet, true);
            }
        }

        /// <summary>
        /// The names of the parameters that can be given as named arguments where the cursor is: inside the argument
        /// list of a call or a construction whose symbol the compiler knows. A parameter already named before the
        /// cursor is not offered again; a name that is already written takes its place through the usual prefix.
        /// </summary>
        private IEnumerable<CompletionItem?> ArgumentNames(SemanticModel model, SyntaxToken token, int position)
        {
            var list = token.Parent?.AncestorsAndSelf().OfType<ArgumentListSyntax>().FirstOrDefault()
                       ?? (token.Parent as ArgumentListSyntax);
            if (list == null) yield break;
            var symbols = new List<IMethodSymbol>();
            if (list.Parent is InvocationExpressionSyntax invocation)
            {
                if (model.GetSymbolInfo(invocation).Symbol is IMethodSymbol called) symbols.Add(called);
                symbols.AddRange(model.GetSymbolInfo(invocation).CandidateSymbols.OfType<IMethodSymbol>());
                symbols.AddRange(model.GetMemberGroup(invocation.Expression).OfType<IMethodSymbol>());
            }
            else if (list.Parent is ObjectCreationExpressionSyntax creation)
            {
                if (model.GetSymbolInfo(creation).Symbol is IMethodSymbol made) symbols.Add(made);
                symbols.AddRange(model.GetSymbolInfo(creation).CandidateSymbols.OfType<IMethodSymbol>());
            }
            if (symbols.Count == 0) yield break;

            var at = 0;
            foreach (var argument in list.Arguments)
            {
                if (argument.FullSpan.Contains(position)) break;
                at++;
            }
            if (at >= list.Arguments.Count && position > list.CloseParenToken.SpanStart) yield break;
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var argument in list.Arguments)
                if (argument.NameColon is { Name.Identifier.ValueText: var usedName }) used.Add(usedName);
            var offered = new HashSet<string>(StringComparer.Ordinal);
            foreach (var symbol in symbols)
            {
                for (var i = Math.Min(at, symbol.Parameters.Length); i < symbol.Parameters.Length; i++)
                {
                    var parameter = symbol.Parameters[i];
                    if (used.Contains(parameter.Name) || !offered.Add(parameter.Name)) continue;
                    var item = Item(parameter.Name, Kinds.Variable, parameter.Type.ToDisplayString(Minimal), "0" + i.ToString("00", CultureInfo.InvariantCulture),
                        [parameter], text: parameter.Name + ": $0", snippet: true);
                    if (item != null) yield return item;
                }
            }
        }

        /// <summary>
        /// Where "override" is being typed at the top of a member body: the overridable methods of the base type,
        /// each as a full declaration with an empty body. Null everywhere else.
        /// </summary>
        private IReadOnlyList<CompletionItem>? OverrideAt(SemanticModel model, SyntaxToken token, int position, SyntaxTree tree)
        {
            if (prefix.Length == 0 || !"override".StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
            var text = tree.GetText();
            var lineStart = position;
            while (lineStart > 0 && text[lineStart - 1] != '\n' && text[lineStart - 1] != '\r') lineStart--;
            // What stands before the word being typed, on its line: only modifiers mean this is a member declaration.
            var before = text.ToString(TextSpan.FromBounds(lineStart, Math.Max(lineStart, position - prefix.Length))).Trim();
            // Only modifiers (or nothing) stand before what is being typed on this line.
            foreach (var word in before.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (word is not ("public" or "protected" or "internal" or "private" or "static" or "sealed" or "async" or "unsafe" or "new" or "extern" or "partial" or "override"))
                    return null;
            var type = model.GetEnclosingSymbol(position) as INamedTypeSymbol;
            type ??= (token.Parent?.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().FirstOrDefault() is { } decl ? model.GetDeclaredSymbol(decl) : null) as INamedTypeSymbol;
            if (type == null) return null;
            var items = new List<CompletionItem>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var b = type.BaseType; b != null; b = b.BaseType)
            {
                foreach (var method in b.GetMembers().OfType<IMethodSymbol>())
                {
                    if (method.MethodKind != MethodKind.Ordinary || method.IsStatic || method.IsGenericMethod || method.IsSealed || method.DeclaredAccessibility == Accessibility.Private) continue;
                    if (!method.IsVirtual && !method.IsOverride && !method.IsAbstract) continue;
                    var key = method.Name + "(" + string.Join(",", method.Parameters.Select(parameter => parameter.Type.ToDisplayString())) + ")";
                    if (!seen.Add(key)) continue;
                    if (type.GetMembers(method.Name).OfType<IMethodSymbol>().Any(own => own.Parameters.Length == method.Parameters.Length &&
                            own.Parameters.Select(p => p.Type.ToDisplayString()).SequenceEqual(method.Parameters.Select(p => p.Type.ToDisplayString())))) continue;
                    var signature = AccessibilityWord(method.DeclaredAccessibility) + " override " + method.ReturnType.ToDisplayString(Minimal) + " " + method.Name + "(" +
                                    string.Join(", ", method.Parameters.Select(ParameterText)) + ")\n{\n    $0\n}";
                    items.Add(new CompletionItem(method.Name + "()", Kinds.Method, "override " + method.ReturnType.ToDisplayString(Minimal) + " " + method.Name, null,
                        "0" + method.Name, signature, true, range) { Key = null });
                }
            }
            return items;
        }

        private static string ParameterText(IParameterSymbol parameter)
        {
            var prefix = parameter.RefKind switch { RefKind.Ref => "ref ", RefKind.Out => "out ", RefKind.In => "in ", _ => parameter.IsParams ? "params " : string.Empty };
            return prefix + parameter.Type.ToDisplayString(Minimal) + " " + parameter.Name;
        }

        private static string AccessibilityWord(Accessibility accessibility) => accessibility switch
        {
            Accessibility.Public => "public", Accessibility.Protected => "protected", Accessibility.Internal => "internal",
            Accessibility.ProtectedOrInternal => "protected internal", Accessibility.ProtectedAndInternal => "private protected", _ => "private",
        };

        private IEnumerable<CompletionItem?> Types(SemanticModel model, int position, bool construct)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var assembly = model.Compilation.Assembly;
            // What the namespaces in scope hold, and the types the types around declare.
            foreach (var symbol in model.LookupNamespacesAndTypes(position).Concat(model.LookupSymbols(position).OfType<INamedTypeSymbol>()))
            {
                // Two of a name are one to write; which one it is, the compiler says.
                if (!seen.Add(symbol.Name)) continue;
                if (symbol is INamespaceSymbol) yield return Namespace(symbol);
                else if (symbol is INamedTypeSymbol type)
                {
                    // After "new": what can be made.
                    if (construct && (type.TypeKind is TypeKind.Interface or TypeKind.Enum || type.IsAbstract || type.IsStatic)) continue;
                    yield return Type(type, SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, assembly) ? "4" : "5", Keywords.GetValueOrDefault(type.SpecialType));
                }
            }
        }

        /// <summary>
        /// The types that are not in scope where the cursor is, of all the project can bring into scope (<see cref="NotInScope"/>):
        /// once three letters of the name are typed — for less, every list would have a hundred — after everything that is in
        /// scope, forty at the most. The project's own first, then those whose name begins as typed, then the shorter names.
        /// Chosen, one is written with the <c>@using</c> line that brings it in scope, at the top of the file.
        /// </summary>
        private IEnumerable<CompletionItem?> Out(SemanticModel model, int position, bool construct)
        {
            if (prefix.Length < 3) yield break;
            var own = compilation.Assembly;
            var found = new List<INamedTypeSymbol>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            // The names that are in scope, which are offered already by the name they are written with.
            var inScope = model.LookupNamespacesAndTypes(position).Select(symbol => symbol.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var (name, type) in NotInScope(compilation))
            {
                if (!Matches(name) || type.TypeKind == TypeKind.Error || inScope.Contains(name)) continue;
                // What only its own assembly can use is the project's to offer; one item for what is written the same way,
                // the same name in the same namespace whatever the number of its type parameters.
                var mine = SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, own);
                if (type.DeclaredAccessibility != Accessibility.Public && !(type.DeclaredAccessibility == Accessibility.Internal && mine)) continue;
                if (!seen.Add(name + " " + type.ContainingNamespace.ToDisplayString())) continue;
                // After "new": what can be made.
                if (construct && (type.TypeKind is TypeKind.Interface or TypeKind.Enum || type.IsAbstract || type.IsStatic)) continue;
                found.Add(type);
            }
            if (found.Count == 0) yield break;
            var spot = import();
            var rank = 0;
            foreach (var type in found.OrderBy(type => (SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, own) ? 0 : 1,
                         type.Name.StartsWith(prefix, StringComparison.Ordinal) ? 0 : 1, type.Name.Length, type.Name)).Take(40))
            {
                var ns = type.ContainingNamespace.ToDisplayString();
                yield return Item(type.Name, KindOf(type), WhereOf(type), "8" + (rank++).ToString("D2", CultureInfo.InvariantCulture), [type],
                    additional: [new TextChange(document.RangeOf(spot.Offset, 0), spot.Head + ns + spot.Tail)],
                    import: spot.Head + ns + spot.Terminator);
            }
        }

        /// <summary>
        /// What can be set in "new Type { … }": the properties that have a setter, the fields that are not readonly. Null
        /// where what is made has an "Add" ("new List&lt;Row&gt; { … }"): its elements are written in the braces, not its
        /// properties.
        /// </summary>
        private IEnumerable<CompletionItem?>? Settable(SemanticModel model, SyntaxToken token, int position)
        {
            var made = token.Parent?.FirstAncestorOrSelf<ExpressionSyntax>(node => node is ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax);
            if (made == null) return null;
            // Asked of the "new" itself, then of the type's name: what is written in the braces does not read as a whole yet.
            var type = model.GetTypeInfo(made).Type as INamedTypeSymbol;
            if (type == null && made is ObjectCreationExpressionSyntax { Type: var named }) type = model.GetSymbolInfo(named).Symbol as INamedTypeSymbol;
            if (type == null) return null;
            if (model.LookupSymbols(position, type, "Add", includeReducedExtensionMethods: true).OfType<IMethodSymbol>().Any(add => !add.IsStatic && add.Parameters.Length == 1))
                return null;
            return Named(model.LookupSymbols(position, type)).Where(group => Matches(group[0].Name) && !group[0].IsStatic && CanBeSet(group[0], model, position, type))
                .Select(group => Member(group, "1"));
        }

        /// <summary>
        /// What the braces of a "new" take: a field that is not readonly, a property whose setter the one writing there
        /// can reach — not one that only the type itself sets.
        /// </summary>
        private static bool CanBeSet(ISymbol member, SemanticModel model, int position, INamedTypeSymbol made)
            => member is IFieldSymbol field ? !field.IsReadOnly
                : member is IPropertySymbol { SetMethod: { } set }
                    && (Own(model, position) is { } own
                        ? model.Compilation.IsSymbolAccessibleWithin(set, own, made)
                        : set.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal);

        // --- one item ---

        private CompletionItem? Namespace(ISymbol ns) => Matches(ns.Name) ? Item(ns.Name, Kinds.Module, null, "7", null) : null;

        private CompletionItem? Type(INamedTypeSymbol type, string bucket, string? label = null)
        {
            // What is typed of the name decides first: where the type comes from is not made for the rest.
            if (!Matches(label ?? type.Name)) return null;
            return Item(label ?? type.Name, KindOf(type), WhereOf(type), bucket, [type]);
        }

        private CompletionItem? Member(IReadOnlyList<ISymbol> group, string bucket)
        {
            var first = group[0];
            if (!Matches(first.Name)) return null;
            // "void Enter()", and when there is more than one way to call it.
            if (first is IMethodSymbol)
            {
                var detail = first.ToDisplayString(Called);
                if (group.Count > 1) detail += " (+" + (group.Count - 1) + (group.Count == 2 ? " overload)" : " overloads)");
                return Item(first.Name, Kinds.Method, detail, bucket + "2", group);
            }
            // What it holds: "int", "Avalonia.Controls.TextBox?".
            var type = first switch
            {
                IPropertySymbol property => property.Type,
                IFieldSymbol field => field.Type,
                IEventSymbol @event => @event.Type,
                ILocalSymbol local => local.Type,
                IParameterSymbol parameter => parameter.Type,
                _ => null,
            };
            var kind = first switch
            {
                IPropertySymbol => Kinds.Property,
                IFieldSymbol field => field.HasConstantValue ? field.ContainingType?.TypeKind == TypeKind.Enum ? Kinds.EnumMember : Kinds.Constant : Kinds.Field,
                IEventSymbol => Kinds.Event,
                ITypeParameterSymbol => Kinds.TypeParameter,
                _ => Kinds.Variable,
            };
            // The members of an enum are kept in the order of what they count, which is the order they are declared in.
            var order = first is IFieldSymbol { ContainingType.TypeKind: TypeKind.Enum, ConstantValue: not null } counted ? Counted(counted) : string.Empty;
            return Item(first.Name, kind, type?.ToDisplayString(Minimal), bucket + "1" + order, group);
        }

        /// <summary>What an enum's member counts, as nineteen digits: they are all of one length, and so keep their order as text.</summary>
        private static string Counted(IFieldSymbol member)
            => member.ConstantValue switch
            {
                ulong number => number.ToString("D19", CultureInfo.InvariantCulture),
                { } value => Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString("D19", CultureInfo.InvariantCulture),
                _ => string.Empty,
            };
    }
}
