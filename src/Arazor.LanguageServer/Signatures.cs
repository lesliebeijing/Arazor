using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Arazor.LanguageServer;

/// <summary>
/// One way to call what is called: its signature, with where in it each parameter is written (<see cref="Parameters"/>:
/// the name, and the characters of the label that are it), and what its documentation says of it and of each parameter.
/// </summary>
public sealed record SignatureItem(string Label, IReadOnlyList<(string Name, int Start, int End)> Parameters, string? Documentation,
    IReadOnlyList<string?> ParameterDocumentation);

/// <summary>The ways to call what is called where the cursor is, and the parameter of them the cursor is in.</summary>
public sealed record SignatureHelpResult(IReadOnlyList<SignatureItem> Signatures, int ActiveSignature, int ActiveParameter);

/// <summary>
/// The signatures of the call the cursor is in the arguments of. Found in the tree the C# was made into: the innermost
/// argument list the position is in — of a call, of <c>new …(…)</c>, of an indexer, of an attribute — and what the
/// compiler bound it to. Where the compiler could not choose (the arguments do not fit one way), every way is given.
/// </summary>
internal static class Signatures
{
    private static readonly SymbolDisplayFormat Minimal = SymbolDisplayFormat.MinimallyQualifiedFormat;

    /// <param name="offset">Where the cursor is, in the text of <paramref name="tree"/>.</param>
    /// <param name="from">Where the C# the user wrote begins around it (the whole file when all of it is theirs).</param>
    /// <param name="to">Where that ends.</param>
    public static SignatureHelpResult? At(Compilation compilation, SyntaxTree tree, int offset, int from, int to)
    {
        if (CallAt(tree.GetRoot(), offset, from, to) is not { } call) return null;
        var (list, called) = call;
        var model = compilation.GetSemanticModel(tree);
        SymbolInfo? bound;
        if (called is InvocationExpressionSyntax invocation) bound = model.GetSymbolInfo(invocation);
        else if (called is ObjectCreationExpressionSyntax creation) bound = model.GetSymbolInfo(creation);
        else if (called is ElementAccessExpressionSyntax element) bound = model.GetSymbolInfo(element);
        else if (called is AttributeSyntax attribute) bound = model.GetSymbolInfo(attribute);
        else bound = null;
        if (bound is not { } info) return null;
        // What is called is a method, or a field, property or local that holds a delegate: then its Invoke.
        var methods = info.Symbol is IMethodSymbol chosen ? new List<IMethodSymbol> { chosen }
            : info.CandidateSymbols.OfType<IMethodSymbol>().ToList();
        if (methods.Count == 0 && Called(info) is { } invoke) methods.Add(invoke);
        if (methods.Count == 0) return null;

        // The parameter being written: counted by the commas before the cursor, or named by the argument it is in.
        var typed = list.Arguments.GetSeparators().Count(comma => comma.SpanStart < offset);
        var active = typed < list.Arguments.Count && list.Arguments[typed].NameColon is { } colon
            ? Math.Max(0, methods[0].Parameters.ToList().FindIndex(parameter => parameter.Name == colon.Name.Identifier.ValueText))
            : typed;
        // Of several ways, the first whose parameters take what is typed so far.
        var chosenIndex = methods.FindIndex(method => method.Parameters.Length > typed || method.Parameters.Any(IsParams));
        if (chosenIndex < 0) chosenIndex = 0;
        active = methods[chosenIndex].Parameters.Length > 0 ? Math.Min(active, methods[chosenIndex].Parameters.Length - 1) : 0;
        // A method of the class the call is in is named without the class: it is the view's own.
        var own = model.GetEnclosingSymbol(called.SpanStart)?.ContainingType;
        return new SignatureHelpResult(methods.Select(method => Item(method, own)).ToArray(), chosenIndex, active);
    }

