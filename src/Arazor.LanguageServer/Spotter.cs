using System;
using System.Collections.Generic;
using System.Text;
using Arazor.Generator;

namespace Arazor.LanguageServer;

/// <summary>What the cursor is in, when it is in something a name or a value can be written in.</summary>
internal enum SpotKind
{
    /// <summary>The name of a tag, after its "&lt;".</summary>
    TagName,

    /// <summary>The name of an attribute in a start tag, after a space.</summary>
    AttributeName,

    /// <summary>The value of an attribute, after its "=" or after its opening quote.</summary>
    AttributeValue,
}

/// <summary>Where in a file the user writes C#.</summary>
internal enum CodeKind
{
    /// <summary>The value of an attribute, after its "@": an expression.</summary>
    Value,

    /// <summary>An expression in text, after its "@", or the "@" alone: an expression, or a block that begins there.</summary>
    Text,

    /// <summary>
    /// Between the parentheses of an <c>@if</c>, an <c>@else if</c>, a <c>@foreach</c>, a <c>@switch</c>, and behind the
    /// "case" of an <c>@switch</c>: an expression.
    /// </summary>
    Condition,

    /// <summary>The <c>@code</c> block of the file: members, and statements in them.</summary>
    Code,

    /// <summary>
    /// What a <c>@using</c> or a <c>@namespace</c> line at the top of the file names: a namespace, or a type after "static"
    /// or after the "=" of an alias.
    /// </summary>
    Using,
}

/// <summary>
/// Where the cursor is in the C# the user writes. <see cref="Closers"/> is what comes after it to close what is open
/// there, from the inside out: the quote of a value, the "&gt;" of its tag, the "}" of a block, the closing tag of an
/// element. With the text as far as the cursor and this after it, the file reads as a whole one, with the cursor in
/// the C# that is written there (<see cref="CSharpCompletion"/>).
/// </summary>
internal sealed record CodePlace(CodeKind Kind, string Closers);

/// <summary>
/// Where in the markup the cursor is, read off the text as it is being written: what is not finished counts as
/// unfinished, a tag without its "&gt;" and a value without its closing quote. The parser cannot say this: on a
/// file that is still being written it gives up.
/// </summary>
internal sealed record Spot
{
    public required SpotKind Kind { get; init; }

    /// <summary>The element whose start tag the cursor is in, by the name as typed.</summary>
    public required string Tag { get; init; }

    /// <summary>The attribute whose value is being written (<see cref="SpotKind.AttributeValue"/>).</summary>
    public string? Attribute { get; init; }

    /// <summary>
    /// Where the chosen text goes: in place of what lies from <see cref="Start"/> up to <see cref="End"/>, which is
    /// the rest of the word the cursor is in included. What lies from <see cref="Start"/> up to the cursor is
    /// <see cref="Prefix"/>.
    /// </summary>
    public required int Start { get; init; }

    public required int End { get; init; }

    public required string Prefix { get; init; }

    /// <summary>A tag whose start tag has its "&gt;" already: its name is replaced, and nothing is added after it.</summary>
    public bool TagClosed { get; init; }

    /// <summary>An attribute whose "=" is already behind its name: the name is replaced, and no value is added.</summary>
    public bool ValueFollows { get; init; }

    /// <summary>A value whose quotes are typed already: the cursor is inside them.</summary>
    public bool Quoted { get; init; }

    /// <summary>The attributes written before this one in the start tag, by name as typed.</summary>
    public required IReadOnlyList<string> Written { get; init; }

    /// <summary>
    /// The element lies directly in the block of a <c>@foreach</c>, which is the one place <c>@key</c> is accepted.
    /// </summary>
    public bool RowRoot { get; init; }

    /// <summary>
    /// The element this one lies directly in, when it lies directly in one: a child of a component is where
    /// <c>@slot</c> goes.
    /// </summary>
    public string? Parent { get; init; }

    /// <summary>
    /// Where the markup of the file begins: what comes before is its directives, its comments and its spaces,
    /// which is the only part of a file that says what a name means.
    /// </summary>
    public required int PreambleEnd { get; init; }

