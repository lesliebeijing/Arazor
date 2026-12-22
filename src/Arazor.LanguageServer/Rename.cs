using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Arazor.Generator;
using Arazor.LanguageServer.Projects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Arazor.LanguageServer;

/// <summary>What would be typed over where the cursor is: the name as it is written, and what to show in the editor's box for it.</summary>
public sealed record RenameSpot(TextRange Range, string Placeholder);

/// <summary>A change to make to one file: <see cref="Edits"/> in the order the file has them. The range is never null here.</summary>
public sealed record FileChange(string Path, IReadOnlyList<TextChange> Edits);

/// <summary>A file to rename: a component's, whose class is named as its file is.</summary>
public sealed record RenamedFile(string From, string To);

/// <summary>What renaming a name comes to in the project.</summary>
public sealed record RenameEdits(IReadOnlyList<FileChange> Files, IReadOnlyList<RenamedFile> Renamed);

/// <summary>Why a name is not to be renamed, in words for the user.</summary>
public sealed class RenameRefused(string reason) : Exception(reason)
{
    public string Reason => Message;
}

/// <summary>
/// Writing a name anew, everywhere the project writes it (<see cref="References"/>). What is written in its place is the
/// new name — except the name of an attribute that is an event's: "@onClick" is "@on" and the event's name, and is
/// written anew as "@on" and the new one. A component is named as its file is: renaming it renames the file, and
/// renaming the file (<see cref="FileRenamed"/>) renames every tag of it.
///
/// What cannot be renamed is said before anything is changed (<see cref="RenameRefused"/>): a name an assembly declares,
/// a namespace, a name that is not a name, a new name that is already taken where it would go, and anything at all while
/// the C# of the project does not read — for the search that finds the places to change goes by what the compiler
/// binds, and binds nothing in code it cannot read.
/// </summary>
internal static class Rename
{
    /// <summary>
    /// What is to be typed over where the cursor is: null where there is no name there that could be renamed. Said to be
    /// not to be renamed where it is (<see cref="Check"/>), before the editor asks for a name.
    /// </summary>
    public static RenameSpot? Spot(MarkupSnapshot markup, Named named, string text)
    {
        Check(markup, named);
        // The name of an attribute that is a callback is the property it stands for: that is what is typed anew.
        return new RenameSpot(DocumentText.Create(text).RangeOf(named.Written.Offset, named.Written.Length), named.Symbol?.Name ?? text.Substring(named.Written.Offset, named.Written.Length));
    }

    /// <param name="written">What the editor's box had when it was closed with a name in it.</param>
    /// <param name="textOf">The text of a file of the project as it is to be changed: null where it cannot be read.</param>
    public static async Task<RenameEdits> To(MarkupSnapshot markup, ArzFile file, Named named, string written, Func<string, string?> textOf, CancellationToken cancellation,
        IReadOnlyList<MarkupSnapshot>? others = null)
    {
        var symbol = Check(markup, named);
        // What the editor offers for an attribute is the word it has there, without the "@": "onTick".
        var name = written.StartsWith('@') ? written[1..] : written;
        if (!SyntaxFacts.IsValidIdentifier(name)) throw Refused("“" + written + "” 不是合法的 C# 名字：只能是字母、数字和下划线，数字不开头。");
        if (SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None) throw Refused("“" + name + "” 是 C# 的关键字，不能做名字。");
        var uses = await References.Of(markup, file, named, cancellation, others).ConfigureAwait(false) ?? [];
        // A callback is one wherever the cursor is on its name: on its declaration in @code it is a property like any
        // other. Any place of it written as markup says so.
        var isEvent = named.Markup is MarkupName.Callback or MarkupName.Event || uses.Any(use => use.Markup is MarkupName.Callback or MarkupName.Event);
        var (property, attribute) = isEvent ? Event(named.Symbol!.Name, name) : (name, name);
        Conflicts(markup, named, symbol, property);

        var changes = Edits(uses, use => use.Markup is MarkupName.Callback or MarkupName.Event ? "@on" + attribute : property, textOf);

        // A component is its file. It is renamed to the new name, where there is none of that name already.
        var renamed = new List<RenamedFile>();
        if (named.Component is { } component && !Paths.Comparison.Equals(Path.GetFileName(component.File.Path), name + ".arazor"))
        {
            var to = Path.Combine(Path.GetDirectoryName(component.File.Path)!, name + ".arazor");
            if (File.Exists(to)) throw Refused("已经有了 " + name + ".arazor：组件的名字就是它的文件名。");
            renamed.Add(new RenamedFile(component.File.Path, to));
        }
        return new RenameEdits(changes, renamed);
    }

