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
    public static HoverResult? At(MarkupSnapshot markup, ArzFile file, DocumentText document, int offset)
    {
        var source = document.Text;
        // What a @using or a @namespace line names is in the file whether or not the rest of it parses.
        if (Usings.At(source, offset, file.Document?.Root) is { } imported)
        {
            var named = Usings.Named(markup.Compiled ?? markup.UserCompilation, imported.Name);
            return new HoverResult(Imported(markup, imported.Name, named), document.RangeOf(imported.Offset, imported.Length));
        }
        if (file.Document?.Root is not { } root) return null;
        var binder = markup.Compilation.Binder;
        var markdown = new StringBuilder();

        if (Site.Find(root, offset, source) is not { } site)
        {
            // "@key" and "@bind:event" are not attributes of the document; they are still worth a word.
            var word = WordAt(source, offset);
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

    /// <summary>What the name in a <c>@using</c> line is: a namespace, with the assemblies that have types in it, or a type.</summary>
    private static string Imported(MarkupSnapshot markup, string name, INamespaceOrTypeSymbol? named)
    {
        if (named == null) return "**`" + name + "`**：没有这个命名空间，也没有这个类型。";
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
        while (start > 0 && Site.IsName(text[start - 1])) start--;
        while (end < text.Length && Site.IsName(text[end])) end++;
        return (start, text.Substring(start, end - start));
    }
}