    /// <summary>
    /// The element lies in the <c>@style</c> block of the file: it is a rule, not a control. A rule takes the classes
    /// it selects by and the properties it sets, and none of what only a control in a view takes.
    /// </summary>
    public bool InStyle { get; init; }
}

/// <summary>
/// Reads a file from its start up to the cursor the way the parser reads a finished one, without stopping at what
/// is unfinished: comments, C#, the conditions of blocks and attribute values are passed over, and the elements
/// and blocks that are open there are kept, for what they allow to be written inside them.
/// </summary>
internal static class Spotter
{
    public static Spot? Find(string text, int offset) => Read(text, offset).Spot;

    /// <summary>
    /// Where the cursor is in a name or a value of the markup, and where it is in the C# of the file. The second is
    /// given where the first is not (after an "@", in an expression, in <c>@code</c>), and for the value of an attribute,
    /// which is a name from a list or an expression.
    /// </summary>
    public static (Spot? Spot, CodePlace? Code) Read(string text, int offset)
    {
        if (text.Length == 0) return (null, null);
        var reading = new Reading(text, Math.Clamp(offset, 0, text.Length));
        var spot = reading.Run();
        return (spot, reading.Place(spot));
    }

    private sealed class Reading
    {
        private readonly string _s;
        private readonly int _n;
        private readonly int _at;
        private int _i;
        private readonly List<Frame> _frames = new();
        private int _preamble = -1;
        private int _styleAt = -1;
        private CodeKind? _code;
        private string _closers = string.Empty;

        internal Reading(string text, int offset)
        {
            _s = text;
            _n = text.Length;
            _at = offset;
        }

        /// <summary>
        /// An element that is open (whose content is being read), or a block: the body of an <c>@if</c> branch, of
        /// a <c>@foreach</c>, of a <c>@switch</c>.
        /// </summary>
        private readonly record struct Frame(bool Element, string Name, bool Foreach, bool Switch, bool Template = false);

        private enum Scan
        {
            /// <summary>Read past it. Go on.</summary>
            Next,

            /// <summary>The cursor is in what was read past, which is no place to write a name or a value.</summary>
            Inside,
        }

        public Spot? Run()
        {
            _code = null;
            _closers = string.Empty;
            while (_i < _at)
            {
                switch (_s[_i])
                {
                    case '@':
                        if (AtSign() == Scan.Inside) return null;
                        break;

                    case '<':
                    {
                        if (At(_i, "<!--"))
                        {
                            var end = EndOf("-->", _i + 4);
                            if (Passed(end)) return null;
                            _i = end;
                            break;
                        }
                        if (At(_i, "</"))
                        {
                            // Nothing is written in a closing tag. What it closes is taken off the stack.
                            var close = _s.IndexOf('>', _i + 2);
                            var end = close < 0 ? _n : close;
                            if (Passed(end)) return null;
                            _i = end + 1;
                            for (var k = _frames.Count - 1; k >= 0; k--)
                            {
                                if (!_frames[k].Element) continue;
                                _frames.RemoveRange(k, _frames.Count - k);
                                break;
                            }
                            break;
                        }
                        if (!ArzLex.IsIdentStart(Peek(1)))
                        {
                            // A "<" just typed: its name comes next, whatever else is after it on the line.
                            if (_at == _i + 1) return Name(_i + 1);
                            _i++;
                            break;
                        }
                        var (scan, spot, opened) = Tag(out var templateContent);
                        if (spot != null) return spot;
                        if (scan == Scan.Inside) return null;
                        if (opened != null) _frames.Add(new Frame(true, opened, false, false, templateContent));
                        break;
                    }

                    case '}' when _frames.Count > 0 && !_frames[^1].Element:
                        _frames.RemoveAt(_frames.Count - 1);
                        _i++;
                        break;

                    default:
                        if (Words() == Scan.Inside) return null;
                        break;
                }
            }
            return null;
        }

        // --- where the cursor is in C# ---

