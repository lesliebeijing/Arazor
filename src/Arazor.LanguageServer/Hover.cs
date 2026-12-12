using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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
            if (word.Offset < 0 || !Directive.Help.TryGetValue(word.Text, out var help)) return null;
            return new HoverResult("**`" + word.Text + "`**：" + help, document.RangeOf(word.Offset, word.Text.Length));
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
                return Directive.Help.TryGetValue(directive.Name, out var help) ? "**`" + directive.Name + "`**：" + help : null;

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
