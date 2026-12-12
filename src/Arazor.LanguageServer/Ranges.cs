using Arazor.Generator;

namespace Arazor.LanguageServer;

/// <summary>
/// The part of a document a diagnostic belongs to. The compiler says where the thing that is wrong starts; the
/// editor underlines all of that thing, so that the underline is where the name is and not one character of it.
/// </summary>
internal static class Ranges
{
    public static TextRange Of(DocumentText document, int offset)
    {
        var text = document.Text;
        if (offset < 0) offset = 0;
        if (offset >= text.Length) return document.RangeOf(text.Length, 0);

        // A member is reported from the comment above it; a line break is a place of its own, spaces are not.
        while (offset < text.Length && (text[offset] == ' ' || text[offset] == '\t')) offset++;

        var length = NameLength(text, offset);
        if (length == 0 && offset < text.Length) length = 1;
        return document.RangeOf(offset, length);
    }

    private static int NameLength(string text, int start)
    {
        if (start >= text.Length) return 0;
        // "<Button" and "@foreach" start with a character that is not part of the name, and is underlined with it.
        if (text[start] == '<' || text[start] == '@')
        {
            var name = Word(text, start + 1);
            return name == 0 ? 0 : name + 1;
        }
        return Word(text, start);
    }

    /// <summary>An identifier, or the "@bind-Text" kind of directive attribute name.</summary>
    private static int Word(string text, int start)
    {
        var end = start;
        while (end < text.Length && (ArzLex.IsIdentPart(text[end]) || text[end] == '-')) end++;
        return end - start;
    }
}