        /// <summary>
        /// Where the cursor is in the C# the user writes: in the value of an attribute (which is a name from a list
        /// or an expression), or where <see cref="Run"/> found nothing of the markup's and <see cref="Inside"/> said C#.
        /// Null everywhere else.
        /// </summary>
        internal CodePlace? Place(Spot? spot)
        {
            if (spot != null)
            {
                if (spot.Kind != SpotKind.AttributeValue) return null;
                // The value ends where the cursor is; the tag is closed after it, and what is open around the tag.
                return new CodePlace(CodeKind.Value, Brackets(_s, spot.Start, _at) + (spot.Quoted ? "\"" : string.Empty) + "/>" + Closed());
            }
            if (_code == null) return null;
            return new CodePlace(_code.Value, _closers + Closed());
        }

        /// <summary>
        /// The brackets the C# from <paramref name="from"/> up to <paramref name="to"/> leaves open, each with what
        /// closes it, the innermost first: of "@(a + b", "new Row {", a body that is being written. Strings and comments
        /// are passed over as the C# reads them.
        /// </summary>
        private static string Brackets(string s, int from, int to)
        {
            var open = new StringBuilder();
            string? inner = null;
            for (var i = from; i < to; i++)
            {
                switch (s[i])
                {
                    case '(' or '{' or '[':
                        open.Append(s[i]);
                        break;
                    case ')' or '}' or ']' when open.Length > 0:
                        open.Length--;
                        break;
                    // A comment ends at the end of its line, or at the end of what is read.
                    case '/' when i + 1 < to && s[i + 1] == '/':
                        i = s.IndexOf('\n', i) is var line && line >= 0 ? line : to;
                        break;
                    case '/' when i + 1 < to && s[i + 1] == '*':
                        i = s.IndexOf("*/", i + 2, StringComparison.Ordinal) is var comment && comment >= 0 ? comment + 1 : to;
                        break;
                    default:
                        if (InterpolationHoleAt(s, i, to, out var hole))
                        {
                            // The cursor is in a hole of an interpolated string (the "$" of $"…{…}…"): the hole
                            // and the string are still open, then whatever the C# around the string left open.
                            inner = Brackets(s, hole, to) + "}\"";
                            i = to;
                            break;
                        }
                        if (CsLex.SkipLiteral(s, i) is var after && after > i) i = after - 1;
                        break;
                }
            }
            var closed = new StringBuilder(open.Length);
            for (var i = open.Length - 1; i >= 0; i--) closed.Append(open[i] == '(' ? ')' : open[i] == '{' ? '}' : ']');
            return (inner ?? string.Empty) + closed;
        }

        /// <summary>
        /// Whether the cursor <paramref name="to"/> is in a hole of the interpolated string that starts at
        /// <paramref name="start"/> (<c>$"…"</c>, <c>$@"…"</c> or <c>@$"…"</c>), and where the hole's C# begins.
        /// False for the text of the string, for a brace written twice (<c>{{</c>), and for raw strings.
        /// </summary>
        private static bool InterpolationHoleAt(string s, int start, int to, out int hole)
        {
            hole = -1;
            if (start >= s.Length || (s[start] != '$' && s[start] != '@')) return false;
            var i = start;
            var verbatim = false;
            var interpolated = false;
            while (i < s.Length && (s[i] == '$' || s[i] == '@'))
            {
                if (s[i] == '$') interpolated = true;
                else verbatim = true;
                i++;
            }
            if (!interpolated || i >= s.Length || s[i] != '"') return false;
            var quotes = 0;
            while (i + quotes < s.Length && s[i + quotes] == '"') quotes++;
            if (quotes >= 3) return false;
            i++;
            for (; i < to; i++)
            {
                var c = s[i];
                if (c == '\\' && !verbatim)
                {
                    i++;
                    continue;
                }
                if (c == '"')
                {
                    if (verbatim && i + 1 < s.Length && s[i + 1] == '"')
                    {
                        i++;
                        continue;
                    }
                    return false;
                }
                if (c == '{')
                {
                    if (i + 1 < s.Length && s[i + 1] == '{')
                    {
                        i++;
                        continue;
                    }
                    var end = CsLex.SkipBalanced(s, i, '{', '}');
                    if (end < 0 || to < end)
                    {
                        hole = i + 1;
                        return true;
                    }
                    i = end - 1;
                }
                else if (c == '}' && !verbatim && i + 1 < s.Length && s[i + 1] == '}')
                {
                    i++;
                }
            }
            return false;
        }

