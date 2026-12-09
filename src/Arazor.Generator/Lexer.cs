using System;

namespace Arazor.Generator;

/// <summary>
/// C# lexical awareness: scans balanced regions (parens / braces / brackets) while correctly skipping
/// strings, verbatim strings, interpolated strings (with nested holes), raw strings, chars and comments.
/// C# has no regex literals, so no regex/division ambiguity has to be resolved.
/// </summary>
internal static class CsLex
{
    public static int SkipBalanced(string s, int start, char open, char close)
    {
        var n = s.Length;
        var i = start + 1;
        var depth = 1;
        while (i < n)
        {
            var c = s[i];
            if (c == open)
            {
                depth++;
                i++;
                continue;
            }
            if (c == close)
            {
                depth--;
                i++;
                if (depth == 0) return i;
                continue;
            }
            if (c == '"')
            {
                var end = SkipStringLike(s, i);
                if (end < 0) return -1;
                i = end;
                continue;
            }
            if (c == '\'')
            {
                var end = SkipChar(s, i);
                if (end < 0) return -1;
                i = end;
                continue;
            }
            if ((c == '$' || c == '@') && IsStringStart(s, i))
            {
                var end = SkipStringLike(s, i);
                if (end < 0) return -1;
                i = end;
                continue;
            }
            if (c == '/' && i + 1 < n && s[i + 1] == '/')
            {
                i += 2;
                while (i < n && s[i] != '\n') i++;
                continue;
            }
            if (c == '/' && i + 1 < n && s[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(s[i] == '*' && s[i + 1] == '/')) i++;
                i = Math.Min(n, i + 2);
                continue;
            }
            i++;
        }
        return -1;
    }

    /// <summary>Skips a literal (string / char) starting at s[start]; returns the index right after it, or -1.</summary>
    public static int SkipLiteral(string s, int start)
    {
        var c = s[start];
        if (c == '\'') return SkipChar(s, start);
        if (c == '"' || ((c == '$' || c == '@') && IsStringStart(s, start))) return SkipStringLike(s, start);
        return -1;
    }

    public static bool IsStringStart(string s, int i)
    {
        var n = s.Length;
        var j = i;
        while (j < n && (s[j] == '$' || s[j] == '@')) j++;
        return j < n && s[j] == '"' && j > i;
    }

    private static int SkipChar(string s, int i)
    {
        var n = s.Length;
        var j = i + 1;
        if (j < n && s[j] == '\\') j += 2;
        else if (j < n) j++;
        var guard = 0;
        while (j < n && s[j] != '\'' && guard++ < 12) j++;
        return j < n && s[j] == '\'' ? j + 1 : -1;
    }

    private static int SkipStringLike(string s, int i)
    {
        var n = s.Length;
        var j = i;
        var interpolated = false;
        var verbatim = false;
        while (j < n && (s[j] == '$' || s[j] == '@'))
        {
            if (s[j] == '$') interpolated = true;
            else verbatim = true;
            j++;
        }
        if (j >= n || s[j] != '"') return -1;

        var quotes = 0;
        while (j + quotes < n && s[j + quotes] == '"') quotes++;

        // Raw string literal (""" ... """)
        if (quotes >= 3)
        {
            var k = j + quotes;
            while (k < n)
            {
                if (s[k] == '"')
                {
                    var run = 0;
                    while (k + run < n && s[k + run] == '"') run++;
                    if (run >= quotes) return k + run;
                    k += run;
                }
                else k++;
            }
            return -1;
        }

        var k2 = j + 1;
        while (k2 < n)
        {
            var c = s[k2];
            if (verbatim)
            {
                if (c == '"')
                {
                    if (k2 + 1 < n && s[k2 + 1] == '"')
                    {
                        k2 += 2;
                        continue;
                    }
                    return k2 + 1;
                }
                if (interpolated && c == '{')
                {
                    if (k2 + 1 < n && s[k2 + 1] == '{')
                    {
                        k2 += 2;
                        continue;
                    }
                    var end = SkipBalanced(s, k2, '{', '}');
                    if (end < 0) return -1;
                    k2 = end;
                    continue;
                }
                k2++;
                continue;
            }

            if (c == '\\')
            {
                k2 += 2;
                continue;
            }
            if (c == '"') return k2 + 1;
            if (interpolated)
            {
                if (c == '{')
                {
                    if (k2 + 1 < n && s[k2 + 1] == '{')
                    {
                        k2 += 2;
                        continue;
                    }
                    var end = SkipBalanced(s, k2, '{', '}');
                    if (end < 0) return -1;
                    k2 = end;
                    continue;
                }
                if (c == '}')
                {
                    k2 += 2;
                    continue;
                }
            }
            k2++;
        }
        return -1;
    }
}

