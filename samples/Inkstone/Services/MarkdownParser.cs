using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Inkstone.Models;

namespace Inkstone.Services;

/// <summary>
/// The deliberately small Markdown subset supported by Inkstone. It has no third-party parser dependency:
/// blocks are lines in MarkdownModels' records, inline content is a small recursive tree.
/// </summary>
public static class MarkdownParser
{
    private static readonly Regex HeadingClosing = new(@"\s+#+\s*$", RegexOptions.Compiled);

    public static IReadOnlyList<MdBlock> Parse(string markdown, string? documentDirectory = null)
    {
        markdown = Normalize(markdown);
        var lines = markdown.Split('\n');
        var blocks = new List<MdBlock>();
        var i = 0;
        while (i < lines.Length)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                i++;
                continue;
            }

            if (TryFenceStart(line, out var language))
            {
                var code = new List<string>();
                i++;
                while (i < lines.Length && !IsFenceEnd(lines[i]))
                {
                    code.Add(lines[i]);
                    i++;
                }
                if (i < lines.Length) i++;
                blocks.Add(new MdCode(language, string.Join("\n", code)));
                continue;
            }

            if (TryHeading(line, out var level, out var headingText))
            {
                blocks.Add(new MdHeading(level, ParseInlines(headingText, documentDirectory)));
                i++;
                continue;
            }

            if (IsRule(line))
            {
                blocks.Add(new MdRule());
                i++;
                continue;
            }

            if (TryQuoteLine(line, out _))
            {
                var quoted = new List<string>();
                while (i < lines.Length && TryQuoteLine(lines[i], out var content))
                {
                    quoted.Add(content);
                    i++;
                }
                var inlines = ParseInlines(JoinParagraphLines(quoted), documentDirectory);
                blocks.Add(new MdQuote(inlines));
                continue;
            }

            if (TryListLine(line, out var ordered, out var marker, out var listText))
            {
                var items = new List<MdListItem>();
                while (i < lines.Length &&
                       TryListLine(lines[i], out var nextOrdered, out var nextMarker, out var nextText) &&
                       nextOrdered == ordered)
                {
                    items.Add(new MdListItem(nextMarker, ParseInlines(nextText, documentDirectory)));
                    i++;
                }
                blocks.Add(new MdList(ordered, items));
                continue;
            }