        /// <summary>What closes the elements and the blocks that are open at the cursor, from the inside out.</summary>
        private string Closed()
        {
            var text = new StringBuilder();
            for (var i = _frames.Count - 1; i >= 0; i--) text.Append(_frames[i].Element ? "</" + _frames[i].Name + ">" : "}");
            return text.ToString();
        }

        // --- what is open around the cursor ---

        private bool InNothing => _frames.Count == 0;

        private bool DirectlyInForeach => _frames.Count > 0 && _frames[^1] is { Element: false, Foreach: true };

        /// <summary>An items control whose content is a row template written with <c>@template="item"</c>: what is directly inside it is the root of a row.</summary>
        private bool DirectlyInTemplate => _frames.Count > 0 && _frames[^1] is { Element: true, Template: true };

        private bool InStyleBlock => _frames.Any(frame => !frame.Element && frame.Name == "style");

        private string? DirectlyIn => _frames.Count > 0 && _frames[^1].Element ? _frames[^1].Name : null;

        // --- reading ---

        /// <summary>The cursor is in what was read, from where the reading was up to where it ended.</summary>
        private bool Passed(int end) => _at <= end;

        private char Peek(int k) => _i + k < _n ? _s[_i + k] : '\0';

        private static bool At(string s, int i, string text)
            => i + text.Length <= s.Length && string.CompareOrdinal(s, i, text, 0, text.Length) == 0;

        private bool At(int i, string text) => At(_s, i, text);

        /// <summary>A word, whole: not the beginning of a longer one.</summary>
        private static bool KeywordAt(string s, string word, int index)
            => At(s, index, word) && (index + word.Length >= s.Length || !ArzLex.IsIdentPart(s[index + word.Length]));

        private bool AtKeyword(string word) => _s[_i] == '@' && KeywordAt(_s, word, _i + 1);

        /// <summary>A word in text, told from a longer one the way the parser tells it: after a space, or after one of <c>; { }</c>.</summary>
        private bool AtWord(string word)
        {
            if (!KeywordAt(_s, word, _i)) return false;
            if (_i == 0) return true;
            var before = _s[_i - 1];
            return char.IsWhiteSpace(before) || before == ';' || before == '{' || before == '}';
        }

        private static int Blank(string s, int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            return i;
        }

        private static int Until(string s, int i, Func<char, bool> part)
        {
            while (i < s.Length && part(s[i])) i++;
            return i;
        }

        /// <summary>The end of a comment that begins at <paramref name="from"/> (after what opens it), or the end of the file.</summary>
        private int EndOf(string closing, int from)
        {
            var found = _s.IndexOf(closing, from, StringComparison.Ordinal);
            return found < 0 ? _n : found + closing.Length;
        }

        /// <summary>The name of an attribute ends at a space, at "=", at "&gt;", at "/&gt;"; so does a tag's.</summary>
        private static bool NamePart(char c) => !char.IsWhiteSpace(c) && c != '=' && c != '>';

        private bool NameEnds(int i) => _s[i] == '>' || At(i, "/>");

        /// <summary>What a value begins with, once its "=" is behind: a word, a number, a color, quotes, or C#.</summary>
        private static bool BeginsValue(char c) => ArzLex.IsIdentPart(c) || c == '#' || c == '"' || c == '\'' || c == '@';

        // --- "@": blocks, expressions, and the directives at the top of a file ---