    /// <summary>
    /// The places that renaming a .arazor file comes to change: the class made of it is named as the file is, so every
    /// tag of it is named anew, and what the C# of the project names it by. Null where the file is not one the project
    /// has (not loaded, or not a component), and empty where the new name makes the same class as the old.
    /// </summary>
    public static async Task<IReadOnlyList<Use>?> FileRenamed(MarkupSnapshot markup, string oldPath, string newName, CancellationToken cancellation)
    {
        if (markup.Compiled is not { } compiled || markup.File(oldPath) is not { } file || markup.Compilation.Binder?.DeclarationOf(file) is not { } declaration) return null;
        var name = Emitter.ToIdentifier(Path.GetFileNameWithoutExtension(newName));
        if (name == declaration.ClassName) return [];
        var type = compiled.GetTypeByMetadataName(declaration.Namespace.Length == 0 ? declaration.ClassName : declaration.Namespace + "." + declaration.ClassName);
        if (type == null) return null;
        return await References.Of(markup, file, new Named(default) { Symbol = type }, cancellation).ConfigureAwait(false);
    }

    /// <summary>
    /// What is to change in each file for a set of places. A file that cannot be read stops the whole of it: a place
    /// left as it was is a name that no longer is one.
    /// </summary>
    public static List<FileChange> Edits(IReadOnlyList<Use> uses, Func<Use, string> written, Func<string, string?> textOf)
    {
        var changes = new List<FileChange>();
        foreach (var group in uses.Where(use => use.Length > 0).GroupBy(use => use.Path, Paths.Comparison).OrderBy(group => group.Key, Paths.Comparison))
        {
            if (textOf(group.Key) is not { } text) throw Refused(Path.GetFileName(group.Key) + " 读不出来，改不了。");
            var document = DocumentText.Create(text);
            changes.Add(new FileChange(group.Key, [.. group.OrderBy(use => use.Offset).Select(use => new TextChange(document.RangeOf(use.Offset, use.Length), written(use)))]));
        }
        return changes;
    }

    // --- what is not to be renamed ---

    /// <summary>Why nothing here is to be renamed, or the symbol as the project's compilation knows it.</summary>
    private static ISymbol? Check(MarkupSnapshot markup, Named named)
    {
        var symbol = named.Imported ?? named.Symbol;
        if (symbol is INamespaceSymbol) throw Refused("命名空间不给改名：改它要动 .cs 里的声明和各处的 using，请从 C# 那边改。");
        if (Naming.InAssembly(named.Imported) || Naming.InAssembly(named.Symbol)) throw Refused("“" + symbol!.Name + "” 是引用的程序集里的名字（Avalonia、.NET 或别的工程的），不是这个工程写的，改不了：在写它的工程里改。");
        if (named.Property is { IsAttached: true }) throw Refused("附加属性的名字（" + symbol!.Name + "）是它的 Set… 方法来的，改不了。");
        if (symbol == null && !named.Loop) throw Refused("这里没有可以改名的名字。");
        // The places to change are found by what the compiler binds: without it, or in code it cannot read, places would be missed.
        if (markup.Compiled is not { } compiled || (named.Loop && symbol == null)) throw Refused("这个工程的 C# 还没有检查过，改不了名：等一下再试。");
        if (Broken(markup) is { } broken) throw Refused(Path.GetFileName(broken) + " 的 C# 读不通（有语法错误）：先修好再改名，不然会漏改。");
        return Naming.In(compiled, symbol);
    }

    /// <summary>The first file of the project whose C# does not read as C#, or null where they all do.</summary>
    private static string? Broken(MarkupSnapshot markup)
    {
        foreach (var tree in markup.Compiled!.SyntaxTrees)
        {
            if (!tree.TryGetRoot(out _)) return markup.OutputOf(tree)?.File.Path ?? tree.FilePath;
            foreach (var diagnostic in tree.GetDiagnostics())
            {
                if (diagnostic.Severity == DiagnosticSeverity.Error) return markup.OutputOf(tree)?.File.Path ?? tree.FilePath;
            }
        }
        return null;
    }

    private static RenameRefused Refused(string reason) => new(reason);

    /// <summary>
    /// What a new name for an event or a callback names: the attribute is "@on" and the event's name. What is typed is
    /// the property's name ("OnTap") or, as the editor offers the word it has there, the attribute's own ("onTap").
    /// </summary>
    private static (string Property, string Attribute) Event(string old, string name)
    {
        if (name.Length > 2 && name.StartsWith("on", StringComparison.Ordinal) && char.IsUpper(name[2]))
            name = (old.StartsWith("On", StringComparison.Ordinal) ? "On" : string.Empty) + name[2..];
        // A callback "OnTick" is the event "Tick"; anything else is an event of its own name.
        return (name, name.StartsWith("On", StringComparison.Ordinal) && name.Length > 2 && char.IsUpper(name[2]) ? name[2..] : name);
    }

    // --- a name that is already taken ---