            var paragraphLines = new List<string>();
            while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]) && !IsBlockStart(lines[i]))
            {
                paragraphLines.Add(lines[i]);
                i++;
            }
            // A malformed line that starts like a block is still a paragraph, so the loop above always advances.
            if (paragraphLines.Count == 0)
            {
                paragraphLines.Add(lines[i]);
                i++;
            }
            var paragraphInlines = ParseInlines(JoinParagraphLines(paragraphLines), documentDirectory);
            if (paragraphInlines.Count == 1 && paragraphInlines[0] is MdImageInline image)
            {
                blocks.Add(new MdImageBlock(image.Alt, image.Source, image.Title, image.ResolvedPath, image.IsRemote));
            }
            else
            {
                blocks.Add(new MdParagraph(paragraphInlines));
            }
        }

        // Key by index and block kind. Text edits inside a paragraph keep the component (and its inline effect);
        // an image row survives edits elsewhere in the same position.
        return blocks
            .Select((block, index) => block with { Key = index.ToString(CultureInfo.InvariantCulture) + ":" + block.GetType().Name })
            .ToList();
    }

    private static string Normalize(string markdown)
    {
        if (markdown.Length > 0 && markdown[0] == '\uFEFF') markdown = markdown[1..];
        return markdown.Replace("\r\n", "\n").Replace('\r', '\n');
    }

    private static bool IsBlockStart(string line)
        => TryFenceStart(line, out _) || TryHeading(line, out _, out _) || IsRule(line) ||
           TryQuoteLine(line, out _) || TryListLine(line, out _, out _, out _);

    private static string JoinParagraphLines(IReadOnlyList<string> lines)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].TrimStart();
            var hard = line.EndsWith("\\", StringComparison.Ordinal);
            if (hard)
            {
                line = line[..^1];
            }
            else if (line.EndsWith("  ", StringComparison.Ordinal))
            {
                line = line.TrimEnd();
                hard = true;
            }
            else
            {
                line = line.TrimEnd();
            }
            builder.Append(line);
            if (i < lines.Count - 1) builder.Append(hard ? '\n' : ' ');
        }
        return builder.ToString();
    }

    private static string Body(string line)
    {
        var i = 0;
        while (i < line.Length && i < 3 && line[i] == ' ') i++;
        return line[i..];
    }

    private static bool TryFenceStart(string line, out string language)
    {
        language = "";
        var body = Body(line);
        if (!body.StartsWith("```", StringComparison.Ordinal)) return false;
        var rest = body[3..].Trim();
        var split = rest.IndexOfAny(new[] { ' ', '\t' });
        language = split < 0 ? rest : rest[..split];
        return true;
    }

    private static bool IsFenceEnd(string line)
    {
        var body = Body(line).TrimEnd();
        return body.Length >= 3 && body.All(c => c == '`');
    }

    private static bool TryHeading(string line, out int level, out string text)
    {
        var body = Body(line);
        level = 0;
        while (level < body.Length && body[level] == '#') level++;
        text = "";
        if (level is < 1 or > 6) return false;
        if (level < body.Length && body[level] != ' ' && body[level] != '\t') return false;
        var rest = body[level..].Trim();
        rest = HeadingClosing.Replace(rest, "").TrimEnd();
        text = rest;
        return true;
    }

    private static bool IsRule(string line)
    {
        var body = Body(line).Trim();
        if (body.Length < 3) return false;
        var marker = body[0];
        if (marker != '-' && marker != '*' && marker != '_') return false;
        var count = 0;
        foreach (var c in body)
        {
            if (c == marker) count++;
            else if (!char.IsWhiteSpace(c)) return false;
        }
        return count >= 3;
    }

    private static bool TryQuoteLine(string line, out string content)
    {
        var body = Body(line);
        if (!body.StartsWith('>'))
        {
            content = "";
            return false;
        }
        content = body.Length > 1 && body[1] == ' ' ? body[2..] : body[1..];
        return true;
    }

    private static bool TryListLine(string line, out bool ordered, out string marker, out string text)
    {
        var body = Body(line);
        ordered = false;
        marker = "";
        text = "";
        if (body.Length >= 2 && (body[0] == '-' || body[0] == '+' || body[0] == '*') &&
            (body[1] == ' ' || body[1] == '\t'))
        {
            marker = "•";
            text = body[2..].TrimStart();
            return true;
        }

        var digits = 0;
        while (digits < body.Length && char.IsDigit(body[digits])) digits++;
        if (digits == 0 || digits >= body.Length || (body[digits] != '.' && body[digits] != ')')) return false;
        if (digits + 1 >= body.Length || (body[digits + 1] != ' ' && body[digits + 1] != '\t')) return false;
        ordered = true;
        marker = body[..(digits + 1)];
        text = body[(digits + 2)..].TrimStart();
        return true;
    }

    public static IReadOnlyList<MdInline> ParseInlines(string text, string? documentDirectory = null)
    {
        var result = new List<MdInline>();
        var plain = new StringBuilder();

        void Flush()
        {
            if (plain.Length == 0) return;
            result.Add(new MdText(plain.ToString()));
            plain.Clear();
        }

        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length && IsEscapable(text[i + 1]))
            {
                plain.Append(text[i + 1]);
                i += 2;
                continue;
            }
            if (c == '\n')
            {
                Flush();
                result.Add(new MdHardBreak());
                i++;
                continue;
            }
            if (c == '`')
            {
                var ticks = RunLength(text, i, '`');
                var close = FindBacktickClose(text, i + ticks, ticks);
                if (close >= 0)
                {
                    Flush();
                    result.Add(new MdCodeSpan(TrimCodeSpan(text[(i + ticks)..close])));
                    i = close + ticks;
                    continue;
                }
            }
            if (c == '!' && i + 1 < text.Length && text[i + 1] == '[' && TryLink(text, i + 1, out var imageLabelEnd, out var imageTarget))
            {
                Flush();
                var alt = Unescape(imageLabelEnd.Label);
                result.Add(MakeImage(alt, imageTarget, documentDirectory));
                i = imageLabelEnd.End;
                continue;
            }
            if (c == '[' && TryLink(text, i, out var linkLabel, out var linkTarget))
            {
                Flush();
                result.Add(new MdLink(linkTarget.Url, ParseInlines(linkLabel.Label, documentDirectory)));
                i = linkLabel.End;
                continue;
            }
            if (c == '*' || c == '_')
            {
                var run = RunLength(text, i, c);
                var useStrong = run >= 2;
                var delimiter = useStrong ? (run >= 3 ? 3 : 2) : 1;
                if (!(c == '_' && i > 0 && char.IsLetterOrDigit(text[i - 1])) &&
                    TryFindDelimiter(text, i + delimiter, c, delimiter, out var close))
                {
                    Flush();
                    var inner = ParseInlines(text[(i + delimiter)..close], documentDirectory);
                    MdInline node = useStrong
                        ? new MdStrong(delimiter == 3 ? new MdInline[] { new MdEmphasis(inner) } : inner)
                        : new MdEmphasis(inner);
                    result.Add(node);
                    i = close + delimiter;
                    continue;
                }
            }
            plain.Append(c);
            i++;
        }
        Flush();
        return result;
    }

    private static MdImageInline MakeImage(string alt, LinkTarget target, string? documentDirectory)
    {
        var (resolved, remote) = ResolveImage(target.Url, documentDirectory);
        return new MdImageInline(alt, target.Url, target.Title, resolved, remote);
    }

    private static (string? ResolvedPath, bool IsRemote) ResolveImage(string source, string? documentDirectory)
    {
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            return (null, true);
        if (source.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                source = new Uri(source).LocalPath;
            }
            catch (UriFormatException)
            {
                return (null, false);
            }
        }
        try
        {
            source = Uri.UnescapeDataString(source);
            if (Path.IsPathRooted(source)) return (Path.GetFullPath(source), false);
            if (documentDirectory == null) return (null, false);
            return (Path.GetFullPath(Path.Combine(documentDirectory, source)), false);
        }
        catch (Exception ex) when (ex is ArgumentException or UriFormatException or NotSupportedException or PathTooLongException)
        {
            return (null, false);
        }
    }

    private static string Unescape(string text)
        => ParseInlines(text).OfType<MdText>().Aggregate(new StringBuilder(), (b, t) => b.Append(t.Text)).ToString();

    private static string TrimCodeSpan(string code)
    {
        if (code.Length >= 2 && code[0] == ' ' && code[^1] == ' ' && code.Trim().Length > 0) return code[1..^1];
        return code;
    }

    private static int FindBacktickClose(string text, int start, int ticks)
    {
        var i = start;
        while (i < text.Length)
        {
            var found = text.IndexOf('`', i);
            if (found < 0) return -1;
            var n = RunLength(text, found, '`');
            if (n == ticks) return found;
            i = found + n;
        }
        return -1;
    }

    private static bool TryFindDelimiter(string text, int start, char marker, int length, out int close)
    {
        close = -1;
        var i = start;
        while (i < text.Length)
        {
            if (text[i] == '\\')
            {
                i += 2;
                continue;
            }
            if (text[i] != marker)
            {
                i++;
                continue;
            }
            var run = RunLength(text, i, marker);
            if (run >= length)
            {
                // For a single emphasis marker, skip a strong run: *a **b** c* must close on the last star.
                if (length == 1 && run >= 2)
                {
                    i += run;
                    continue;
                }
                close = i + run - length;
                return close > start;
            }
            i += run;
        }
        return false;
    }

    private static int RunLength(string text, int start, char c)
    {
        var i = start;
        while (i < text.Length && text[i] == c) i++;
        return i - start;
    }

    private static bool IsEscapable(char c)
        => c is '\\' or '`' or '*' or '_' or '[' or ']' or '(' or ')' or '!' or '#' or '>' or '-' or '+' or '.';

    private readonly record struct LinkLabel(string Label, int End);

    private readonly record struct LinkTarget(string Url, string? Title);

    private static bool TryLink(string text, int open, out LinkLabel label, out LinkTarget target)
    {
        label = default;
        target = default;
        var close = FindClosing(text, open + 1, ']');
        if (close < 0 || close + 1 >= text.Length || text[close + 1] != '(') return false;
        var end = FindLinkClose(text, close + 2);
        if (end < 0) return false;
        var labelText = text[(open + 1)..close];
        var rawTarget = text[(close + 2)..end].Trim();
        var (url, title) = SplitTarget(rawTarget);
        label = new LinkLabel(labelText, end + 1);
        target = new LinkTarget(url, title);
        return true;
    }

    private static int FindClosing(string text, int start, char closing)
    {
        for (var i = start; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
                continue;
            }
            if (text[i] == closing) return i;
        }
        return -1;
    }

    private static int FindLinkClose(string text, int start)
    {
        var depth = 0;
        for (var i = start; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
                continue;
            }
            if (text[i] == '(') depth++;
            else if (text[i] == ')')
            {
                if (depth == 0) return i;
                depth--;
            }
        }
        return -1;
    }

    private static (string Url, string? Title) SplitTarget(string raw)
    {
        if (raw.StartsWith('<'))
        {
            var close = raw.IndexOf('>');
            if (close > 1)
            {
                var url = raw[1..close];
                var rest = raw[(close + 1)..].Trim();
                return (url, StripTitle(rest));
            }
        }
        var space = raw.IndexOfAny(new[] { ' ', '\t' });
        if (space < 0) return (raw, null);
        return (raw[..space], StripTitle(raw[(space + 1)..].Trim()));
    }

    private static string? StripTitle(string text)
    {
        if (text.Length >= 2 && ((text[0] == '"' && text[^1] == '"') || (text[0] == '\'' && text[^1] == '\'')))
            return text[1..^1];
        return null;
    }
}