        private Scan AtSign()
        {
            if (Peek(1) == '@')
            {
                if (Passed(_i + 2)) return Scan.Inside;
                _i += 2;
                return Scan.Next;
            }
            if (AtKeyword("if")) return Block("if", false, false);
            if (AtKeyword("foreach")) return Block("foreach", true, false);
            if (AtKeyword("switch")) return Block("switch", false, true);
            if (AtKeyword("else")) return Else(_i + 1);
            if (InNothing && (AtKeyword("code") || AtKeyword("using") || AtKeyword("namespace") || AtKeyword("accessibility") || AtKeyword("inherits") || AtKeyword("implements") || AtKeyword("typeparam"))) return Directive();
            if (InNothing && AtKeyword("style") && PeekBlockBehind(6)) return Style();
            if (ArzLex.IsTransitionAt(_s, _i))
            {
                var end = ArzLex.ScanAtExpression(_s, _i);
                // "@(a + b" with the cursor in it is not closed yet: what it leaves open is closed.
                if (end < 0 || _at < end) return Inside(CodeKind.Text, _s[_i + 1] == '(' ? Brackets(_s, _i + 2, _at) + ")" : string.Empty);
                // Right behind the expression is where its last word is being completed.
                if (Passed(end)) return Inside(CodeKind.Text, string.Empty);
                _i = end;
                return Scan.Next;
            }
            // An "@" with the cursor right behind it: where an expression begins.
            if (_at == _i + 1) return Inside(CodeKind.Text, string.Empty);
            _i++;
            return Scan.Next;
        }

        /// <summary>The cursor is in what was read past; in C#, when <paramref name="code"/> says which.</summary>
        private Scan Inside(CodeKind? code, string closers)
        {
            _code = code;
            _closers = closers;
            return Scan.Inside;
        }

        /// <summary>
        /// "@if (…) {", "@foreach (…) {", "@switch (…) {": the condition is C#, and is not looked into.
        /// </summary>
        private Scan Block(string word, bool foreachBlock, bool switchBlock)
        {
            var j = Blank(_s, _i + 1 + word.Length);
            // Behind the "(" and before its ")": the condition, which a ")" and an empty body close.
            if (j < _n && _s[j] == '(' && _at > j)
            {
                var end = CsLex.SkipBalanced(_s, j, '(', ')');
                if (end < 0 || _at < end) return Inside(CodeKind.Condition, Brackets(_s, j + 1, _at) + ") {}");
                j = Blank(_s, end);
            }
            if (Passed(j)) return Scan.Inside;
            if (j >= _n || _s[j] != '{')
            {
                _i = j;
                return Scan.Next;
            }
            _i = j + 1;
            _frames.Add(new Frame(false, word, foreachBlock, switchBlock));
            return Scan.Next;
        }

        /// <summary>
        /// "@else {" or "else {", with or without an "if (…)" in between. <paramref name="word"/> is where "else" begins.
        /// </summary>
        private Scan Else(int word)
        {
            var j = Blank(_s, word + 4);
            if (KeywordAt(_s, "if", j))
            {
                j = Blank(_s, j + 2);
                if (j < _n && _s[j] == '(' && _at > j)
                {
                    var end = CsLex.SkipBalanced(_s, j, '(', ')');
                    if (end < 0 || _at < end) return Inside(CodeKind.Condition, Brackets(_s, j + 1, _at) + ") {}");
                    j = Blank(_s, end);
                }
            }
            if (Passed(j)) return Scan.Inside;
            if (j >= _n || _s[j] != '{')
            {
                _i = j;
                return Scan.Next;
            }
            _i = j + 1;
            _frames.Add(new Frame(false, "else", false, false));
            return Scan.Next;
        }

        /// <summary>
        /// "@style {": the rules of the file, read as markup is, with the block kept among what is open around the
        /// cursor, for that only a rule can be written in it. ("@style" with no block behind it is an expression.)
        /// </summary>
        private Scan Style()
        {
            var j = Blank(_s, _i + 6);
            if (!InStyleBlock) _styleAt = _i;
            _i = j + 1;
            _frames.Add(new Frame(false, "style", false, false));
            return Scan.Next;
        }

        /// <summary>Whether, behind a word of <paramref name="length"/> characters at the cursor, spaces and then "{" come.</summary>
        private bool PeekBlockBehind(int length)
        {
            var j = Blank(_s, _i + 1 + length);
            return j < _n && _s[j] == '{';
        }

