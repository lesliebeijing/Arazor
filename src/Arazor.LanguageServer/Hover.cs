using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Arazor.Generator;
using Arazor.LanguageServer.Projects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Arazor.LanguageServer;

/// <summary>
/// What the editor shows when the pointer rests on markup: the type behind a tag, the property or event behind an
/// attribute, or what a directive does. Answered from what the file was bound to, which is what the build bound it to.
/// </summary>
internal static class Hover
{
    public static HoverResult? At(MarkupSnapshot markup, ArzFile file, DocumentText document, int offset)
    {
        var source = document.Text;
        // What a @using or a @namespace line names is in the file whether or not the rest of it parses.
        if (Usings.At(source, offset, file.Document?.Root) is { } imported)
        {
            // What @inherits and @implements name is looked up where the file's code is, as a tag is.
            INamespaceOrTypeSymbol? named = imported.IsTypeParameter ? markup.Compilation.Binder?.TypeParameterOf(file, imported.Name)
                : imported.OfTheClass ? markup.Compilation.Binder?.TypeIn(file, imported.Name) : Usings.Named(markup.Compiled ?? markup.UserCompilation, imported.Name);
            if (named == null && imported.Whole) return null;
            return new HoverResult(Imported(markup, imported.Name, named), document.RangeOf(imported.Offset, imported.Length));
        }
        if (file.Document is not { } parsed) return null;
        var binder = markup.Compilation.Binder;
        var markdown = new StringBuilder();

        // A design variable: its declaration in @theme, or a var(Name) read in an attribute of a view or a rule.
        if (Theme.At(file, source, offset) is { } variable) return ThemeVariable(markup, variable, document);

        // In the view or among the rules of the @style block: a tag and an attribute mean the same in both.
        if (Site.Find(parsed, offset, source) is not { } site)
        {
            // "@key" and "@bind:event" are not attributes of the document; they are still worth a word.
            var word = WordAt(source, offset);
            if (word.Offset >= 0 && Directive.Help.TryGetValue(word.Text, out var help))
                return new HoverResult("**`" + word.Text + "**：" + help, document.RangeOf(word.Offset, word.Text.Length));
            return InCode(markup, file, source, offset, document);
        }

        var tag = binder?.ResolveTag(file, site.Element.Tag);
        if (site.Attribute == null)
        {
            if (tag?.Type is not { } type) return null;
            markdown.Append("```csharp").AppendLine().AppendLine(SymbolText.TypeLine(type)).AppendLine("```");
            SymbolText.Describe(type, markdown);
            if (binder!.DeclarationOf(type) is { } declaration)
            {
                markdown.AppendLine().Append("组件，来自 `").Append(Path.GetFileName(declaration.File.Path)).AppendLine("`");
            }
            return new HoverResult(markdown.ToString(), document.RangeOf(site.Offset, site.Length));
        }

        var text = Attribute(markup, file, site.Element, site.Attribute, tag, IsRule(file, site.Element));
        if (text == null) return null;
        return new HoverResult(text, document.RangeOf(site.Offset, site.Length));
    }

    /// <summary>What a design variable is, what it is in the light and dark themes, and the file that defines it.</summary>
    private static HoverResult ThemeVariable(MarkupSnapshot markup, ThemeVariableUse variable, DocumentText document)
    {
        var declarations = Theme.Declarations(markup, variable.Name);
        var (light, dark) = Theme.Values(declarations);
        var markdown = new StringBuilder("**`@theme` 设计变量** `").Append(variable.Name).Append("`");
        if (light != null)
        {
            markdown.AppendLine().Append("亮色：`").Append(light).Append('`');
            if (dark != null) markdown.Append("；暗色：`").Append(dark).Append('`');
        }
        else if (dark != null)
        {
            markdown.AppendLine().Append("暗色：`").Append(dark).Append('`');
        }
        else
        {
            markdown.AppendLine().Append("工程里的 `@theme` 没有定义它。");
        }
        if (Theme.Primary(declarations) is { } declaration)
            markdown.AppendLine().Append("定义在 `").Append(Path.GetFileName(declaration.File.Path)).Append("`。");
        markdown.AppendLine().Append("在能按字面量读取的属性值里写 `var(").Append(variable.Name).Append(")`。");
        return new HoverResult(markdown.ToString(), document.RangeOf(variable.Start, variable.Length));
    }

    /// <summary>
    /// What a name in the C# the user wrote is — in an expression, in the <c>@code</c> block: what the compiler bound it
    /// to, said as it is for a C# file (<see cref="CSharpCompletion.Describe"/>). The name is found the way a definition
    /// finds it (<see cref="Naming.At"/>): among the pieces of C# the file gave, or among what Arazor declares for the user
    /// in the user's words (the item of a loop). A state or a parameter of a component keeps the name the user gave it,
    /// and is said with what it is: a line saying it is one.
    /// </summary>
    private static HoverResult? InCode(MarkupSnapshot markup, ArzFile file, string source, int offset, DocumentText document)
    {
        if (Naming.At(markup, file, source, offset) is not { Markup: null, Symbol: { } bound } named) return null;
        // A keyword is not a name ("void", "class"); what follows it is.
        if (named.Tokens.Count == 1 && named.Tokens[0].IsKeyword()) return null;
        var symbol = bound is IAliasSymbol alias ? alias.Target : bound;
        var markdown = CSharpCompletion.Describe([symbol]);
        if (markdown.Length == 0) return null;
        var own = ArazorsOwn(symbol);
        return new HoverResult(own == null ? markdown : own + "\n\n" + markdown, document.RangeOf(named.Written.Offset, named.Written.Length));
    }

