using System;
using System.Collections.Generic;
using System.Linq;
using Arazor.Generator;
using Microsoft.CodeAnalysis;

namespace Arazor.LanguageServer;

/// <summary>
/// A <c>@using</c> or a <c>@namespace</c> line at the top of a file. <see cref="Name"/> is the namespace (or, after "static" or
/// an alias's "=", the type) it names, and <see cref="NameOffset"/> is where it starts in the file.
/// </summary>
internal sealed record UsingLine(string Keyword, string? Alias, bool Static, string Name, int NameOffset);

/// <summary>
/// Where a name is written in a <c>@using</c> or a <c>@namespace</c> line, as far as the cursor is in it: in
/// "<c>@using System.Collections.Generic;</c>" with the cursor in "Collections" it is "System.Collections".
/// </summary>
internal readonly record struct UsingAt(string Name, int Offset, int Length);

/// <summary>
/// What is being written where the cursor is in a <c>@using</c> or a <c>@namespace</c> line: the part of the name the cursor
/// is in — what is typed of it (<see cref="Typed"/>), and the whole of that part in the file, which is what an item goes in
/// place of (<see cref="Offset"/>, <see cref="Length"/>). Right behind the keyword, with nothing of the name written, the
/// part is empty and stands where the name begins.
/// </summary>
internal readonly record struct UsingTyping(string Keyword, string Typed, int Offset, int Length)
{
    /// <summary>The namespace the part being written is in: "" for one at the top.</summary>
    public string Container { get; internal init; } = string.Empty;

    /// <summary>True where a type can be written too: after "static", or after the "=" of an alias.</summary>
    public bool Types { get; internal init; }

    /// <summary>Where the name the line writes ends.</summary>
    public int End { get; internal init; }

    /// <summary>True when the line has its ";" already.</summary>
    public bool Terminated { get; internal init; }

    /// <summary>
    /// True when a space stands between the line's keyword (or its "static", or the "=" of its alias) and the name: where
    /// none does, the chosen name is written after one.
    /// </summary>
    public bool Spaced { get; internal init; }
}