        private Scan Directive()
        {
            var code = KeywordAt(_s, "code", _i + 1);
            var j = Blank(_s, Until(_s, _i + 1, ArzLex.IsIdentPart));
            if (code)
            {
                if (j < _n && _s[j] == '{')
                {
                    var end = CsLex.SkipBalanced(_s, j, '{', '}');
                    // Not closed yet, or the cursor is before its "}": what is written there, down to what it leaves
                    // open (a body that is being written), is closed, and the block with it.
                    if (end < 0 || _at < end) return Inside(CodeKind.Code, Brackets(_s, j + 1, _at) + "}");
                    if (Passed(end)) return Scan.Inside;
                    _i = end;
                    return Scan.Next;
                }
            }
            else
            {
                while (j < _n && _s[j] != ';' && _s[j] != '\n') j++;
                var end = j;
                if (j < _n && _s[j] == ';') j++;
                // The cursor is in what a @using or a @namespace names, or what a @inherits or a @implements names, or right
                // where it begins — up to its ";" or its line break, and not behind it: a namespace, or a type.
                if (!AtKeyword("accessibility") && _at <= end) return Inside(CodeKind.Using, string.Empty);
            }
            if (Passed(j)) return Scan.Inside;
            _i = j;
            return Scan.Next;
        }

        // --- text: the words that go on with a block, or that belong to a switch ---

        private Scan Words()
        {
            // "else" without "@": the parser takes it as the next branch of the @if before it.
            if (AtWord("else")) return Else(_i);

            if (_frames.Count > 0 && _frames[^1] is { Element: false, Switch: true })
            {
                if (AtWord("case"))
                {
                    var end = CaseEnd(_i + 4);
                    // Between "case" and its ":": what the case is on, an expression. The ":" ends it, and a "break" the branch —
                    // and where the ":" is not typed yet the cursor is at the end of the file, which is where it goes.
                    if (_at > _i + 4 && (_at < end || end >= _n)) return Inside(CodeKind.Condition, ":break;");
                    if (Passed(end)) return Scan.Inside;
                    _i = end;
                    return Scan.Next;
                }
                var word = AtWord("default") ? "default" : AtWord("break") ? "break" : null;
                if (word != null)
                {
                    var j = Blank(_s, _i + word.Length);
                    if (j < _n && (_s[j] == ':' || _s[j] == ';')) j++;
                    if (Passed(j)) return Scan.Inside;
                    _i = j;
                    return Scan.Next;
                }
            }
            _i++;
            return Scan.Next;
        }

        /// <summary>Where a "case …:" that begins after its word ends: at its ":", or at the end of the file.</summary>
        private int CaseEnd(int from)
        {
            var depth = 0;
            for (var j = from; j < _n; j++)
            {
                var c = _s[j];
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth--;
                else if (CsLex.SkipLiteral(_s, j) is var end && end > j) j = end - 1;
                else if (c == ':' && depth == 0) return j + 1;
            }
            return _n;
        }

        // --- tags ---