    /// <summary>
    /// What a member of a component is in the user's words, where it is one Arazor makes something of: a value the user
    /// keeps in a signal (a <c>[State]</c>, a <c>[Param]</c>), one worked out from others (a <c>[Derived]</c>). Null for
    /// what is the user's own C# as they wrote it.
    /// </summary>
    private static string? ArazorsOwn(ISymbol symbol)
    {
        if (symbol is not IPropertySymbol property) return null;
        ExpressionSyntax? read = null;
        foreach (var reference in property.GetMethod?.DeclaringSyntaxReferences ?? [])
        {
            switch (reference.GetSyntax())
            {
                case AccessorDeclarationSyntax { ExpressionBody: { Expression: var body } }:
                    read = body;
                    break;
                case ArrowExpressionClauseSyntax { Expression: var body }:
                    read = body;
                    break;
            }
        }
        // A state: the getter reads a signal alone.
        if (read is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: var signal }, Name.Identifier.ValueText: "Value" } &&
            signal.StartsWith("__sig", StringComparison.Ordinal))
            return "Arazor 的状态：写在 @code 里，值存在信号里，读到它的 effect 跟随它。";
        // A derived value: the getter makes a computed of the component's scope the first time it is read.
        if (read != null && read.DescendantNodesAndSelf().OfType<AssignmentExpressionSyntax>()
            .Any(assignment => assignment.Left is IdentifierNameSyntax { Identifier.ValueText: var computed } && computed.StartsWith("__d_", StringComparison.Ordinal)))
            return "Arazor 的派生值：写在 @code 里，由别的值算出来，跟着它们变。";
        return null;
    }

    /// <summary>What the name in a <c>@using</c> line is: a namespace, with the assemblies that have types in it, or a type.</summary>
    private static string Imported(MarkupSnapshot markup, string name, INamespaceOrTypeSymbol? named)
    {
        if (named == null) return "**`" + name + "`**：没有这个命名空间，也没有这个类型。";
        if (named is ITypeParameterSymbol typeParameter) return TypeParameter(typeParameter);
        if (named is not INamespaceSymbol ns) return "**`" + name + "`**" + Environment.NewLine + Environment.NewLine + "```csharp" + Environment.NewLine + SymbolText.TypeLine((INamedTypeSymbol)named) + Environment.NewLine + "```" + Environment.NewLine + SymbolText.Summary(named);
        var markdown = new StringBuilder("**namespace** `").Append(name).AppendLine("`").AppendLine();
        var assemblies = new List<string>();
        if ((markup.Compiled ?? markup.UserCompilation) is { } compilation)
        {
            foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
            {
                INamespaceSymbol? current = assembly.GlobalNamespace;
                foreach (var part in name.Split('.')) current = current?.GetNamespaceMembers().FirstOrDefault(member => member.Name == part);
                if (current?.GetTypeMembers().Length > 0) assemblies.Add(assembly.Name);
            }
        }
        var own = ns.GetTypeMembers().Length;
        markdown.Append("类型来自：" + (assemblies.Count == 0 ? "—" : string.Join("、", assemblies.OrderBy(assembly => assembly, StringComparer.OrdinalIgnoreCase))));
        if (own > 0) markdown.Append("；工程里声明了 ").Append(own).Append(" 个");
        return markdown.ToString();
    }

    /// <summary>What a type parameter of a component is and how it is given, as a hover says it.</summary>
    internal static string TypeParameter(ITypeParameterSymbol parameter)
    {
        var owner = parameter.ContainingType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
        return "**类型参数** `" + parameter.Name + "`：`" + owner + "` 的（`@typeparam " + parameter.Name + "`）。这个文件里它是各个参数要的类型；"
            + "用到这个组件的地方在标签上写 `" + parameter.Name + "=\"类型\"`，或者由给它的参数的值推出来。";
    }

    private static string? Attribute(MarkupSnapshot markup, ArzFile file, ArzElement element, ArzAttribute attribute, ArzTag? tag, bool rule)
    {
        var binder = markup.Compilation.Binder;
        var markdown = new StringBuilder();
        // What gives a component a type argument ("T="TodoItem"") is of the type it is made with, not a property of it.
        if (attribute is ArzLiteralAttribute && tag?.Type is { TypeParameters.Length: > 0 } definition
            && definition.TypeParameters.FirstOrDefault(parameter => parameter.Name == attribute.Name) is { } typeParameter)
            return TypeParameter(typeParameter) + " 值是类型的名字。";
        switch (attribute)
        {
            case ArzDirectiveAttribute { Name: "@when" } when rule && Directive.HelpInRule.TryGetValue("@when", out var whenHelp):
                return "**`@when`**：" + whenHelp;
            case ArzDirectiveAttribute directive when rule && directive.Value.Length == 0 && Directive.HelpInRule.TryGetValue(directive.Name, out var ofRule):
                return "**`" + directive.Name + "`**：" + ofRule;
            case ArzDirectiveAttribute { Name: "@template" } when tag is null || tag.Kind == ArzKind.Items:
                return "**`@template`**：" + Directive.Help["@template"];
            case ArzDirectiveAttribute { Name: "@template" }:
                // Not an items control: the element is the content of a template parameter of the component it lies in.
                return "**`@template`**：" + Directive.TemplateInSlot;
            case ArzDirectiveAttribute directive:
                return Directive.Help.TryGetValue(directive.Name, out var help) ? "**`" + directive.Name + "**：" + help : null;

            // Of a rule, Classes and Name say what it selects, not what it sets.
            case ArzLiteralAttribute { Name: ArzTarget.ClassesAttribute } when rule:
                return SelectorHelp(tag) + "上带这些类名的控件。以 `:` 开头的项是伪类，如 `:pointerover`、`:disabled`、`:focus`。";
            case ArzLiteralAttribute { Name: ArzTarget.NameAttribute } byName when rule:
                return SelectorHelp(tag) + "里名字是 `" + byName.Value + "` 的那个，模板里的部件通常这样选。";

            case ArzEventAttribute evt when tag?.Type != null && binder != null:
                if (tag.Kind == ArzKind.Component)
                {
                    // A callback of a component is a property: "Tick" first, then "OnTick".
                    var property = new[] { evt.Event, "On" + evt.Event }
                        .Select(name => binder.ResolveProperty(file, tag, name, out _))
                        .FirstOrDefault(member => member != null);
                    if (property != null)
                    {
                        markdown.Append("```csharp").AppendLine().AppendLine(SymbolText.PropertyLine(property)).AppendLine("```");
                        SymbolText.Describe(property.Symbol ?? (ISymbol?)property.Type, markdown);
                        return markdown.ToString();
                    }
                    return "**`" + evt.Name + "`**：组件回调。组件里要有 `Action` 类型的属性 `" + evt.Event + "` 或 `On" + evt.Event +
                           "`（在 `@code` 里声明：`[Param] public Action? On" + evt.Event + " { get; set; }`）。";
                }
                if (binder.ResolveEvent(tag, evt.Event) is { } handler)
                {
                    markdown.Append("```csharp").AppendLine().AppendLine(SymbolText.EventLine(handler)).AppendLine("```");
                    SymbolText.Describe(handler, markdown);
                    return markdown.ToString();
                }
                return null;

            case ArzBindAttribute bind:
            {
                // What is bound: the property that was named, or the one the control binds by default.
                var name = bind.Property;
                var member = name != null && tag?.Type != null ? binder?.ResolveProperty(file, tag, name, out _) : null;
                if (member != null)
                {
                    markdown.Append("```csharp").AppendLine().AppendLine(SymbolText.PropertyLine(member)).AppendLine("```");
                    SymbolText.Describe(member.Symbol ?? (ISymbol?)member.Type, markdown);
                    markdown.AppendLine();
                }
                markdown.Append("**双向绑定**：控件上的值写回 `").Append(bind.Target).Append("`，`").Append(bind.Target).AppendLine("` 变了控件跟着变。");
                return markdown.ToString();
            }

            case ArzLiteralAttribute or ArzBoundAttribute:
            {
                if (tag?.Type == null || binder == null) return null;
                if (binder.ResolveProperty(file, tag, attribute.Name, out _) is not { } member) return null;
                markdown.Append("```csharp").AppendLine().AppendLine(SymbolText.PropertyLine(member)).AppendLine("```");
                SymbolText.Describe(member.Symbol ?? member.AttachedSetter ?? (ISymbol?)member.Type, markdown);
                return markdown.ToString();
            }

            default:
                return null;
        }
    }

    private static string SelectorHelp(ArzTag? tag) => "**选择器**：`" + (tag?.Type?.Name ?? "?") + "` ";

    /// <summary>Whether an element of the file is a rule of its <c>@style</c> block, and not a control of its view.</summary>
    private static bool IsRule(ArzFile file, ArzElement element)
    {
        if (file.Document is not { } parsed) return false;
        foreach (var rule in parsed.Styles)
        {
            foreach (var node in Naming.Under(rule))
            {
                if (ReferenceEquals(node, element)) return true;
            }
        }
        return false;
    }

    private static (int Offset, string Text) WordAt(string text, int offset)
    {
        if (offset >= text.Length) return (-1, string.Empty);
        var start = offset;
        var end = offset + 1;
        while (start > 0 && Site.IsName(text[start - 1])) start--;
        while (end < text.Length && Site.IsName(text[end])) end++;
        return (start, text.Substring(start, end - start));
    }
}
