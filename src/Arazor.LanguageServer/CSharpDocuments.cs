using System;
using System.Linq;
using Arazor.Generator;
using Arazor.LanguageServer.Projects;
using Microsoft.CodeAnalysis;

namespace Arazor.LanguageServer;

/// <summary>Answers about a C# file the editor has open, from the compilation that includes what the editor has.</summary>
internal static class CSharpDocuments
{
    /// <summary>The name at an offset in a C# document, or null where it is not on a name the compiler knows.</summary>
    public static CSharpDocumentPoint? At(MarkupSnapshot markup, DocumentText document, string path, int offset)
    {
        var compilation = markup.Compiled ?? markup.UserCompilation;
        var tree = compilation.SyntaxTrees.FirstOrDefault(candidate => Paths.Comparison.Equals(candidate.FilePath, path));
        if (tree == null || tree.GetText().ToString() != document.Text) return null;
        var text = document.Text;
        if (offset > 0 && offset <= text.Length && IsNameCharacter(text[offset - 1]) &&
            (offset == text.Length || !IsNameCharacter(text[offset]))) offset--;
        var root = tree.GetRoot();
        if (offset < 0 || offset >= root.FullSpan.End) return null;
        var token = root.FindToken(offset);
        // What comes after a space, a comment or the last character of a line is the next token, which is elsewhere:
        // nothing is there. The end of a name is on the name still (the line above).
        if (token.Span.End <= offset || token.SpanStart > offset) return null;
        var model = compilation.GetSemanticModel(tree);
        ISymbol? symbol = token.Parent == null ? null : model.GetDeclaredSymbol(token.Parent);
        symbol ??= token.Parent == null ? null : model.GetSymbolInfo(token.Parent).Symbol;
        if (symbol is IAliasSymbol alias) symbol = alias.Target;
        if (symbol == null) return null;
        return new CSharpDocumentPoint(symbol, token, tree);
    }

    public static HoverResult? Hover(MarkupSnapshot markup, DocumentText document, string path, int offset)
    {
        if (At(markup, document, path, offset) is not { } point) return null;
        var markdown = CSharpCompletion.Describe(new[] { point.Symbol });
        return string.IsNullOrEmpty(markdown)
            ? null
            : new HoverResult(markdown, document.RangeOf(point.Token.SpanStart, point.Token.Span.Length));
    }

    /// <param name="provided">Whether what is declared in a referenced assembly is said to be in a document the service provides.</param>
    public static System.Collections.Generic.IReadOnlyList<DefinitionPlace>? Definition(
        MarkupSnapshot markup, DocumentText document, string path, int offset, bool provided = true,
        System.Collections.Generic.IReadOnlyList<MarkupSnapshot>? others = null)
    {
        if (At(markup, document, path, offset) is not { } point) return null;
        return Arazor.LanguageServer.Definition.At(markup, ArzFile.None, NamedAt(point), provided, others);
    }

    /// <summary>A name in a C# document as <see cref="Naming.At"/> says of one in a view: what it names, the token it is written as.</summary>
    public static Named NamedAt(CSharpDocumentPoint point)
        => new(new Written(point.Token.SpanStart, point.Token.Span.Length))
        {
            Symbol = point.Symbol,
            Tree = point.Tree,
            Tokens = new[] { point.Token },
        };

    /// <summary>The signatures of the call the offset is in the arguments of, or null where it is in none.</summary>
    public static SignatureHelpResult? Signatures(MarkupSnapshot markup, DocumentText document, string path, int offset)
    {
        var compilation = markup.Compiled ?? markup.UserCompilation;
        var tree = compilation.SyntaxTrees.FirstOrDefault(candidate => Paths.Comparison.Equals(candidate.FilePath, path));
        if (tree == null || tree.GetText().ToString() != document.Text) return null;
        var full = tree.GetRoot().FullSpan;
        return global::Arazor.LanguageServer.Signatures.At(compilation, tree, offset, full.Start, full.End);
    }

    private static bool IsNameCharacter(char c) => char.IsLetterOrDigit(c) || c == '_';
}

internal sealed record CSharpDocumentPoint(ISymbol Symbol, SyntaxToken Token, SyntaxTree Tree);