/// <summary>Razor transition scanning shared by the document parser and attribute-value parsing.</summary>
internal static class ArzLex
{
    public static bool IsIdentStart(char c) => char.IsLetter(c) || c == '_';

    public static bool IsIdentPart(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>
    /// Email heuristic (same as Razor): '@' sandwiched between alphanumerics is literal text, otherwise
    /// '@' followed by an identifier or '(' starts code.
    /// </summary>
    public static bool IsTransitionAt(string s, int i)
    {
        var next = i + 1 < s.Length ? s[i + 1] : '\0';
        if (!IsIdentStart(next) && next != '(') return false;
        var prev = i > 0 ? s[i - 1] : '\0';
        var emailLike = (char.IsLetterOrDigit(prev) || prev == '_' || prev == '-') && char.IsLetterOrDigit(next);
        return !emailLike;
    }

    /// <summary>
    /// Scans '@(...)' or an implicit expression '@global::ident.Chain(x)[0]' starting at s[i] == '@'.
    /// Returns the index right after the expression, or -1.
    /// </summary>
    public static int ScanAtExpression(string s, int i)
    {
        var n = s.Length;
        var j = i + 1;
        if (j >= n) return -1;
        var c = s[j];

        if (c == '(') return CsLex.SkipBalanced(s, j, '(', ')');
        if (!IsIdentStart(c)) return -1;

        while (j < n && IsIdentPart(s[j])) j++;

        while (j < n)
        {
            var d = s[j];
            if (d == '.' && j + 1 < n && IsIdentStart(s[j + 1]))
            {
                j++;
                while (j < n && IsIdentPart(s[j])) j++;
                continue;
            }
            // "global::X" and "alias::X": the qualifier belongs to the expression, it is not text after "global".
            if (d == ':' && j + 2 < n && s[j + 1] == ':' && IsIdentStart(s[j + 2]))
            {
                j += 2;
                while (j < n && IsIdentPart(s[j])) j++;
                continue;
            }
            if (d == '?' && j + 2 < n && s[j + 1] == '.' && IsIdentStart(s[j + 2]))
            {
                j += 2;
                while (j < n && IsIdentPart(s[j])) j++;
                continue;
            }
            if (d == '(' || d == '[')
            {
                var end = CsLex.SkipBalanced(s, j, d, d == '(' ? ')' : ']');
                if (end < 0) return -1;
                j = end;
                continue;
            }
            break;
        }
        return j;
    }

    private static readonly System.Collections.Generic.Dictionary<string, string> Entities =
        new System.Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["amp"] = "&", ["lt"] = "<", ["gt"] = ">", ["quot"] = "\"", ["apos"] = "'", ["nbsp"] = "\u00A0",
        };

    public static string DecodeEntities(string text)
    {
        if (text.IndexOf('&') < 0) return text;
        return System.Text.RegularExpressions.Regex.Replace(
            text,
            @"&(#[xX][0-9a-fA-F]+|#[0-9]+|[a-zA-Z][a-zA-Z0-9]*);",
            match =>
            {
                var body = match.Groups[1].Value;
                if (body.StartsWith("#x", StringComparison.OrdinalIgnoreCase) || body.StartsWith("#X", StringComparison.OrdinalIgnoreCase))
                {
                    return char.ConvertFromUtf32(Convert.ToInt32(body.Substring(2), 16));
                }
                if (body.StartsWith("#", StringComparison.Ordinal))
                {
                    return char.ConvertFromUtf32(Convert.ToInt32(body.Substring(1), 10));
                }
                return Entities.TryGetValue(body, out var value) ? value : match.Value;
            });
    }
}
