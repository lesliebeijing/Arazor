using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Arazor.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Arazor.LanguageServer;

/// <summary>What a thing in the outline of a document is, numbered as the protocol numbers symbol kinds.</summary>
public enum OutlineKind
{
    Namespace = 3,
    Class = 5,
    Method = 6,
    Property = 7,
    Field = 8,
    Constructor = 9,
    Enum = 10,
    Interface = 11,
    Function = 12,
    Object = 19,
    EnumMember = 22,
    Struct = 23,
    Event = 24,
}

/// <summary>
/// One thing in the outline of a document: its name, a line about it, what it is, where it is (<see cref="Range"/>),
/// where its name is (<see cref="SelectionRange"/>: what the editor selects when it goes there), and what is in it.
/// </summary>
public sealed record DocumentSymbolItem(string Name, string? Detail, OutlineKind Kind, TextRange Range, TextRange SelectionRange,
    IReadOnlyList<DocumentSymbolItem> Children);

/// <summary>
/// The outline of a document, from what is written in it alone — no compilation is asked, it is read at every
/// keystroke. Of a view: the blocks of its markup, its rules, its design variables, the members of its code. Of a C#
/// file: what it declares.
/// </summary>
internal static class Outline
{
    private static readonly CSharpParseOptions Options = new(LanguageVersion.Latest);

    // The code of a view is the body of a class: it is read as one.
    private const string Wrapper = "class __Outline {\n";

    public static IReadOnlyList<DocumentSymbolItem> InView(string source, ArzFile file, string fileName)
    {
        var text = DocumentText.Create(source);
        var name = Path.GetFileNameWithoutExtension(fileName);
        var document = file.Document;
        var root = document?.Root;
        // The whole file is the component; its name is selected where the root element's is.
        var whole = text.RangeOf(0, source.Length);
        var selection = root == null ? text.RangeOf(0, 0) : text.RangeOf(root.Offset + 1, root.Tag.Length);
        if (document == null) return [new DocumentSymbolItem(name, null, OutlineKind.Class, whole, selection, [])];

        var children = new List<DocumentSymbolItem>();
        if (root != null) children.AddRange(Blocks(root.Children, source, text));
        if (document.StyleOffset >= 0) children.Add(Style(document, source, text));
        if (document.Theme is { } theme) children.Add(Theme(theme, source, text));
        children.AddRange(Members(document.Code, document.CodeOffset, text));
        var said = document.IsStore ? "store" : document.IsStyleSheet ? "样式表" : null;
        return [new DocumentSymbolItem(name, said, OutlineKind.Class, whole, selection, children)];
    }

    public static IReadOnlyList<DocumentSymbolItem> InCSharp(string source)
    {
        var text = DocumentText.Create(source);
        var members = ((CompilationUnitSyntax)CSharpSyntaxTree.ParseText(source, Options).GetRoot()).Members;
        var items = new List<DocumentSymbolItem>();
        foreach (var member in members)
        {
            switch (member)
            {
                case NamespaceDeclarationSyntax block:
                    // What is in it is listed under it; behind its name, to the end of the file, is where it is.
                    items.Add(new DocumentSymbolItem(block.Name.ToString(), null, OutlineKind.Namespace, text.RangeOf(block.SpanStart, block.Span.Length),
                        text.RangeOf(block.Name.SpanStart, block.Name.Span.Length), [.. block.Members.Select(inside => Member(inside, 0, text)).OfType<DocumentSymbolItem>()]));
                    break;
                case FileScopedNamespaceDeclarationSyntax file:
                    var end = file.Members.Count > 0 ? file.Members[file.Members.Count - 1].Span.End : file.Span.End;
                    items.Add(new DocumentSymbolItem(file.Name.ToString(), null, OutlineKind.Namespace, text.RangeOf(file.SpanStart, end - file.SpanStart),
                        text.RangeOf(file.Name.SpanStart, file.Name.Span.Length), [.. file.Members.Select(inside => Member(inside, 0, text)).OfType<DocumentSymbolItem>()]));
                    break;
                case TypeDeclarationSyntax type:
                    if (Member(type, 0, text) is { } item) items.Add(item);
                    break;
            }
        }
        return items;
    }

    // --- markup ---