/// <summary>
/// The <c>@using</c> and <c>@namespace</c> lines of a file. The parser keeps what they name as a string and nowhere else,
/// so they are read here off the top of the file, the way the parser reads it: the lines are where a name of the
/// markup's is not, and they are the same whether the rest of the file parses or not.
/// </summary>
internal static class Usings
{
    private static bool Part(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static bool NameChar(char c) => Part(c) || c == '.';

    /// <summary>A directive as the top of the file is read: its keyword, where what it names begins, and where its text ends — at its ";" or at its line break.</summary>
    private readonly record struct Directive(string Keyword, int After, int To);

    private readonly record struct Scanned(IReadOnlyList<UsingLine> Lines, IReadOnlyList<Directive> Directives);

    /// <param name="root">
    /// The root element of the file, for the directives the parser also takes after it: null when the file does not parse. It may
    /// be of what the file was, the file being written on since it was parsed (<see cref="Behind"/>).
    /// </param>
    public static IReadOnlyList<UsingLine> Lines(string text, ArzElement? root = null) => Read(text, root).Lines;

    private static Scanned Read(string text, ArzElement? root)
    {
        var lines = new List<UsingLine>();
        var directives = new List<Directive>();
        var from = Scan(text, 0, lines, directives);
        // A directive is also the file's where the parser takes one after the root element, and nowhere else inside the
        // markup.
        var behind = Behind(text, root);
        if (behind >= 0 && behind > from) Scan(text, behind, lines, directives);
        return new(lines, directives);
    }

    /// <summary>
    /// Where the root element of a file ends, behind its "&gt;": behind the root's closing tag, or behind its start tag when it
    /// closes itself. -1 when there is none to go by. The element may have been made of what the file was: it is gone by only
    /// where its tags are still written.
    /// </summary>
    private static int Behind(string text, ArzElement? root)
    {
        if (root == null || !At(text, root.Offset + 1, root.Tag)) return -1;
        if (root.CloseOffset < 0) return StartTagEnd(text, root.Offset);
        return At(text, root.CloseOffset - 2, "</") ? text.IndexOf('>', root.CloseOffset) + 1 : -1;
    }

    /// <summary>Where the start tag that begins at an offset ends, behind its "&gt;": one in a value does not end it.</summary>
    private static int StartTagEnd(string text, int from)
    {
        char quote = '\0';
        for (var i = from; i < text.Length; i++)
        {
            if (quote != '\0')
            {
                if (text[i] == quote) quote = '\0';
            }
            else if (text[i] is '"' or '\'') quote = text[i];
            else if (text[i] == '>') return i + 1;
        }
        return -1;
    }

    /// <summary>Reads the directives from an offset on, to where the markup starts. Says where it stopped.</summary>
    private static int Scan(string text, int from, List<UsingLine> lines, List<Directive> directives)
    {
        var n = text.Length;
        var i = from;
        while (i < n)
        {
            while (i < n && char.IsWhiteSpace(text[i])) i++;
            if (i >= n) break;
            if (At(text, i, "@*"))
            {
                var end = text.IndexOf("*@", i + 2, StringComparison.Ordinal);
                i = end < 0 ? n : end + 2;
                continue;
            }
            if (At(text, i, "<!--"))
            {
                var end = text.IndexOf("-->", i + 4, StringComparison.Ordinal);
                i = end < 0 ? n : end + 3;
                continue;
            }
            if (text[i] != '@') break;
            var word = i + 1;
            var after = word;
            while (after < n && ArzLex.IsIdentPart(text[after])) after++;
            var keyword = text.Substring(word, after - word);
            if (keyword == "code" || keyword == "style")
            {
                // The block is passed over as a whole: a "}" in a string in it does not end it.
                while (after < n && char.IsWhiteSpace(text[after])) after++;
                if (after >= n || text[after] != '{') break;
                var close = CsLex.SkipBalanced(text, after, '{', '}');
                i = close < 0 ? n : close;
                continue;
            }
            if (keyword != "using" && keyword != "namespace" && keyword != "accessibility") break;
            // What the parser reads: up to the ";" or the end of the line.
            var to = after;
            while (to < n && text[to] != ';' && text[to] != '\n') to++;
            directives.Add(new Directive(keyword, after, to));
            if (keyword != "accessibility" && Line(text, keyword, after, to) is { } line) lines.Add(line);
            i = to < n && text[to] == ';' ? to + 1 : to;
        }
        return i;
    }

    private static bool At(string text, int offset, string piece) => offset + piece.Length <= text.Length && string.CompareOrdinal(text, offset, piece, 0, piece.Length) == 0;

    /// <param name="from">Where the parser starts reading what the directive names: after its keyword.</param>
    /// <param name="to">The ";" or the end of the line.</param>
    private static UsingLine? Line(string text, string keyword, int from, int to)
    {
        var i = from;
        while (i < to && char.IsWhiteSpace(text[i])) i++;
        var start = i;
        var end = to;
        while (end > i && char.IsWhiteSpace(text[end - 1])) end--;
        if (i == end) return null;
        var body = text.Substring(i, end - i);

        var static_ = false;
        string? alias = null;
        var name = body;
        var at = 0;
        if (keyword == "using")
        {
            if (name.StartsWith("static", StringComparison.Ordinal) && name.Length > 6 && char.IsWhiteSpace(name[6]))
            {
                static_ = true;
                at = 7;
                while (at < name.Length && char.IsWhiteSpace(name[at])) at++;
                name = name.Substring(at);
            }
            var equals = name.IndexOf('=');
            if (equals >= 0)
            {
                // "@using Short = Some.Namespace.Type": what is named is after the "=".
                alias = name.Substring(0, equals).TrimEnd();
                at += equals + 1;
                while (at < body.Length && char.IsWhiteSpace(body[at])) at++;
                name = body.Substring(at);
            }
        }
        if (name.Length == 0 || !name.All(NameChar)) return null;
        return new UsingLine(keyword, alias, static_, name, start + at);
    }

    /// <summary>The part of the name in a line of the file that the offset is in, or right after which it is.</summary>
    public static UsingAt? At(string text, int offset, ArzElement? root = null)
    {
        foreach (var line in Lines(text, root))
        {
            var end = line.NameOffset + line.Name.Length;
            if (offset < line.NameOffset || offset > end) continue;
            // The part that ends where the cursor is: at the next "." from it, or at the end of the name.
            var last = Math.Min(offset, Math.Max(end - 1, line.NameOffset));
            var dot = text.IndexOf('.', last);
            var to = dot >= 0 && dot < end ? dot : end;
            return new UsingAt(text.Substring(line.NameOffset, to - line.NameOffset), line.NameOffset, to - line.NameOffset);
        }
        return null;
    }

    /// <summary>
    /// What is being written where the cursor is in a <c>@using</c> or a <c>@namespace</c> line: the part of the name it is
    /// in, as far as it is typed ("<c>System.Li|</c>", "<c>System.L|inq</c>", "<c>System.|</c>"), or an empty one right
    /// behind the keyword ("<c>@using |</c>") and between the "static" or the "=" of an alias and the name. Null anywhere
    /// else: in the keyword, behind the ";" of the line, in the name an alias goes by, on a line with anything in it but
    /// a name.
    /// </summary>
    public static UsingTyping? Typing(string text, int offset, ArzElement? root = null)
    {
        foreach (var directive in Read(text, root).Directives)
        {
            // At the ";" is still in the line; behind it is not.
            if (directive.Keyword is not ("using" or "namespace") || offset < directive.After || offset > directive.To) continue;
            var from = directive.After;
            var types = false;
            if (directive.Keyword == "using")
            {
                // "static" as the line's first word, whole: a type is named after it.
                var word = from;
                while (word < directive.To && char.IsWhiteSpace(text[word])) word++;
                if (At(text, word, "static") && (word + 6 >= directive.To || !Part(text[word + 6])))
                {
                    types = true;
                    from = word + 6;
                }
                var equals = text.IndexOf('=', from);
                // The name an alias goes by is nothing to suggest ("@using Short|", "@using Short |"); what it is another
                // name for is ("@using Short = Models.Mod|").
                if (equals >= 0 && equals < directive.To)
                {
                    if (offset <= equals) return null;
                    types = true;
                    from = equals + 1;
                }
            }
            var start = from;
            while (start < directive.To && char.IsWhiteSpace(text[start])) start++;
            var end = start;
            while (end < directive.To && NameChar(text[end])) end++;
            // What stands behind the name is the end of the line: a line with anything else in it is not one being written.
            for (var i = end; i < directive.To; i++)
            {
                if (!char.IsWhiteSpace(text[i])) return null;
            }
            // The part the cursor is in: from behind the "." before it to the "." after it, or the end of the name.
            var at = Math.Clamp(offset, start, end);
            var part = at;
            while (part > start && text[part - 1] != '.') part--;
            var next = part;
            while (next < end && text[next] != '.') next++;
            return new UsingTyping(directive.Keyword, text[part..at], part, next - part)
            {
                Container = part > start ? text[start..(part - 1)] : string.Empty,
                Types = types,
                End = end,
                Terminated = directive.To < text.Length && text[directive.To] == ';',
                Spaced = start > from,
            };
        }
        return null;
    }

    /// <summary>A namespace or a type by the name it is written with in a <c>@using</c>: "System.Linq", "System.Math".</summary>
    public static INamespaceOrTypeSymbol? Named(Compilation compilation, string dotted)
        => compilation.GetTypeByMetadataName(dotted) is { } type ? type : Namespace(compilation, dotted);

    private static INamespaceSymbol? Namespace(Compilation compilation, string dotted)
    {
        INamespaceSymbol? ns = compilation.GlobalNamespace;
        foreach (var part in dotted.Split('.'))
        {
            if (ns == null) return null;
            ns = ns.GetNamespaceMembers().FirstOrDefault(member => member.Name == part);
        }
        return ns;
    }

    /// <summary>
    /// How the <c>@using</c> lines of a file end: with a ";" where the file writes one, which is the parser's to take or to
    /// leave, and with nothing where it does not. A line written here ends as the file's do.
    /// </summary>
    public static string Terminator(string text)
    {
        foreach (var directive in Read(text, null).Directives)
        {
            if (directive.Keyword == "using" && directive.To < text.Length && text[directive.To] == ';') return ";";
        }
        return string.Empty;
    }

    /// <summary>
    /// Where a type's namespace goes in a file: after the last <c>@using</c> line, or at the top when there is none. What is
    /// put there is <paramref name="head"/>, the namespace, and <paramref name="tail"/> — the ";" the file's lines end
    /// with, and a line break, so that what follows is on its own line as it was.
    /// </summary>
    public static (int Offset, string Head, string Tail) WhereATypeIsImported(string text, string lineEnd)
    {
        var ends = Read(text, null).Directives.Where(directive => directive.Keyword == "using").Select(directive => EndOfLine(text, directive)).ToList();
        var tail = Terminator(text) + lineEnd;
        return (ends.Count == 0 ? 0 : ends.Max(), "@using ", tail);
    }

    private static int EndOfLine(string text, Directive directive)
    {
        var i = directive.To < text.Length && text[directive.To] == ';' ? directive.To + 1 : directive.To;
        while (i < text.Length && text[i] != '\n' && text[i] != '\r') i++;
        return i < text.Length ? i + (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1) : text.Length;
    }
}
