using System;
using System.Collections.Generic;
using System.Linq;
using Arazor.Generator;

namespace Arazor.LanguageServer;

/// <summary>
/// The tag or the attribute an offset in a file is in: where its name is written.
/// </summary>
internal readonly record struct Site(ArzElement Element, ArzAttribute? Attribute, int Offset, int Length)
{
    /// <summary>
    /// The tag or the attribute the offset is in the name of ("<c>&lt;Button</c>", "<c>&lt;/Button</c>", "<c>FontWeight</c>"). Null in
    /// the value of an attribute, in text, in the code of a block (<c>@if</c>, <c>@foreach</c>): there the name, if any,
    /// is in the C# the user wrote.
    /// </summary>
    /// <param name="text">The file's text: the name in a closing tag is where the element says it is only when it is there.</param>
    public static Site? Find(ArzDocument document, int offset, string text)
    {
        foreach (var part in document.Markup)
        {
            if (Find(part, offset, text) is { } found) return found;
        }
        return null;
    }

    public static Site? Find(ArzNode node, int offset, string text)
    {
        if (node is not ArzElement element) return Block(node, offset, text);

        // The name of a tag: "<Button".
        var name = element.Offset + 1;
        if (offset >= element.Offset && offset < name + element.Tag.Length) return new Site(element, null, name, element.Tag.Length);
        foreach (var attribute in element.Attributes)
        {
            if (offset >= attribute.Offset && offset < attribute.Offset + attribute.Name.Length) return new Site(element, attribute, attribute.Offset, attribute.Name.Length);
        }
        // The name in the closing tag: "</Button". What is there is another name (ARZ0003 says so): it is not this tag's.
        var close = element.CloseOffset;
        if (close >= 0 && offset >= close && offset < close + element.Tag.Length
            && string.CompareOrdinal(text, close, element.Tag, 0, element.Tag.Length) == 0) return new Site(element, null, close, element.Tag.Length);
        return Block(element, offset, text);
    }

    private static Site? Block(ArzNode node, int offset, string text) => node switch
    {
        ArzElement element => element.Children.Select(child => Find(child, offset, text)).FirstOrDefault(found => found != null),
        ArzIf ifNode => ifNode.Branches.Select(branch => branch.Children.Select(child => Find(child, offset, text)).FirstOrDefault(found => found != null))
            .FirstOrDefault(found => found != null),
        ArzForeach foreachNode => foreachNode.Children.Select(child => Find(child, offset, text)).FirstOrDefault(found => found != null),
        _ => null,
    };

    /// <summary>What a name is made of, with what Arazor adds to it in markup: "@" of a directive, "-" and ":" inside one.</summary>
    public static bool IsName(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '@' || c == '-' || c == ':';
}
