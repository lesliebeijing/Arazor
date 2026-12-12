using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Arazor.Generator;
using Arazor.LanguageServer.Projects;
using Microsoft.CodeAnalysis;

namespace Arazor.LanguageServer;

/// <summary>
/// What the editor shows when the pointer rests on markup: the type behind a tag, the property or event behind an
/// attribute, or what a directive does. Answered from what the file was bound to, which is what the build bound it to.
/// </summary>
internal static class Hover
{
    private static readonly SymbolDisplayFormat Qualified = new(typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces);
    private static readonly SymbolDisplayFormat Minimal = SymbolDisplayFormat.MinimallyQualifiedFormat;
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    // The directives the parser does not keep as attributes of their own, in the words of the README.
    private static readonly Dictionary<string, string> Help = new(StringComparer.Ordinal)
    {
        ["@key"] = "行的键，写在 `@foreach` 循环体的根元素上（`@key=\"item.Id\"`）。集合变化时按它复用已有的行：没变的行不重建。",
        ["@bind:event"] = "双向绑定监听的事件，和 `@bind-属性` 写在同一个元素上。不写的话优先用 `属性名Changed` 事件，没有就监听属性的变更。",
        ["@slot"] = "给子内容起名字，放进组件的具名插槽。组件里要有同名属性：`public Func<Control>? 名字 { get; set; }`。",
        ["@content"] = "子内容放进哪，不用 Avalonia 的 `[Content]` 推断时写它：`Children` / `Items` / `Child` / `Content` / `Text`。",
        ["@template"] = "行模板：写在带 `ItemsSource=\"@…\"` 的 `ItemsControl` 类控件上，子元素是一行的样子，只为可视区里的行创建控件。",
        ["@autofocus"] = "控件第一次进入窗口时获得焦点。不带值。",
        ["@ref"] = "把控件实例交给 `@code` 里的字段（`@ref=\"List\"`），相当于 XAML 的 `x:Name`。",
    };

    /// <summary>The tag or the attribute the offset is in.</summary>
    private readonly record struct Site(ArzElement Element, ArzAttribute? Attribute, int Offset, int Length);

    public static HoverResult? At(MarkupSnapshot markup, ArzFile file, DocumentText document, int offset)
    {
        if (file.Document?.Root is not { } root) return null;
        var binder = markup.Compilation.Binder;
        var markdown = new StringBuilder();

        if (Find(root, offset) is not { } site)
        {
            // "@key" and "@bind:event" are not attributes of the document; they are still worth a word.
            var word = WordAt(document.Text, offset);
            if (word.Offset < 0 || !Help.TryGetValue(word.Text, out var help)) return null;
            return new HoverResult("**`" + word.Text + "`**：" + help, document.RangeOf(word.Offset, word.Text.Length));
        }

        var tag = binder?.ResolveTag(file, site.Element.Tag);
        if (site.Attribute == null)
        {
            if (tag?.Type is not { } type) return null;
            markdown.Append("```csharp").AppendLine().AppendLine(TypeLine(type)).AppendLine("```");
            Describe(type, markdown);
            if (binder!.DeclarationOf(type) is { } declaration)
            {
                markdown.AppendLine().Append("组件，来自 `").Append(Path.GetFileName(declaration.File.Path)).AppendLine("`");
            }
            return new HoverResult(markdown.ToString(), document.RangeOf(site.Offset, site.Length));
        }

        var text = Attribute(markup, file, site.Element, site.Attribute, tag);
        if (text == null) return null;
        return new HoverResult(text, document.RangeOf(site.Offset, site.Length));
    }