    /// <summary>
    /// The innermost argument list the position is in, and what it is the arguments of — of the user's own C#: the
    /// generated code around an expression calls things too (an effect is a call whose argument is the whole
    /// expression), and those lists begin before the piece the user wrote. A list that is not closed yet ends where
    /// the file does: the position is then past its last token, so the token before is asked too.
    /// </summary>
    private static (BaseArgumentListSyntax List, SyntaxNode Called)? CallAt(SyntaxNode root, int offset, int from, int to)
    {
        for (var at = offset; at >= Math.Max(0, offset - 1); at--)
        {
            if (at > root.FullSpan.End) continue;
            if (root.FindToken(at).Parent is not { } token) continue;
            foreach (var node in token.AncestorsAndSelf().OfType<BaseArgumentListSyntax>())
            {
                if (node.SpanStart < from || node.SpanStart >= to || node.Parent is not { } parent) continue;
                // Past the ")" of a list that is closed, the cursor is in the one around it.
                if (offset >= node.SpanStart && (offset < node.Span.End || (offset == node.Span.End && node.GetLastToken().IsMissing)))
                    return (node, parent);
            }
        }
        return null;
    }

    private static IMethodSymbol? Called(SymbolInfo bound)
    {
        var type = bound.Symbol switch
        {
            IFieldSymbol field => field.Type,
            IPropertySymbol property => property.Type,
            ILocalSymbol local => local.Type,
            INamedTypeSymbol delegateType when delegateType.TypeKind == TypeKind.Delegate => delegateType,
            _ => null,
        };
        return type is INamedTypeSymbol { TypeKind: TypeKind.Delegate, DelegateInvokeMethod: { } invoke } ? invoke : null;
    }

    private static bool IsParams(IParameterSymbol parameter)
        => parameter.IsParams || (parameter.Type is IArrayTypeSymbol && parameter.GetAttributes().Any(attribute => attribute.AttributeClass?.Name is "ParamArrayAttribute"));

    /// <summary>The signature as it is called, with each parameter's place in it and its documentation.</summary>
    private static SignatureItem Item(IMethodSymbol method, INamedTypeSymbol? own)
    {
        var text = new StringBuilder();
        var constructor = method.MethodKind is MethodKind.Constructor or MethodKind.StaticConstructor;
        var name = constructor ? method.ContainingType.Name : method.Name;
        if (!constructor) text.Append(method.ReturnType.ToDisplayString(Minimal)).Append(' ');
        // Who it is on: a method of a class, the delegate whose Invoke it is. Not the class the call is in, not an
        // extension method (it is called on its first argument).
        if (!constructor && !method.IsExtensionMethod && method.ContainingType is { } owner && !SymbolEqualityComparer.Default.Equals(owner, own))
            text.Append(owner.ToDisplayString(Minimal)).Append('.');
        text.Append(name);
        if (method.TypeParameters.Length > 0) text.Append('<').Append(string.Join(", ", method.TypeParameters.Select(parameter => parameter.Name))).Append('>');
        text.Append('(');
        var parameters = new List<(string Name, int Start, int End)>();
        for (var i = 0; i < method.Parameters.Length; i++)
        {
            if (i > 0) text.Append(", ");
            var parameter = method.Parameters[i];
            var start = text.Length;
            if (parameter.IsParams) text.Append("params ");
            if (parameter.RefKind != RefKind.None) text.Append(parameter.RefKind.ToString().ToLowerInvariant()).Append(' ');
            text.Append(parameter.Type.ToDisplayString(Minimal)).Append(' ').Append(parameter.Name);
            parameters.Add((parameter.Name, start, text.Length));
        }
        text.Append(')');
        var summary = SymbolText.Summary(method);
        return new SignatureItem(text.ToString(), parameters, summary.Length == 0 ? null : summary,
            method.Parameters.Select(parameter => SaidOf(method, parameter.Name)).ToArray());
    }

    /// <summary>What the documentation of a method says of one of its parameters, on one line, or null where it says nothing.</summary>
    internal static string? SaidOf(IMethodSymbol method, string parameter)
    {
        string? xml;
        try
        {
            xml = method.GetDocumentationCommentXml();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return null;
        }
        if (string.IsNullOrWhiteSpace(xml)) return null;
        try
        {
            var documentation = XElement.Parse("<doc>" + xml + "</doc>");
            var said = documentation.Elements("param").FirstOrDefault(item => (string?)item.Attribute("name") == parameter) ??
                       documentation.Element("member")?.Elements("param").FirstOrDefault(item => (string?)item.Attribute("name") == parameter);
            var text = SymbolText.OnOneLine(said);
            return text == null ? null : SymbolText.Escape(text);
        }
        catch (XmlException)
        {
            return null;
        }
    }
}