        /// <summary>
        /// A start tag from its "&lt;": its name and every attribute are read as the parser reads them, with the
        /// cursor looked for in each. One that is not finished is read to the end of the file.
        /// </summary>
        /// <returns>The spot when the cursor is in the tag; otherwise whether the tag is still open, with its name when it is.</returns>
        private (Scan Scan, Spot? Spot, string? Opened) Tag(out bool templateContent)
        {
            templateContent = false;
            var nameStart = _i + 1;
            var j = Until(_s, nameStart, ArzLex.IsIdentPart);
            if (_at <= j) return (Scan.Next, Name(nameStart), null);

            var name = _s.Substring(nameStart, j - nameStart);
            var written = new List<string>();
            while (true)
            {
                _i = j;
                var gap = j;
                j = Blank(_s, j);
                // In the spaces after the name or after an attribute: that is where the next one is written. Right
                // against what is written already there are none, and right in front of what is written already
                // is no place.
                if (_at > gap && _at <= j)
                {
                    if (j < _n && (ArzLex.IsIdentStart(_s[j]) || _s[j] == '@')) return (Scan.Inside, null, null);
                    return (Scan.Next, Attribute(name, _at, written, false), null);
                }
                if (j >= _n)
                {
                    _i = j;
                    return (Scan.Next, null, null);
                }
                // A "<" here is another tag's: this one was never closed, and is left open.
                if (_s[j] == '<') return (Scan.Next, null, name);
                if (NameEnds(j))
                {
                    var selfClosing = _s[j] == '/';
                    // Between the "/" and the ">" of "/>" nothing is written.
                    if (selfClosing && _at == j + 1) return (Scan.Inside, null, null);
                    _i = j + (selfClosing ? 2 : 1);
                    return (Scan.Next, null, selfClosing ? null : name);
                }

                // Right against a value that is closed, against its quote: nothing is written there.
                if (_at <= j) return (Scan.Inside, null, null);

                var attributeStart = j;
                while (j < _n && NamePart(_s[j]) && !NameEnds(j)) j++;
                if (_at <= j)
                {
                    var after = Blank(_s, j);
                    return (Scan.Next, Attribute(name, attributeStart, written, after < _n && _s[after] == '='), null);
                }
                var attribute = _s.Substring(attributeStart, j - attributeStart);
                written.Add(attribute);

                j = Blank(_s, j);
                if (_at <= j)
                {
                    // In the spaces behind the name: between a name and its "=" nothing is written, nor in front of
                    // the attribute after it. Behind one that has no value (a flag), they are where the next one is.
                    if (j < _n && (_s[j] == '=' || ArzLex.IsIdentStart(_s[j]) || _s[j] == '@')) return (Scan.Inside, null, null);
                    return (Scan.Next, Attribute(name, _at, written, false), null);
                }
                if (_s[j] != '=') continue;
                if (attribute == "@template") templateContent = true;
                j = Blank(_s, j + 1);
                // After the "=": a value, whose quotes are not typed yet. When the value is begun already, right
                // where the cursor is, it is not written over.
                if (_at <= j)
                {
                    if (j < _n && BeginsValue(_s[j])) return (Scan.Inside, null, null);
                    return (Scan.Next, Value(name, attribute, _at, false), null);
                }

                var quote = _s[j];
                if (quote == '"' || quote == '\'')
                {
                    var end = ValueEnd(j + 1, quote);
                    if (_at <= end) return (Scan.Next, Value(name, attribute, j + 1, true), null);
                    j = end + 1;
                    continue;
                }
                var valueStart = j;
                while (j < _n && NamePart(_s[j]) && !NameEnds(j)) j++;
                if (_at <= j) return (Scan.Next, Value(name, attribute, valueStart, false), null);
            }
        }

        /// <summary>Where a value quoted with <paramref name="quote"/> begins at <paramref name="start"/> ends: at the closing quote, or at the end of the file.</summary>
        private int ValueEnd(int start, char quote)
        {
            var j = start;
            while (j < _n)
            {
                if (_s[j] == quote) return j;
                if (_s[j] == '@')
                {
                    if (At(j, "@@"))
                    {
                        j += 2;
                        continue;
                    }
                    if (ArzLex.IsTransitionAt(_s, j))
                    {
                        // An expression may hold the quote itself: it is read as the C# it is.
                        var end = ArzLex.ScanAtExpression(_s, j);
                        if (end < 0) return _n;
                        j = end;
                        continue;
                    }
                }
                j++;
            }
            return _n;
        }

        /// <summary>
        /// Whether the start tag whose name ends at <paramref name="nameEnd"/> has its "&gt;" (or "/&gt;") already,
        /// reading on from there: false at the end of the file, and where the tag cannot be read to its end.
        /// </summary>
        private bool Closes(int nameEnd)
        {
            var j = nameEnd;
            while (true)
            {
                j = Blank(_s, j);
                if (j >= _n) return false;
                // A "<" here is another tag's: the one asked about was never closed.
                if (_s[j] == '<') return false;
                if (NameEnds(j)) return true;
                if (_s[j] == '=') return false;
                while (j < _n && NamePart(_s[j]) && !NameEnds(j)) j++;
                j = Blank(_s, j);
                if (j >= _n || _s[j] != '=') continue;
                j = Blank(_s, j + 1);
                if (j >= _n) return false;
                var quote = _s[j];
                if (quote == '"' || quote == '\'')
                {
                    var end = ValueEnd(j + 1, quote);
                    if (end >= _n) return false;
                    j = end + 1;
                }
                else
                {
                    while (j < _n && NamePart(_s[j]) && !NameEnds(j)) j++;
                }
            }
        }

