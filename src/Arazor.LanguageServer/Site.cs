using System;
using System.Collections.Generic;
using System.Linq;
using Arazor.Generator;

namespace Arazor.LanguageServer;

/// <summary>The tag or the attribute an offset in a file is in: where its name is written.</summary>
internal readonly record struct Site(ArzElement Element, ArzAttribute? Attribute, int Offset, int Length)
{
    /// <summary>
    /// The tag or the attribute the offset is in the name of ("<c>&lt;Button</c>", "<c>FontWeight</c>"). Closing tags are
    /// not in the document. Null in the value of an attribute, in text, in the code of a block (<c>@if</c>, <c>@foreach</c>):
    /// there the name, if any, is in the C# the user wrote.
    /// </summary>
    public static Site? Find(ArzNode node, int offset)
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

    /// <summary>What a name is made of, with what Arazor adds to it in markup: "@" of a directive, "-" and ":" inside one.</summary>
    public static bool IsName(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '@' || c == '-' || c == ':';
}