    private static Site? Find(ArzNode node, int offset)
    {
        if (node is not ArzElement element) return Block(node, offset);

        // The name of a tag: "<Button". Closing tags are not in the document and get no hover.
        var name = element.Offset + 1;
        if (offset >= element.Offset && offset < name + element.Tag.Length) return new Site(element, null, name, element.Tag.Length);
        foreach (var attribute in element.Attributes)
        {
            if (offset >= attribute.Offset && offset < attribute.Offset + attribute.Name.Length) return new Site(element, attribute, attribute.Offset, attribute.Name.Length);
        }
        return Block(element, offset);
    }

    private static Site? Block(ArzNode node, int offset) => node switch
    {
        ArzElement element => element.Children.Select(child => Find(child, offset)).FirstOrDefault(found => found != null),
        ArzIf ifNode => ifNode.Branches.Select(branch => branch.Children.Select(child => Find(child, offset)).FirstOrDefault(found => found != null))
            .FirstOrDefault(found => found != null),
        ArzForeach foreachNode => foreachNode.Children.Select(child => Find(child, offset)).FirstOrDefault(found => found != null),
        _ => null,
    };

    private static string? Attribute(MarkupSnapshot markup, ArzFile file, ArzElement element, ArzAttribute attribute, ArzTag? tag)
    {
        var binder = markup.Compilation.Binder;
        var markdown = new StringBuilder();
        switch (attribute)
        {
            case ArzDirectiveAttribute directive:
                return Help.TryGetValue(directive.Name, out var help) ? "**`" + directive.Name + "`**：" + help : null;

            case ArzEventAttribute evt when tag?.Type != null && binder != null:
                if (tag.Kind == ArzKind.Component)
                {
                    // A callback of a component is a property: "Tick" first, then "OnTick".
                    var property = new[] { evt.Event, "On" + evt.Event }
                        .Select(name => binder.ResolveProperty(file, tag, name, out _))
                        .FirstOrDefault(member => member != null);
                    if (property != null)
                    {
                        markdown.Append("```csharp").AppendLine().AppendLine(PropertyLine(property)).AppendLine("```");
                        Describe(property.Symbol ?? (ISymbol?)property.Type, markdown);
                        return markdown.ToString();
                    }
                    return "**`" + evt.Name + "`**：组件回调。组件里要有 `Action` 类型的属性 `" + evt.Event + "` 或 `On" + evt.Event +
                           "`（在 `@code` 里声明：`[Param] public Action? On" + evt.Event + " { get; set; }`）。";
                }
                if (binder.ResolveEvent(tag, evt.Event) is { } handler)
                {
                    markdown.Append("```csharp").AppendLine().Append("event ").Append(handler.Type.ToDisplayString(Minimal)).Append(' ').Append(handler.Name).AppendLine().AppendLine("```");
                    Describe(handler, markdown);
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
                    markdown.Append("```csharp").AppendLine().AppendLine(PropertyLine(member)).AppendLine("```");
                    Describe(member.Symbol ?? (ISymbol?)member.Type, markdown);
                    markdown.AppendLine();
                }
                markdown.Append("**双向绑定**：控件上的值写回 `").Append(bind.Target).Append("`，`").Append(bind.Target).AppendLine("` 变了控件跟着变。");
                return markdown.ToString();
            }

            case ArzLiteralAttribute or ArzBoundAttribute:
            {
                if (tag?.Type == null || binder == null) return null;
                if (binder.ResolveProperty(file, tag, attribute.Name, out _) is not { } member) return null;
                markdown.Append("```csharp").AppendLine().AppendLine(PropertyLine(member)).AppendLine("```");
                Describe(member.Symbol ?? member.AttachedSetter ?? (ISymbol?)member.Type, markdown);
                return markdown.ToString();
            }

            default:
                return null;
        }
    }

    private static string TypeLine(INamedTypeSymbol type)
    {
        var keyword = type.TypeKind switch
        {
            TypeKind.Interface => "interface",
            TypeKind.Struct => "struct",
            TypeKind.Enum => "enum",
            TypeKind.Delegate => "delegate",
            _ => "class",
        };
        var bases = new List<string>();
        if (type.TypeKind == TypeKind.Interface) bases.AddRange(type.Interfaces.Select(built => built.ToDisplayString(Minimal)));
        else if (type.BaseType is { SpecialType: SpecialType.None } baseType) bases.Add(baseType.ToDisplayString(Minimal));
        return keyword + " " + type.ToDisplayString(Qualified) + (bases.Count == 0 ? string.Empty : " : " + string.Join(", ", bases));
    }

    private static string PropertyLine(ArzMember member)
    {
        var type = member.Type.ToDisplayString(Minimal);
        if (member.AttachedSetter is { } setter)
        {
            // Attached: a static method that assigns the property for another control.
            return "static " + setter.ReturnType.ToDisplayString(Minimal) + " " + setter.ContainingType.ToDisplayString(Minimal) + "." + setter.Name +
                   "(" + string.Join(", ", setter.Parameters.Select(parameter => parameter.Type.ToDisplayString(Minimal) + " " + parameter.Name)) + ")";
        }
        var accessors = string.Empty;
        if (member.Symbol is { } property)
        {
            var set = property.SetMethod == null ? string.Empty : property.SetMethod.IsInitOnly ? "init; " : "set; ";
            accessors = " { " + (property.GetMethod == null ? string.Empty : "get; ") + set + "}";
        }
        return type + " " + member.Name + accessors;
    }

    /// <summary>The documentation of a symbol, as a paragraph under the signature.</summary>
    private static void Describe(ISymbol? symbol, StringBuilder markdown)
    {
        if (symbol == null) return;
        string? xml;
        try
        {
            xml = symbol.GetDocumentationCommentXml();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return;
        }
        if (string.IsNullOrWhiteSpace(xml)) return;
        try
        {
            var summary = XElement.Parse("<doc>" + xml + "</doc>").Element("summary");
            var text = Whitespace.Replace(string.Concat(summary?.Nodes().Select(Plain) ?? []), " ").Trim();
            if (text.Length == 0) return;
            markdown.AppendLine().AppendLine(Escape(text));
        }
        catch (XmlException)
        {
            // Documentation that is not XML is not shown.
        }
    }

    private static string Plain(XNode node) => node switch
    {
        XText text => text.Value,
        XElement { Name.LocalName: "see" or "seealso" } reference => ShortName((string?)reference.Attribute("cref") ?? string.Empty),
        XElement { Name.LocalName: "paramref" or "typeparamref" } parameter => (string?)parameter.Attribute("name") ?? string.Empty,
        XElement { Name.LocalName: "c" or "code" } code => "`" + code.Value + "`",
        XElement { Name.LocalName: "para" or "list" } => " ",
        XElement element => string.Concat(element.Nodes().Select(Plain)),
        _ => string.Empty,
    };

    /// <summary>"P:Avalonia.Controls.ListBox.ItemsSource" becomes "ListBox.ItemsSource".</summary>
    private static string ShortName(string cref)
    {
        var start = cref.Length > 2 && cref[1] == ':' ? 2 : 0;
        var end = cref.IndexOf('(');
        var name = (end < 0 ? cref : cref.Substring(0, end)).Substring(start);
        var dot = name.LastIndexOf('.');
        return dot < 0 ? name : name.Substring(dot + 1);
    }

    /// <summary>Angle brackets would be taken for HTML by the editor's markdown.</summary>
    private static string Escape(string text) => text.Replace("<", "\\<", StringComparison.Ordinal).Replace(">", "\\>", StringComparison.Ordinal);

    private static (int Offset, string Text) WordAt(string text, int offset)
    {
        if (offset >= text.Length) return (-1, string.Empty);
        var start = offset;
        var end = offset + 1;
        while (start > 0 && IsName(text[start - 1])) start--;
        while (end < text.Length && IsName(text[end])) end++;
        return (start, text.Substring(start, end - start));
    }

    private static bool IsName(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '@' || c == '-' || c == ':';
}