        // --- what is offered where ---

        /// <summary>
        /// Where the markup of the file begins, read from the start the way the parser reads it: past the spaces,
        /// the comments and the directives at the top, to whatever comes next.
        /// </summary>
        private int PreambleEnd()
        {
            var j = 0;
            while (j < _n)
            {
                j = Blank(_s, j);
                if (j >= _n) break;
                if (At(j, "@*"))
                {
                    j = EndOf("*@", j + 2);
                    continue;
                }
                if (At(j, "<!--"))
                {
                    j = EndOf("-->", j + 4);
                    continue;
                }
                if (_s[j] == '@')
                {
                    var word = j + 1;
                    var end = Until(_s, word, ArzLex.IsIdentPart);
                    if (KeywordAt(_s, "code", word) || KeywordAt(_s, "style", word))
                    {
                        j = Blank(_s, end);
                        if (j < _n && _s[j] == '{')
                        {
                            var close = CsLex.SkipBalanced(_s, j, '{', '}');
                            j = close < 0 ? _n : close;
                        }
                        continue;
                    }
                    if (KeywordAt(_s, "using", word) || KeywordAt(_s, "namespace", word) || KeywordAt(_s, "accessibility", word)
                        || KeywordAt(_s, "inherits", word) || KeywordAt(_s, "implements", word) || KeywordAt(_s, "typeparam", word))
                    {
                        j = end;
                        while (j < _n && _s[j] != ';' && _s[j] != '\n') j++;
                        if (j < _n && _s[j] == ';') j++;
                        continue;
                    }
                }
                break;
            }
            return j;
        }

        /// <summary>
        /// The preamble of the file, as far as the cursor allows it to be read: inside a <c>@style</c> block it ends
        /// where the block begins, for a block cut open there does not read as a whole one.
        /// </summary>
        private int Markup => InStyleBlock ? _styleAt : _preamble < 0 ? _preamble = PreambleEnd() : _preamble;

        private Spot Name(int start)
        {
            var end = Until(_s, _at, ArzLex.IsIdentPart);
            return new Spot
            {
                Kind = SpotKind.TagName,
                Tag = _s.Substring(start, end - start),
                Start = start,
                End = end,
                Prefix = _s.Substring(start, _at - start),
                TagClosed = Closes(end),
                Written = Array.Empty<string>(),
                RowRoot = DirectlyInForeach || DirectlyInTemplate,
                Parent = DirectlyIn,
                PreambleEnd = Markup,
                InStyle = InStyleBlock,
            };
        }

        private Spot Attribute(string tag, int start, List<string> written, bool valueFollows) => new()
        {
            Kind = SpotKind.AttributeName,
            Tag = tag,
            Start = start,
            End = Until(_s, _at, c => NamePart(c) && c != '/'),
            Prefix = _s.Substring(start, _at - start),
            ValueFollows = valueFollows,
            Written = written,
            RowRoot = DirectlyInForeach || DirectlyInTemplate,
            Parent = DirectlyIn,
            PreambleEnd = Markup,
            InStyle = InStyleBlock,
        };

        private Spot Value(string tag, string attribute, int start, bool quoted)
        {
            var prefix = _s.Substring(start, _at - start);
            // The rest of the word being written goes with it, a color's "#RRGGBB" included. Anything else in it,
            // an expression for one, is not a word that is being written: only what the cursor is after.
            var end = Until(prefix, 0, Part) == prefix.Length ? Until(_s, _at, Part) : _at;
            return new Spot
            {
                Kind = SpotKind.AttributeValue,
                Tag = tag,
                Attribute = attribute,
                Start = start,
                End = end,
                Prefix = prefix,
                Quoted = quoted,
                Written = Array.Empty<string>(),
                // What the value can be may depend on it: a slot is a property of the component the element lies in.
                Parent = DirectlyIn,
                PreambleEnd = Markup,
                InStyle = InStyleBlock,
            };
        }

        private static bool Part(char c) => ArzLex.IsIdentPart(c) || c == '#';
    }
}