    private static void Conflicts(MarkupSnapshot markup, Named named, ISymbol? symbol, string newName)
    {
        if (symbol == null) return;
        if (symbol is INamedTypeSymbol type)
        {
            // A type is told apart in what declares it: a class by its siblings, a namespace by what is in it.
            var siblings = type.ContainingType is { } outer ? outer.GetTypeMembers(newName).AsEnumerable() : type.ContainingNamespace?.GetMembers(newName).AsEnumerable() ?? [];
            if (siblings.Any(sibling => !ReferenceEquals(sibling.OriginalDefinition, type) && !SymbolEqualityComparer.Default.Equals(sibling, type)))
                throw Refused("同一层已经有一个叫 " + newName + " 的类型或命名空间。");
            return;
        }
        if (symbol is ILocalSymbol or IParameterSymbol or IRangeVariableSymbol or ITypeParameterSymbol)
        {
            Locals(markup, named, symbol, newName);
            return;
        }
        if (symbol.ContainingType is { } owner && owner.GetMembers(newName).Length > 0) throw Refused(owner.Name + " 里已经有一个叫 " + newName + " 的成员。");
        if (symbol is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor })
            throw Refused("构造函数的名字就是类型的名字：要改，改类型的（组件的就是它的文件名）。");
        if (symbol.IsOverride && Overridden(symbol)?.Name != newName) throw Refused("它重写了基类的 " + symbol.Name + "：要改，先改基类里的。");
        if (symbol is IMethodSymbol { ExplicitInterfaceImplementations.Length: > 0 } method)
            throw Refused("它是接口 " + method.ExplicitInterfaceImplementations[0].ContainingType.Name + " 的 " + symbol.Name + " 的实现：要改，先改接口里的。");
    }

    private static ISymbol? Overridden(ISymbol symbol) => symbol switch
    {
        IMethodSymbol method => method.OverriddenMethod,
        IPropertySymbol property => property.OverriddenProperty,
        IEventSymbol @event => @event.OverriddenEvent,
        _ => null,
    };

    /// <summary>
    /// A variable's new name is taken where it would shadow something the code around already means by it, and where
    /// something inside its own scope is declared by it (the compiler says so too, when it is too late). The item of a
    /// @foreach is two parameters, of the lambda the loop is made into and of the one its key is made into.
    /// </summary>
    private static void Locals(MarkupSnapshot markup, Named named, ISymbol symbol, string newName)
    {
        if (markup.Compiled is not { } compiled || named.Tree is not { } tree) return;
        var model = compiled.GetSemanticModel(tree);
        var declarations = named.Tokens.Select(token => token.Parent!).Concat(symbol.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax())).Distinct().ToList();
        foreach (var declaration in declarations)
        {
            var others = model.LookupSymbols(declaration.SpanStart, name: newName);
            if (others.Length > 0) throw Refused("“" + newName + "” 在这里已经是 " + Kind(others[0]) + " 的名字了，会撞。");
            if (ScopeOf(declaration) is { } scope && DeclaresInside(scope, declarations, newName)) throw Refused("它的范围里已经声明了一个叫 " + newName + " 的变量，会撞。");
        }
    }

    private static string Kind(ISymbol symbol) => symbol switch
    {
        IFieldSymbol => "字段",
        IPropertySymbol => "属性",
        IMethodSymbol { MethodKind: MethodKind.LocalFunction } => "局部函数",
        IMethodSymbol => "方法",
        ILocalSymbol or IRangeVariableSymbol => "变量",
        IParameterSymbol => "参数",
        INamedTypeSymbol => "类型",
        _ => symbol.Kind.ToString(),
    };

    /// <summary>What a declaration is in scope for: the block around a local, the loop around its item, the method or lambda around a parameter.</summary>
    private static SyntaxNode? ScopeOf(SyntaxNode declaration)
    {
        for (var node = declaration; node != null; node = node.Parent)
        {
            switch (node)
            {
                case ForEachStatementSyntax each:
                    return each;
                case BlockSyntax:
                case GlobalStatementSyntax:
                    return node;
                case LambdaExpressionSyntax lambda:
                    return lambda.Body;
                case LocalFunctionStatementSyntax function:
                    return function.Body ?? (SyntaxNode?)function.ExpressionBody?.Expression;
                case BaseMethodDeclarationSyntax method:
                    return method.Body ?? (SyntaxNode?)((MethodDeclarationSyntax)method).ExpressionBody?.Expression;
            }
        }
        return null;
    }

    private static bool DeclaresInside(SyntaxNode scope, List<SyntaxNode> own, string name)
        => scope.DescendantNodes().Any(node => node switch
        {
            VariableDeclaratorSyntax variable => variable.Identifier.ValueText == name,
            ParameterSyntax parameter => parameter.Identifier.ValueText == name,
            ForEachStatementSyntax each => each.Identifier.ValueText == name,
            SingleVariableDesignationSyntax designated => designated.Identifier.ValueText == name,
            LocalFunctionStatementSyntax function => function.Identifier.ValueText == name,
            _ => false,
        } && !own.Contains(node));
}