    /// <summary>
    /// The <c>@if</c>, <c>@foreach</c> and <c>@switch</c> blocks among nodes, each with the blocks in it. Elements on the
    /// way are not listed: the blocks in them are listed where the element itself would be.
    /// </summary>
    private static IEnumerable<DocumentSymbolItem> Blocks(IEnumerable<ArzNode> nodes, string source, DocumentText text)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case ArzIf block when block.Subject != null:
                    if (Switch(block, source, text) is { } switched) yield return switched;
                    break;
                case ArzIf block:
                    if (If(block, source, text) is { } branched) yield return branched;
                    break;
                case ArzForeach loop:
                    if (Foreach(loop, source, text) is { } looped) yield return looped;
                    break;
                case ArzElement element:
                    foreach (var inside in Blocks(element.Children, source, text)) yield return inside;
                    break;
            }
        }
    }

    /// <summary>Behind the "}" that closes the block whose "{" comes at or after <paramref name="from"/>; the end of the file where there is none yet.</summary>
    private static int BlockEnd(string source, int from)
    {
        var brace = source.IndexOf('{', Math.Max(0, from));
        if (brace < 0) return source.Length;
        var end = CsLex.SkipBalanced(source, brace, '{', '}');
        return end < 0 ? source.Length : end;
    }

    /// <summary>Behind the "&gt;" of the start tag that begins at <paramref name="from"/>: a quote may hold one.</summary>
    private static int EndOfStartTag(string source, int from)
    {
        char quote = '\0';
        for (var i = from; i < source.Length; i++)
        {
            var c = source[i];
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
            }
            else if (c == '"' || c == '\'') quote = c;
            else if (c == '>') return i + 1;
        }
        return source.Length;
    }

    private static int ElementEnd(string source, ArzElement element)
    {
        if (element.CloseOffset < 0) return EndOfStartTag(source, element.Offset);
        var close = source.IndexOf('>', element.CloseOffset);
        return close < 0 ? source.Length : close + 1;
    }

    private static DocumentSymbolItem? If(ArzIf block, string source, DocumentText text)
    {
        // Each branch from its keyword to its "}"; the whole from the "@if" to the last of them.
        var branches = new List<DocumentSymbolItem>();
        foreach (var branch in block.Branches)
        {
            var end = BlockEnd(source, branch.Condition == null ? branch.Offset : branch.ConditionOffset + branch.Condition.Length + 1);
            // "if" of the first, "if" of an "else if", "else" of the last: at the keyword, past its "@".
            var at = branch.Offset + (branch.Offset < source.Length && source[branch.Offset] == '@' ? 1 : 0);
            branches.Add(new DocumentSymbolItem(Name(branch, branches.Count == 0), null, OutlineKind.Object, text.RangeOf(branch.Offset, end - branch.Offset),
                text.RangeOf(branch.Condition == null ? at : at + (branches.Count == 0 ? 0 : 5), branch.Condition == null ? 4 : 2), [.. Blocks(branch.Children, source, text)]));
        }
        if (branches.Count == 0) return null;
        var last = text.OffsetAt(branches[branches.Count - 1].Range.End);
        return new DocumentSymbolItem(branches[0].Name, branches.Count > 1 ? branches.Count + " 个分支" : null, OutlineKind.Object,
            text.RangeOf(block.Offset, last - block.Offset), branches[0].SelectionRange, branches);

        static string Name(ArzBranch branch, bool first)
            => branch.Condition == null ? "@else" : first ? "@if (" + branch.Condition + ")" : "@else if (" + branch.Condition + ")";
    }

    private static DocumentSymbolItem? Switch(ArzIf block, string source, DocumentText text)
    {
        var end = BlockEnd(source, block.SubjectOffset + block.Subject!.Length + 1);
        var branches = new List<DocumentSymbolItem>();
        for (var i = 0; i < block.Branches.Count; i++)
        {
            var branch = block.Branches[i];
            // To where the next one begins (at this one's "break"), the last to the "}" of the whole.
            var till = i + 1 < block.Branches.Count ? block.Branches[i + 1].Offset : end;
            var label = branch.Tests.Count > 0 ? text.RangeOf(branch.Tests[0].Offset, branch.Tests[0].Text.Length) : text.RangeOf(Default(source, branch.Offset), "default".Length);
            branches.Add(new DocumentSymbolItem(branch.Condition == null ? "default:" : string.Join(" ", branch.Tests.Select(test => "case " + test.Text + ":")), null, OutlineKind.Object,
                text.RangeOf(branch.Offset, Math.Max(0, till - branch.Offset)), label, [.. Blocks(branch.Children, source, text)]));
        }
        return new DocumentSymbolItem("@switch (" + block.Subject + ")", null, OutlineKind.Object, text.RangeOf(block.Offset, end - block.Offset),
            text.RangeOf(block.Offset + 1, "switch".Length), branches);
    }

    /// <summary>Where the "default" of a branch of a <c>@switch</c> is written, from where the branch begins.</summary>
    private static int Default(string source, int from)
    {
        var at = source.IndexOf("default", from, StringComparison.Ordinal);
        return at < 0 ? from : at;
    }

    private static DocumentSymbolItem? Foreach(ArzForeach loop, string source, DocumentText text)
    {
        // The header as it is written, from "@foreach" to the "{": what is in it may be more than a name and a collection.
        var brace = source.IndexOf('{', loop.ItemsOffset + loop.ItemsCode.Length + 1);
        if (brace < 0) return null;
        var header = source.Substring(loop.Offset + 1, brace - loop.Offset - 1).Trim();
        var end = BlockEnd(source, brace);
        return new DocumentSymbolItem("@" + header, null, OutlineKind.Object, text.RangeOf(loop.Offset, end - loop.Offset), text.RangeOf(loop.Offset + 1, "foreach".Length),
            [.. Blocks(loop.Children, source, text)]);
    }

    private static DocumentSymbolItem Style(ArzDocument document, string source, DocumentText text)
    {
        var start = document.StyleOffset;
        var end = BlockEnd(source, start);
        return new DocumentSymbolItem("@style", "样式规则", OutlineKind.Object, text.RangeOf(start, end - start), text.RangeOf(start + 1, "style".Length),
            [.. document.Styles.OfType<ArzElement>().Select(rule => Rule(rule, source, text)).OfType<DocumentSymbolItem>()]);
    }

    /// <summary>A rule named by what it selects — the type, its classes, the name of the part — and said by what it sets.</summary>
    private static DocumentSymbolItem? Rule(ArzElement rule, string source, DocumentText text)
    {
        var name = new StringBuilder(rule.Tag);
        var said = new List<string>();
        foreach (var attribute in rule.Attributes)
        {
            switch (attribute)
            {
                case ArzLiteralAttribute { Name: "Classes" } classes:
                    name.Append('.').Append(classes.Value.Trim().Replace(' ', '.'));
                    break;
                case ArzLiteralAttribute { Name: "Name" } part:
                    name.Append("[Name=\"").Append(part.Value).Append("\"]");
                    break;
                case ArzDirectiveAttribute selector:
                    name.Append(' ').Append('@').Append(selector.Kind);
                    break;
                case ArzLiteralAttribute set:
                    said.Add(set.Name + "=\"" + set.Value + "\"");
                    break;
            }
        }
        var end = ElementEnd(source, rule);
        return new DocumentSymbolItem(name.ToString(), said.Count == 0 ? null : string.Join(", ", said), OutlineKind.Property,
            text.RangeOf(rule.Offset, end - rule.Offset), text.RangeOf(rule.Offset + 1, rule.Tag.Length),
            [.. rule.Children.OfType<ArzElement>().Select(inside => Rule(inside, source, text)).OfType<DocumentSymbolItem>()]);
    }

    private static DocumentSymbolItem Theme(ArzThemeBlock theme, string source, DocumentText text)
    {
        var start = theme.Offset;
        var end = BlockEnd(source, start);
        return new DocumentSymbolItem("@theme", "设计变量", OutlineKind.Object, text.RangeOf(start, end - start), text.RangeOf(start + 1, "theme".Length),
            [.. theme.Variables.Select(variable =>
            {
                var line = source.IndexOf('\n', variable.Offset);
                var till = line < 0 ? source.Length : line;
                return new DocumentSymbolItem(variable.Name, variable.Value + (variable.Dark ? "（深色）" : ""), OutlineKind.Property,
                    text.RangeOf(variable.Offset, till - variable.Offset), text.RangeOf(variable.Offset, variable.Name.Length), []);
            })]);
    }

    // --- code ---

    private static IEnumerable<DocumentSymbolItem> Members(string code, int codeOffset, DocumentText text)
    {
        if (code.Trim().Length == 0) yield break;
        // Where a member of the parsed text is in the file: the code begins at codeOffset there, behind the wrapper here.
        var shift = codeOffset - Wrapper.Length;
        if (CSharpSyntaxTree.ParseText(Wrapper + code + "\n}", Options).GetRoot() is not CompilationUnitSyntax unit || unit.Members[0] is not ClassDeclarationSyntax inside) yield break;
        foreach (var member in inside.Members)
        {
            if (Member(member, shift, text) is { } item) yield return item;
        }
    }

    /// <summary>
    /// A member of a class, from its syntax: named by what it declares, said by its attributes and its signature (what
    /// it is, not how it is made), with the members of a type in it.
    /// </summary>
    private static DocumentSymbolItem? Member(MemberDeclarationSyntax member, int shift, DocumentText text)
    {
        DocumentSymbolItem Item(string name, OutlineKind kind, string? detail, SyntaxToken named, IEnumerable<DocumentSymbolItem> children)
            => new(name, detail, kind, text.RangeOf(shift + member.SpanStart, member.Span.Length), text.RangeOf(shift + named.SpanStart, named.Span.Length), [.. children]);

        var attributes = string.Join(" ", member.AttributeLists.SelectMany(list => list.Attributes.Select(attribute =>
            "[" + (list.Target == null ? string.Empty : list.Target.ToString() + ":") + attribute.Name + "]")));
        string Said(string signature) => attributes.Length == 0 ? signature : attributes + " " + signature;

        switch (member)
        {
            case FieldDeclarationSyntax field:
                return Item(string.Join(", ", field.Declaration.Variables.Select(variable => variable.Identifier.ValueText)), OutlineKind.Field,
                    Said(field.Declaration.Type.ToString()), field.Declaration.Variables[0].Identifier, []);
            case EventFieldDeclarationSyntax field:
                var events = string.Join(", ", field.Declaration.Variables.Select(variable => variable.Identifier.ValueText));
                return Item(events, OutlineKind.Event, Said("event " + field.Declaration.Type + " " + events), field.Declaration.Variables[0].Identifier, []);
            case PropertyDeclarationSyntax property:
                return Item(property.Identifier.ValueText, OutlineKind.Property, Said(property.Type + " " + property.Identifier.ValueText), property.Identifier, []);
            case IndexerDeclarationSyntax:
                return null;
            case MethodDeclarationSyntax method:
                return Item(method.Identifier.ValueText, OutlineKind.Method, Said(method.ReturnType + " " + method.Identifier.ValueText + method.TypeParameterList + method.ParameterList), method.Identifier, []);
            case ConstructorDeclarationSyntax constructor:
                return Item(constructor.Identifier.ValueText, OutlineKind.Constructor, constructor.Identifier.ValueText + constructor.ParameterList, constructor.Identifier, []);
            case EventDeclarationSyntax @event:
                return Item(@event.Identifier.ValueText, OutlineKind.Event, Said("event " + @event.Type + " " + @event.Identifier.ValueText), @event.Identifier, []);
            case DelegateDeclarationSyntax delegateType:
                return Item(delegateType.Identifier.ValueText, OutlineKind.Function, "delegate " + delegateType.ReturnType + " " + delegateType.Identifier.ValueText + delegateType.TypeParameterList + delegateType.ParameterList,
                    delegateType.Identifier, []);
            case OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax:
                return null;
            case RecordDeclarationSyntax record:
                return Item(record.Identifier.ValueText, record.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword) ? OutlineKind.Struct : OutlineKind.Class,
                    Said("record " + (record.ClassOrStructKeyword != default ? record.ClassOrStructKeyword.Text + " " : "") + record.Identifier.ValueText + record.TypeParameterList),
                    record.Identifier, record.Members.Select(inside => Member(inside, shift, text)).OfType<DocumentSymbolItem>());
            // An enum is a type of its own kind in the syntax (its members are not member declarations).
            case EnumDeclarationSyntax enumeration:
                return Item(enumeration.Identifier.ValueText, OutlineKind.Enum, Said("enum " + enumeration.Identifier.ValueText), enumeration.Identifier,
                    enumeration.Members.Select(memberOfEnum => new DocumentSymbolItem(memberOfEnum.Identifier.ValueText, null, OutlineKind.EnumMember,
                        text.RangeOf(shift + memberOfEnum.SpanStart, memberOfEnum.Span.Length), text.RangeOf(shift + memberOfEnum.Identifier.SpanStart, memberOfEnum.Identifier.Span.Length), [])));
            case TypeDeclarationSyntax type:
                var keyword = type.Kind() switch
                {
                    SyntaxKind.StructDeclaration => "struct",
                    SyntaxKind.InterfaceDeclaration => "interface",
                    _ => "class",
                };
                var kind = type.Kind() switch
                {
                    SyntaxKind.StructDeclaration => OutlineKind.Struct,
                    SyntaxKind.InterfaceDeclaration => OutlineKind.Interface,
                    _ => OutlineKind.Class,
                };
                return Item(type.Identifier.ValueText, kind, Said(keyword + " " + type.Identifier.ValueText + type.TypeParameterList), type.Identifier,
                    type.Members.Select(inside => Member(inside, shift, text)).OfType<DocumentSymbolItem>());
            default:
                return null;
        }
    }
}
