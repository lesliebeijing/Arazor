using System;
using System.Collections.Generic;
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
}

/// <summary>
/// Reads a file from its start up to the cursor the way the parser reads a finished one, without stopping at what
/// is unfinished: comments, C#, the conditions of blocks and attribute values are passed over, and the elements
/// and blocks that are open there are kept, for what they allow to be written inside them.
/// </summary>
internal static class Spotter
{
    public static Spot? Find(string text, int offset)
    {
        if (text.Length == 0) return null;
        return new Reading(text, Math.Clamp(offset, 0, text.Length)).Run();
    }

    private sealed class Reading
    {
        private readonly string _s;
        private readonly int _n;
        private readonly int _at;
        private int _i;
        private readonly List<Frame> _frames = new();
        private int _preamble = -1;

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
        private readonly record struct Frame(bool Element, string Name, bool Foreach, bool Switch);

        private enum Scan
        {
            /// <summary>Read past it. Go on.</summary>
            Next,

            /// <summary>The cursor is in what was read past, which is no place to write a name or a value.</summary>
            Inside,
        }

        public Spot? Run()
        {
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
                        var (scan, spot, opened) = Tag();
                        if (spot != null) return spot;
                        if (scan == Scan.Inside) return null;
                        if (opened != null) _frames.Add(new Frame(true, opened, false, false));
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

        // --- what is open around the cursor ---

        private bool InNothing => _frames.Count == 0;

        private bool DirectlyInForeach => _frames.Count > 0 && _frames[^1] is { Element: false, Foreach: true };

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
            if (InNothing && (AtKeyword("code") || AtKeyword("using") || AtKeyword("namespace") || AtKeyword("accessibility"))) return Directive();
            if (ArzLex.IsTransitionAt(_s, _i))
            {
                var end = ArzLex.ScanAtExpression(_s, _i);
                if (end < 0 || Passed(end)) return Scan.Inside;
                _i = end;
                return Scan.Next;
            }
            _i++;
            return Scan.Next;
        }

        /// <summary>
        /// "@if (…) {", "@foreach (…) {", "@switch (…) {": the condition is C#, and is not looked into.
        /// </summary>
        private Scan Block(string word, bool foreachBlock, bool switchBlock)
        {
            var j = Blank(_s, _i + 1 + word.Length);
            if (j < _n && _s[j] == '(')
            {
                var end = CsLex.SkipBalanced(_s, j, '(', ')');
                if (end < 0 || Passed(end)) return Scan.Inside;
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
                if (j < _n && _s[j] == '(')
                {
                    var end = CsLex.SkipBalanced(_s, j, '(', ')');
                    if (end < 0 || Passed(end)) return Scan.Inside;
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

        private Scan Directive()
        {
            var code = KeywordAt(_s, "code", _i + 1);
            var j = Blank(_s, Until(_s, _i + 1, ArzLex.IsIdentPart));
            if (code)
            {
                if (j < _n && _s[j] == '{')
                {
                    var end = CsLex.SkipBalanced(_s, j, '{', '}');
                    if (end < 0 || Passed(end)) return Scan.Inside;
                    _i = end;
                    return Scan.Next;
                }
            }
            else
            {
                while (j < _n && _s[j] != ';' && _s[j] != '\n') j++;
                if (j < _n && _s[j] == ';') j++;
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
        private (Scan Scan, Spot? Spot, string? Opened) Tag()
        {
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
                    if (KeywordAt(_s, "code", word))
                    {
                        j = Blank(_s, end);
                        if (j < _n && _s[j] == '{')
                        {
                            var close = CsLex.SkipBalanced(_s, j, '{', '}');
                            j = close < 0 ? _n : close;
                        }
                        continue;
                    }
                    if (KeywordAt(_s, "using", word) || KeywordAt(_s, "namespace", word) || KeywordAt(_s, "accessibility", word))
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

        private int Markup => _preamble < 0 ? _preamble = PreambleEnd() : _preamble;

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
                RowRoot = DirectlyInForeach,
                Parent = DirectlyIn,
                PreambleEnd = Markup,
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
            RowRoot = DirectlyInForeach,
            Parent = DirectlyIn,
            PreambleEnd = Markup,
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
            };
        }

        private static bool Part(char c) => ArzLex.IsIdentPart(c) || c == '#';
    }
}
