using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Arazor.Generator;

internal readonly struct ArzPart
{
    public readonly bool IsExpr;
    public readonly string Text;
    public readonly int Offset;

    /// <summary>Of an expression part: where its text starts in the file, character for character. -1 of the others.</summary>
    public readonly int CodeOffset;

    public ArzPart(bool isExpr, string text, int offset, int codeOffset = -1)
    {
        IsExpr = isExpr;
        Text = text;
        Offset = offset;
        CodeOffset = codeOffset;
    }
}

/// <summary>Recursive-descent parser for .arazor files (Razor syntax, C# code flavour).</summary>
internal sealed class ArzParser
{
    private static readonly HashSet<string> BlazorOnlyDirectives = new HashSet<string>(StringComparer.Ordinal)
    {
        "page", "inject", "layout", "rendermode", "attribute",
        "functions", "section", "model", "preservewhitespace", "addTagHelper", "removeTagHelper",
    };

    private readonly string _s;
    private readonly int _n;
    private int _i;

    /// <summary>True while the rules of a <c>@style</c> block are being read: <c>@child</c> and <c>@template</c> are flags there.</summary>
    private bool _inStyle;
    private readonly List<ArzDiagnostic> _diagnostics = new List<ArzDiagnostic>();
    private readonly ArzDocument _document = new ArzDocument();
    private readonly List<ArzNode> _nodes = new List<ArzNode>();
    private int _codeStart = -1;
    private int _codeEnd = -1;
    private bool _endSaid;

    private ArzParser(string source)
    {
        _s = source;
        _n = source.Length;
    }

    /// <summary>
    /// Reads a file. What does not read is said with ARZ0001 and the build fails on it; what was read all the same is
    /// kept — an editor asks about a file at every keystroke, also while a bracket, a block or a tag in it is not closed
    /// yet, and the rest of the file is not the less readable for it.
    /// </summary>
    public static (ArzDocument Document, List<ArzDiagnostic> Diagnostics) Parse(string source, string path)
    {
        var parser = new ArzParser(source);
        try
        {
            return (parser.ParseDocument(), parser._diagnostics);
        }
        catch (ArzParseException ex)
        {
            // Of a file that ends in something not closed the end is said already; what is found behind it (a block that
            // does not begin where the file ends) is only a consequence of that.
            if (!parser._endSaid) parser._diagnostics.Add(new ArzDiagnostic("ARZ0001", ex.Message, ex.Offset));
            return (parser.Finish(readSoFar: true), parser._diagnostics);
        }
    }

    private void Say(string message, int offset) => _diagnostics.Add(new ArzDiagnostic("ARZ0001", message, offset));

    /// <summary>
    /// That the file ends in something that is not closed. Said once, of the innermost thing it ends in: every block
    /// and element around that one is open only because the file ends where it does.
    /// </summary>
    private void SayEnd(string message, int offset)
    {
        if (_endSaid) return;
        _endSaid = true;
        Say(message, offset);
    }

    /// <summary>Where the line the cursor is on ends.</summary>
    private int LineEnd()
    {
        var end = _i;
        while (end < _n && _s[end] != '\n') end++;
        return end;
    }

    // --- low-level helpers ---

    private char Cur => _i < _n ? _s[_i] : '\0';

    private char Peek(int k) => _i + k < _n ? _s[_i + k] : '\0';

    private bool At(string text) => _i + text.Length <= _n && string.CompareOrdinal(_s, _i, text, 0, text.Length) == 0;

    private bool MatchKeywordAt(string word, int index)
    {
        if (index < 0 || index + word.Length > _n) return false;
        if (string.CompareOrdinal(_s, index, word, 0, word.Length) != 0) return false;
        var after = index + word.Length;
        return after >= _n || !ArzLex.IsIdentPart(_s[after]);
    }

    private bool AtKeyword(string word) => Cur == '@' && MatchKeywordAt(word, _i + 1);

    private bool AtWord(string word)
    {
        if (!MatchKeywordAt(word, _i)) return false;
        if (_i == 0) return true;
        var before = _s[_i - 1];
        return char.IsWhiteSpace(before) || before == ';' || before == '{' || before == '>';
    }

    private void SkipWs()
    {
        while (_i < _n && char.IsWhiteSpace(_s[_i])) _i++;
    }

    private void SkipWsAndComments()
    {
        while (true)
        {
            SkipWs();
            if (At("@*")) { SkipRazorComment(); continue; }
            if (At("<!--")) { SkipHtmlComment(); continue; }
            break;
        }
    }

    private ArzParseException Fail(string message, int? offset = null) => new ArzParseException(message, offset ?? _i);

    // --- document ---

    private ArzDocument ParseDocument()
    {
        var document = _document;

        while (_i < _n)
        {
            if (At("@*")) { SkipRazorComment(); continue; }
            if (At("<!--")) { SkipHtmlComment(); continue; }

            if (AtKeyword("using") || AtKeyword("namespace") || AtKeyword("accessibility") || AtKeyword("inherits") || AtKeyword("implements") || AtKeyword("typeparam"))
            {
                var start = _i;
                var keyword = AtKeyword("using") ? "using" : AtKeyword("namespace") ? "namespace" : AtKeyword("accessibility") ? "accessibility"
                    : AtKeyword("inherits") ? "inherits" : AtKeyword("implements") ? "implements" : "typeparam";
                var (text, at) = ReadDirectiveText(keyword is "inherits" or "implements" or "typeparam");
                switch (keyword)
                {
                    case "accessibility":
                        if (text != "public" && text != "internal")
                            _diagnostics.Add(new ArzDiagnostic("ARZ0002", "@accessibility 只能是 public 或 internal", _i));
                        else document.Accessibility = text;
                        break;
                    case "using":
                    case "namespace":
                        if (string.IsNullOrWhiteSpace(text)) _diagnostics.Add(new ArzDiagnostic("ARZ0001", "@using / @namespace 后面缺少内容", _i));
                        else if (keyword == "using") document.Usings.Add(text);
                        else document.Namespace = text;
                        break;
                    case "inherits":
                        // Nothing behind the keyword yet, as while it is typed: said of by ReadDirectiveText, and named is nothing.
                        if (text.Length == 0) break;
                        if (document.Inherits != null)
                            _diagnostics.Add(new ArzDiagnostic("ARZ0002", "一个 .arazor 文件只能有一个 @inherits", start));
                        else document.Inherits = (text, at);
                        break;
                    case "typeparam":
                        // "@typeparam TItem", "@typeparam TKey, TValue": the type parameters of the class, each by where it is written.
                        // After the names may come a where clause for any of them: "@typeparam T where T : class, new()".
                        if (text.Length == 0) break;
                        var firstWhere = System.Text.RegularExpressions.Regex.Match(text, @"\bwhere\b");
                        var names = firstWhere.Success ? text.Substring(0, firstWhere.Index) : text;
                        var named = 0;
                        foreach (var part in names.Split(','))
                        {
                            var lead = part.Length - part.TrimStart().Length;
                            var name = part.Trim();
                            if (name.Length == 0)
                                _diagnostics.Add(new ArzDiagnostic("ARZ0002", "@typeparam 里有一个空的名字（两个逗号之间，或者末尾多了一个逗号）", at + named + lead));
                            else if (!IsIdentifier(name))
                                _diagnostics.Add(new ArzDiagnostic("ARZ0002", "@typeparam 后面是类型参数的名字（一个标识符，如 TItem），不是 '" + name + "'", at + named + lead));
                            else if (document.TypeParameters.Any(parameter => parameter.Name == name))
                                _diagnostics.Add(new ArzDiagnostic("ARZ0002", "类型参数 '" + name + "' 写了两遍", at + named + lead));
                            else document.TypeParameters.Add((name, at + named + lead));
                            named += part.Length + 1;
                        }
                        if (firstWhere.Success)
                        {
                            var clauses = System.Text.RegularExpressions.Regex.Matches(text.Substring(firstWhere.Index),
                                @"\bwhere\s+([A-Za-z_]\w*)\s*:\s*(.*?)(?=\s+where\s+[A-Za-z_]\w*\s*:|$)");
                            var covered = 0;
                            foreach (System.Text.RegularExpressions.Match clause in clauses)
                            {
                                covered = Math.Max(covered, clause.Index + clause.Length);
                                var name = clause.Groups[1].Value;
                                var body = clause.Groups[2].Value.Trim();
                                var offset = at + firstWhere.Index + clause.Index;
                                if (!document.TypeParameters.Any(parameter => parameter.Name == name))
                                    _diagnostics.Add(new ArzDiagnostic("ARZ0002", "约束的 '" + name + "' 不是 @typeparam 里的类型参数", offset));
                                else if (document.TypeConstraints.Any(constraint => constraint.Name == name))
                                    _diagnostics.Add(new ArzDiagnostic("ARZ0002", "类型参数 '" + name + "' 的约束写了两遍", offset));
                                else if (body.Length == 0)
                                    _diagnostics.Add(new ArzDiagnostic("ARZ0002", "@typeparam 的约束要写成 where " + name + " : class 或 where " + name + " : new() 这样", offset));
                                else document.TypeConstraints.Add((name, "where " + name + " : " + body, offset));
                            }
                            var tail = text.Substring(firstWhere.Index + covered);
                            if (covered == 0 || tail.Trim().Length > 0)
                                _diagnostics.Add(new ArzDiagnostic("ARZ0002", "@typeparam 的约束要写成 where T : class 或 where T : new() 这样", at + firstWhere.Index + covered));
                        }
                        break;
                    default:
                        // "@implements IFoo, IBar": one interface each, by where each is written. An empty one between commas is said of.
                        if (text.Length == 0) break;
                        var piece = 0;
                        foreach (var part in text.Split(','))
                        {
                            var lead = part.Length - part.TrimStart().Length;
                            if (part.Trim().Length == 0)
                                _diagnostics.Add(new ArzDiagnostic("ARZ0002", "@implements 里有一个空的名字（两个逗号之间，或末尾多了一个逗号）", at + piece + lead));
                            else document.Implements.Add((part.Trim(), at + piece + lead));
                            piece += part.Length + 1;
                        }
                        break;
                }
                continue;
            }

            if (AtKeyword("code"))
            {
                if (_codeStart >= 0)
                {
                    _diagnostics.Add(new ArzDiagnostic("ARZ0002", "一个 .arazor 文件只能有一个 @code 块", _i));
                    SkipCodeBlock();
                    continue;
                }
                var span = ReadCodeBlock();
                _codeStart = span.start;
                _codeEnd = span.end;
                continue;
            }

            // "@theme" with a block behind it is the file's design variables; as anything else it is an expression, of a state named so.
            if (AtKeyword("theme") && BracedBlockFollows(5))
            {
                if (document.Theme != null)
                {
                    // Read all the same, for what it says of itself, and kept out of the file: the first block is the one.
                    _diagnostics.Add(new ArzDiagnostic("ARZ0002", "一个 .arazor 文件只能有一个 @theme 块", _i));
                    ReadThemeBlock();
                    continue;
                }
                document.Theme = ReadThemeBlock();
                continue;
            }

            // "@style" with a block behind it is the file's rules; as anything else it is an expression, of a state named so.
            if (AtKeyword("style") && BracedBlockFollows(6))
            {
                if (document.StyleOffset >= 0)
                {
                    _diagnostics.Add(new ArzDiagnostic("ARZ0002", "一个 .arazor 文件只能有一个 @style 块", _i));
                    SkipBracedBlock(6);
                    continue;
                }
                document.StyleOffset = _i;
                document.Styles = ReadStyleBlock();
                document.StyleEnd = _i;
                continue;
            }

            if (Cur == '@' && _i + 1 < _n && ArzLex.IsIdentStart(_s[_i + 1]))
            {
                foreach (var directive in BlazorOnlyDirectives)
                {
                    if (MatchKeywordAt(directive, _i + 1))
                        throw Fail(directive == "functions"
                            ? "Blazor 指令 @functions 在 Arazor 中不支持：方法、字段写在 @code 块里"
                            : "Blazor 指令 @" + directive + " 在 Arazor 中不支持（这里没有 RenderTree / 依赖注入容器）", _i);
                }
            }

            var node = ParseNode(false, null);
            if (node != null) _nodes.Add(node);
            else if (_i < _n && Cur == '@' && MatchKeywordAt("else", _i + 1))
                throw Fail("@else 没有匹配的 @if", _i);
            else if (_i < _n && Cur == '<' && At("</"))
                throw Fail("出现多余的闭合标签", _i);
        }

        return Finish(readSoFar: false);
    }

    /// <summary>
    /// The document made of what was read. Of a file the reading of which stopped at an error (<paramref name="readSoFar"/>),
    /// the top of it is not judged: that it is not one element yet is then what the error is about.
    /// </summary>
    private ArzDocument Finish(bool readSoFar)
    {
        var document = _document;
        if (_codeStart >= 0)
        {
            document.Code = _s.Substring(_codeStart, _codeEnd - _codeStart);
            document.CodeOffset = _codeStart;
        }

        var normalized = Normalize(_nodes);
        var elements = normalized.OfType<ArzElement>().ToList();
        if ((document.StyleOffset >= 0 || document.Theme != null) && normalized.Count == 0)
        {
            // No markup, and rules or design variables: a style sheet, not a component that lacks its root.
            document.IsStyleSheet = true;
            if (_codeStart >= 0)
                _diagnostics.Add(new ArzDiagnostic("ARZ0012", "样式表文件（只有 @style / @theme、没有标记的 .arazor）不能有 @code：要算的值写在使用它的组件里，或用 @(...) 引用别处的静态成员", _codeStart));
        }
        else if (normalized.Count == 0 && _codeStart >= 0)
        {
            // No markup, and code: a store, not a component that lacks its root.
            document.IsStore = true;
        }
        else if (!readSoFar && (normalized.Count != 1 || elements.Count != 1))
        {
            var offset = normalized.Count > 0 ? normalized[0].Offset : 0;
            // What is at the top is put in one element, as the message says: from the first of it to the last, indented one level.
            ArzFix[] wrap = Array.Empty<ArzFix>();
            if (normalized.Count > 1 && WrapEnd(normalized, _n, _codeStart, document) is { } end)
            {
                var newline = _s.Contains("\r\n") ? "\r\n" : "\n";
                var inside = string.Join(newline, _s.Substring(offset, end - offset).Split('\n').Select(line => line.TrimEnd('\r').Length == 0 ? string.Empty : "    " + line.TrimEnd('\r')));
                wrap = new[] { new ArzFix("用一个 StackPanel 包起来", new ArzEdit(offset, end - offset, "<StackPanel>" + newline + inside + newline + "</StackPanel>")) };
            }
            _diagnostics.Add(new ArzDiagnostic("ARZ0003", "模板根节点必须是单个元素（把内容放进一个 StackPanel / Grid / Border 里）；没有标记、只有 @style 或 @theme 的文件是样式表", offset, fixes: wrap));
        }
        if (document.Theme != null && !document.IsStyleSheet)
        {
            // Variables are the application's: a view reads them, it does not define them for itself.
            _diagnostics.Add(new ArzDiagnostic("ARZ0015", "@theme 只能写在样式表文件里（只有 @style / @theme、没有标记的 .arazor 文件）；要按状态换样子，在标记里换类名，或用 @(...) 设置属性", document.Theme.Offset));
        }
        document.Root = elements.Count > 0 ? elements[0] : null;
        return document;
    }

    /// <summary>
    /// Where the top-level markup of the file ends: at the block that follows it (<c>@style</c>, <c>@theme</c>,
    /// <c>@code</c>: those stay outside) or at the end of the file, past the whitespace after the last of it.
    /// </summary>
    private int WrapEnd(List<ArzNode> top, int end, int codeStart, ArzDocument document)
    {
        var last = top[top.Count - 1].Offset;
        var limit = end;
        foreach (var block in new[] { document.StyleOffset, document.Theme?.Offset ?? -1, CodeKeyword(codeStart) })
            if (block > last && block < limit) limit = block;
        var stop = limit;
        while (stop > last && char.IsWhiteSpace(_s[stop - 1])) stop--;
        return stop;
    }

    /// <summary>Where the "<c>@code</c>" of the block whose content starts at <paramref name="contentStart"/> is written, or -1.</summary>
    private int CodeKeyword(int contentStart)
    {
        if (contentStart < 0) return -1;
        var at = contentStart;
        while (at > 0 && (_s[at - 1] == '{' || char.IsWhiteSpace(_s[at - 1]))) at--;
        return at - 1 - "code".Length;
    }

    /// <summary>
    /// What a directive names, from behind its keyword to its ";" or the end of its line, and where that starts in the
    /// file (the first character that is not blank). Of a directive that names its thing on its own line only
    /// (<paramref name="sameLine"/>: <c>@inherits</c>, <c>@implements</c>), the line's end behind the keyword is a name
    /// that is missing, not the next line's first element taken for one.
    /// </summary>
    /// <summary>A C# identifier: what a type parameter is named by.</summary>
    private static bool IsIdentifier(string name)
        => name.Length > 0 && ArzLex.IsIdentStart(name[0]) && name.Skip(1).All(ArzLex.IsIdentPart);

    private (string Text, int At) ReadDirectiveText(bool sameLine = false)
    {
        var start = _i;
        _i++; // '@'
        while (_i < _n && ArzLex.IsIdentPart(_s[_i])) _i++; // using / namespace / accessibility / inherits / implements
        var keyword = _s.Substring(start + 1, _i - start - 1);
        if (sameLine)
        {
            while (_i < _n && (_s[_i] == ' ' || _s[_i] == '\t' || _s[_i] == '\r')) _i++;
            // Nothing behind the keyword on its line, as while it is typed: said of as @using's is, and the file goes on from
            // the next line — the directive names nothing.
            if (_i >= _n || _s[_i] == '\n' || _s[_i] == ';')
            {
                Say("@" + keyword + " 后面缺少内容", start);
                // The line ends where it does, as a line with a name does: behind its ";" or its line break.
                if (_i < _n && _s[_i] == ';') _i++;
                SkipWs();
                return ("", _i);
            }
        }
        else SkipWs();
        var textStart = _i;
        // The directive ends at its ";" or at the end of its line: a comment written after it on the line is not of it.
        while (_i < _n && _s[_i] != ';' && _s[_i] != '\n' && !At("@*") && !At("//")) _i++;
        var text = _s.Substring(textStart, _i - textStart).Trim();
        if (_i < _n && _s[_i] == ';') _i++;
        // A C# comment ends with the line. A Razor one is left where it is: the loop skips it.
        SkipWs();
        if (At("//")) while (_i < _n && _s[_i] != '\n') _i++;
        if (text.Length == 0) throw Fail("指令后面缺少内容", start);
        return (text, textStart);
    }

    private (int start, int end) ReadCodeBlock()
    {
        var start = _i;
        _i += 5;
        SkipWs();
        if (Cur != '{') throw Fail("@code 后面必须是 '{'", start);
        var contentStart = _i + 1;
        var end = CsLex.SkipBalanced(_s, _i, '{', '}');
        if (end < 0)
        {
            // Not closed yet, as while it is typed: what is in it to the end of the file is its code all the same.
            SayEnd("@code 块没有闭合的 '}'", start);
            _i = _n;
            return (contentStart, _n);
        }
        _i = end;
        return (contentStart, end - 1);
    }

    private void SkipCodeBlock() => SkipBracedBlock(5);

    /// <summary>Over a block that is passed over: from behind its keyword to behind its "}", or to the end of the file.</summary>
    private void SkipBracedBlock(int keywordLength)
    {
        _i += keywordLength;
        SkipWs();
        if (Cur == '{')
        {
            var end = CsLex.SkipBalanced(_s, _i, '{', '}');
            _i = end < 0 ? _n : end;
        }
    }

    /// <summary>Whether, behind a keyword of <paramref name="length"/> characters at the cursor, whitespace and then "{" comes: the keyword opens a block.</summary>
    private bool BracedBlockFollows(int length)
    {
        var j = _i + 1 + length;
        while (j < _n && char.IsWhiteSpace(_s[j])) j++;
        return j < _n && _s[j] == '{';
    }

    /// <summary>
    /// "@style { … }": what is between the braces, read as markup — a rule is an element — up to the closing "}",
    /// which is stepped over. What is in a rule that is no part of a rule is parsed all the same, and said so by
    /// the emitter.
    /// </summary>
    private List<ArzNode> ReadStyleBlock()
    {
        var start = _i;
        _i += 6;
        SkipWs();
        if (Cur != '{') throw Fail("@style 后面必须是 '{'", start);
        var brace = _i;
        _i++;
        var outer = _inStyle;
        _inStyle = true;
        List<ArzNode> rules;
        try
        {
            rules = ParseChildren(() => Cur == '}');
        }
        catch (ArzParseException ex)
        {
            // A rule that does not read is said of where it is, and the block is passed over: what else the file says —
            // its view, or that it is a style sheet — is kept.
            _diagnostics.Add(new ArzDiagnostic("ARZ0001", ex.Message, ex.Offset));
            var close = CsLex.SkipBalanced(_s, brace, '{', '}');
            _i = close < 0 ? _n : close + 1;
            return new List<ArzNode>();
        }
        finally
        {
            _inStyle = outer;
        }
        if (Cur != '}')
        {
            // The file ends in the block, as while it is typed: the rules read so far are kept.
            if (_i < _n) throw Fail("@style 块没有闭合的 '}'", start);
            SayEnd("@style 块没有闭合的 '}'", start);
            return rules;
        }
        _i++;
        return rules;
    }

    /// <summary>
    /// "@theme { … }": a design variable on each line, "Name: value" (a ";" behind it is allowed), and a nested
    /// "@dark { … }" for what they are while the dark theme is shown. A line that does not read is said of where it is
    /// and stepped over: the rest of the block is read all the same.
    /// </summary>
    private ArzThemeBlock ReadThemeBlock()
    {
        var start = _i;
        var block = new ArzThemeBlock { Offset = start };
        _i += 6;
        SkipWs();
        if (Cur != '{') throw Fail("@theme 后面必须是 '{'", start);
        _i++;
        while (_i < _n && Cur != '}')
        {
            SkipWsAndComments();
            if (Cur == '\0' || Cur == '}') break;
            if (Cur == '@')
            {
                if (!MatchKeywordAt("dark", _i + 1)) throw Fail("@theme 里只能写变量（Name: value）和 @dark { … }", _i);
                var darkAt = _i;
                _i += 5;
                SkipWs();
                if (Cur != '{') throw Fail("@dark 后面必须是 '{'", darkAt);
                _i++;
                while (_i < _n && Cur != '}')
                {
                    SkipWsAndComments();
                    if (Cur == '\0' || Cur == '}') break;
                    if (ReadThemeLine() is { } dark)
                    {
                        dark.Dark = true;
                        block.Variables.Add(dark);
                    }
                }
                if (Cur != '}')
                {
                    if (_i < _n) throw Fail("@dark 块没有闭合的 '}'", darkAt);
                    SayEnd("@dark 块没有闭合的 '}'", darkAt);
                    break;
                }
                _i++;
                continue;
            }
            if (ReadThemeLine() is { } light) block.Variables.Add(light);
        }
        if (Cur != '}')
        {
            if (_i < _n) throw Fail("@theme 块没有闭合的 '}'", start);
            SayEnd("@theme 块没有闭合的 '}'", start);
            return block;
        }
        _i++;
        return block;
    }

    /// <summary>One line of a <c>@theme</c> block: the name, ":", and the value up to the end of the line. Null where the line does not read, which is said.</summary>
    private ArzThemeVariable? ReadThemeLine()
    {
        var start = _i;
        if (IdentifierAt(_i) is not { } name)
        {
            _diagnostics.Add(new ArzDiagnostic("ARZ0001", "@theme 的变量要写成一行一个的 Name: value", start));
            SkipRestOfLine();
            return null;
        }
        _i += name.Length;
        SkipWs();
        if (Cur != ':')
        {
            _diagnostics.Add(new ArzDiagnostic("ARZ0001", "变量 '" + name + "' 后面缺少 ':'（@theme 里一行写一个 Name: value）", start));
            SkipRestOfLine();
            return null;
        }
        _i++;
        var valueStart = _i;
        // The value ends with its line, or at its ";". A comment behind it on the line is not of it.
        while (_i < _n && _s[_i] != '\n' && _s[_i] != ';' && !At("@*") && !At("//")) _i++;
        if (_i < _n && _s[_i] == ';') _i++;
        var value = _s.Substring(valueStart, valueStart < _i && _s[_i - 1] == ';' ? _i - 1 - valueStart : _i - valueStart).Trim();
        if (value.Length == 0)
        {
            _diagnostics.Add(new ArzDiagnostic("ARZ0001", "变量 '" + name + "' 没有值", start));
            SkipRestOfLine();
            return null;
        }
        return new ArzThemeVariable { Name = name, Value = value, Offset = start };
    }

    /// <summary>Over what is left of the line the cursor is on (a comment included): to behind its newline.</summary>
    private void SkipRestOfLine()
    {
        while (_i < _n && _s[_i] != '\n') _i++;
        if (_i < _n) _i++;
    }

    private void SkipRazorComment()
    {
        var start = _i;
        _i += 2;
        while (_i < _n && !At("*@")) _i++;
        if (_i >= _n) throw Fail("Razor 注释 @* ... *@ 没有闭合", start);
        _i += 2;
    }

    private void SkipHtmlComment()
    {
        var start = _i;
        _i += 4;
        while (_i < _n && !At("-->")) _i++;
        if (_i >= _n) throw Fail("HTML 注释没有闭合", start);
        _i += 3;
    }

    // --- nodes ---

    private List<ArzNode> ParseChildren(Func<bool> stop)
    {
        var nodes = new List<ArzNode>();
        while (_i < _n)
        {
            if (At("@*")) { SkipRazorComment(); continue; }
            if (At("<!--")) { SkipHtmlComment(); continue; }
            if (At("</")) break;
            if (stop()) break;
            if (AtKeyword("else")) break;

            if (AtKeyword("code") || AtKeyword("style") || AtKeyword("using") || AtKeyword("namespace") || AtKeyword("accessibility"))
                throw Fail("@code / @style / @using / @namespace / @accessibility 只能出现在文件顶层", _i);
            if (AtKeyword("theme") && BracedBlockFollows(5)) throw Fail("@theme 只能出现在文件顶层", _i);

            var node = ParseNode(true, stop);
            if (node == null)
            {
                if (stop()) break;
                throw Fail("无法解析的内容", _i);
            }
            nodes.Add(node);
        }
        return Normalize(nodes);
    }

    private ArzNode? ParseNode(bool inBlock, Func<bool>? stop)
    {
        var c = Cur;

        if (c == '@')
        {
            var next = Peek(1);
            if (next == '@')
            {
                var escape = _i;
                _i += 2;
                return new ArzText { Value = "@", Offset = escape };
            }
            if (AtKeyword("if")) return ParseIf();
            if (AtKeyword("foreach")) return ParseForeach();
            if (AtKeyword("switch")) return ParseSwitch();
            if (AtKeyword("for"))
                throw Fail("@for (经典 for 循环) 暂不支持，请使用 @foreach（例如 @foreach (var i in Enumerable.Range(0, n))）", _i);
            if (ArzLex.IsTransitionAt(_s, _i))
            {
                // A statement of C# where markup goes is said at its "@", with where it does go, and stepped over.
                if (IdentifierAt(_i + 1) is { } word && StatementsInMarkup.TryGetValue(word, out var statement)) return StepOver(word, statement);
                var start = _i;
                var end = ArzLex.ScanAtExpression(_s, _i);
                if (end < 0)
                {
                    // Not closed yet, as while it is typed: the rest of the line is taken for it, and the file reads on.
                    end = LineEnd();
                    Say("表达式没有闭合", start);
                    var (open, openOffset) = next == '('
                        ? Trimmed(_s.Substring(start + 2, end - start - 2), start + 2)
                        : (_s.Substring(start + 1, end - start - 1), start + 1);
                    if (open.Length == 0) throw Fail("@() 中是空表达式", start);
                    _i = end;
                    return new ArzExpression { Code = open, Offset = start, CodeOffset = openOffset };
                }
                // @( … ) is trimmed; @expression is taken as far as it reads, nothing is cut off it.
                var (code, codeOffset) = next == '('
                    ? Trimmed(_s.Substring(start + 2, end - start - 3), start + 2)
                    : (_s.Substring(start + 1, end - start - 1), start + 1);
                if (code.Length == 0) throw Fail("@() 中是空表达式", start);
                _i = end;
                return new ArzExpression { Code = code, Offset = start, CodeOffset = codeOffset };
            }
        }

        if (c == '<')
        {
            var next = Peek(1);
            if (ArzLex.IsIdentStart(next)) return ParseElement();
            if (next == '/') return null;
        }

        return ParseText(stop);
    }

    private ArzNode? ParseText(Func<bool>? stop)
    {
        var start = _i;
        var builder = new StringBuilder();
        while (_i < _n)
        {
            if (stop != null && stop()) break;
            var c = Cur;
            if (c == '<')
            {
                var next = Peek(1);
                if (ArzLex.IsIdentStart(next) || next == '/' || next == '!') break;
            }
            if (c == '@')
            {
                if (At("@@"))
                {
                    builder.Append('@');
                    _i += 2;
                    continue;
                }
                // A block of statements, as Razor writes one. It is not text either: said of where it is, and stepped over.
                if (Peek(1) == '{')
                {
                    var at = _i;
                    var close = CsLex.SkipBalanced(_s, _i + 1, '{', '}');
                    _i = close < 0 ? _n : close;
                    _diagnostics.Add(new ArzDiagnostic("ARZ0001", "@{ … } 代码块不能写在标记里：语句写进 @code { }，标记里只写表达式；要在标记里显示 “@{” 写 @@{", at));
                    continue;
                }
                if (At("@*") || AtKeyword("else") || AtKeyword("case") || AtKeyword("default") || AtKeyword("break") || ArzLex.IsTransitionAt(_s, _i)) break;
            }
            builder.Append(c);
            _i++;
        }
        if (_i == start) return null;
        // What a rule of @style is allowed to hold is said by the emitter (ARZ0010), a comment of C# included.
        if (!_inStyle) SayCSharpComments(start, _i);
        return new ArzText { Value = ArzLex.DecodeEntities(builder.ToString()), Offset = start };
    }

    /// <summary>
    /// Says of each comment of C# in a run of text (<paramref name="end"/> exclusive): "//" or "/*" where a line of the
    /// file begins, or where a line goes on after a tag or an expression with nothing but blanks between. Markup has no
    /// comments of that kind — they are shown as they stand — so it is one meant for the reader of the code. Text that
    /// begins with "//" right behind a tag ("&lt;TextBlock&gt;// 是内容&lt;/TextBlock&gt;") is content, and is left alone.
    /// </summary>
    private void SayCSharpComments(int start, int end)
    {
        var lineStart = start;
        for (var i = start; i <= end; i++)
        {
            if (i != end && _s[i] != '\n') continue;
            var first = lineStart;
            while (first < i && char.IsWhiteSpace(_s[first])) first++;
            if (first + 1 < i && _s[first] == '/' && (_s[first + 1] == '/' || _s[first + 1] == '*'))
            {
                var beginsLine = lineStart != start || BlanksOnlyBefore(start);
                if (beginsLine || first > lineStart)
                {
                    var close = _s[first + 1] == '*' ? _s.IndexOf("*/", first + 2, StringComparison.Ordinal) : -1;
                    var block = close >= 0 && close < end;
                    var length = (block ? close + 2 : i) - first;
                    // What it says stays, as Razor's comment says it: "@* … *@". (A "*/" that is not there makes it a line one.)
                    var said = _s.Substring(first + 2, Math.Max(0, length - 2 - (block ? 2 : 0))).Trim();
                    _diagnostics.Add(new ArzDiagnostic("ARZ0014", "标记里的 // 或 /* 注释会原样显示成文字：注释写 @* … *@（要在标记里显示以 // 开头的文字，把斜杠写成 &#47;）", first, isWarning: true, length: length,
                        said.Contains("*@") ? Array.Empty<ArzFix>() : new[] { new ArzFix("改成 Razor 注释 @* … *@", new ArzEdit(first, length, "@*" + (said.Length > 0 ? " " + said + " " : "") + "*@")) }));
                }
            }
            lineStart = i + 1;
        }
    }

    /// <summary>Whether nothing but whitespace stands between the start of its line and <paramref name="at"/>.</summary>
    private bool BlanksOnlyBefore(int at)
    {
        for (var i = at - 1; i >= 0; i--)
        {
            if (_s[i] == '\n') return true;
            if (!char.IsWhiteSpace(_s[i])) return false;
        }
        return true;
    }

    /// <summary>The identifier that starts at <paramref name="index"/> in the file, or null where none does.</summary>
    private string? IdentifierAt(int index)
    {
        if (index >= _n || !ArzLex.IsIdentStart(_s[index])) return null;
        var end = index + 1;
        while (end < _n && ArzLex.IsIdentPart(_s[end])) end++;
        return _s.Substring(index, end - index);
    }

    /// <summary>
    /// What comes of a keyword written after "@", with where it does go; true of the ones that are read to the end of
    /// their line, false of the ones that open parentheses and a block of their own.
    /// </summary>
    private static readonly Dictionary<string, (string Where, bool Line)> StatementsInMarkup = new(StringComparer.Ordinal)
    {
        ["while"] = ("@while / @do 循环不能写在标记里：循环用 @foreach（例如 @foreach (var i in Enumerable.Range(0, n))），按条件显示用 @if", false),
        ["do"] = ("@while / @do 循环不能写在标记里：循环用 @foreach（例如 @foreach (var i in Enumerable.Range(0, n))），按条件显示用 @if", false),
        ["try"] = ("@try / catch / finally 不能写在标记里：可能出错的调用写进 @code 的方法（在那里 try / catch），把结果写进状态，标记用 @if 显示", false),
        ["lock"] = ("@lock 不能写在标记里：写在 @code 的方法里，标记里只写表达式", false),
        ["await"] = ("@await 不能写在标记里：异步加载写成 [Effect] async Task 方法（可以带 CancellationToken），结果写进状态，标记用 @if 显示加载中", true),
        ["return"] = ("标记里只能写表达式，return 写进 @code 的方法里", true),
        ["throw"] = ("标记里只能写表达式，throw 写进 @code 的方法里", true),
    };

    /// <summary>
    /// Steps over a statement of C# that stands in markup — to the end of its line, or over its parentheses and its
    /// block — and says of its "@" where it goes instead. Nothing is left in its place, so the rest of the file reads on.
    /// </summary>
    private ArzNode StepOver(string word, (string Where, bool Line) statement)
    {
        var at = _i;
        _i += 1 + word.Length;
        if (statement.Line)
        {
            while (_i < _n && _s[_i] != '\n') _i++;
        }
        else
        {
            SkipWs();
            if (Cur == '(') PassOver('(', ')');
            SkipWs();
            if (Cur == '{') PassOver('{', '}');
        }
        _diagnostics.Add(new ArzDiagnostic("ARZ0001", statement.Where, at));
        return new ArzText { Value = "", Offset = at };
    }

    /// <summary>Past the "<paramref name="open"/>" at the cursor and what it holds, to the end of the file where it is never closed.</summary>
    private void PassOver(char open, char close)
    {
        var end = CsLex.SkipBalanced(_s, _i, open, close);
        _i = end < 0 ? _n : end;
    }

    /// <summary>The text without the whitespace around it, and where what is left starts.</summary>
    private static (string Text, int Offset) Trimmed(string raw, int offset)
    {
        var text = raw.Trim();
        return (text, offset + (raw.Length - raw.TrimStart().Length));
    }

    /// <returns>What is between the parentheses, without the whitespace around it, and where it starts in the file.</returns>
    private (string Text, int Offset) ReadParenthesized()
    {
        SkipWs();
        if (Cur != '(') throw Fail("此处需要 '(条件)'");
        var end = CsLex.SkipBalanced(_s, _i, '(', ')');
        // Not closed yet, as while it is typed: what is in it to the end of the file is the condition all the same.
        if (end < 0)
        {
            SayEnd("括号没有闭合", _i);
            var (rest, restOffset) = Trimmed(_s.Substring(_i + 1), _i + 1);
            _i = _n;
            return (rest, restOffset);
        }
        var (text, offset) = Trimmed(_s.Substring(_i + 1, end - _i - 2), _i + 1);
        if (text.Length == 0) throw Fail("() 中是空表达式", _i);
        _i = end;
        return (text, offset);
    }

    private List<ArzNode> ReadBlock()
    {
        SkipWs();
        // The file ends behind a condition that is not closed: said there, and there is no block to begin.
        if (_i >= _n && _endSaid) return new List<ArzNode>();
        if (Cur != '{') throw Fail("此处需要 '{' 开始模板块");
        var start = _i;
        _i++;
        var children = ParseChildren(() => Cur == '}');
        if (Cur != '}')
        {
            // The file ends in the block, as while it is typed: what is in it so far is kept.
            if (_i < _n) throw Fail("模板块没有闭合的 '}'");
            SayEnd("模板块没有闭合的 '}'", start);
            return children;
        }
        _i++;
        return children;
    }

    // --- control flow ---

    private ArzIf ParseIf()
    {
        var start = _i;
        _i += 3;
        var (condition, conditionOffset) = ReadParenthesized();
        var branches = new List<ArzBranch>
        {
            new ArzBranch { Condition = condition, ConditionOffset = conditionOffset, Children = ReadBlock(), Offset = start },
        };

        while (true)
        {
            var save = _i;
            SkipWsAndComments();
            var keywordIndex = Cur == '@' ? _i + 1 : _i;
            if (!MatchKeywordAt("else", keywordIndex))
            {
                _i = save;
                break;
            }
            var branchStart = _i;
            _i = keywordIndex + 4;
            SkipWs();
            if (MatchKeywordAt("if", _i))
            {
                _i += 2;
                var (elseCondition, elseOffset) = ReadParenthesized();
                branches.Add(new ArzBranch { Condition = elseCondition, ConditionOffset = elseOffset, Children = ReadBlock(), Offset = branchStart });
                continue;
            }
            branches.Add(new ArzBranch { Condition = null, Children = ReadBlock(), Offset = branchStart });
            break;
        }

        return new ArzIf { Branches = branches, Offset = start };
    }

    private ArzForeach ParseForeach()
    {
        var start = _i;
        _i += 8;
        var (header, headerOffset) = ReadParenthesized();
        var split = SplitForeachHeader(header, start, headerOffset);
        var children = ReadBlock();

        string? key = null;
        var keyOffset = -1;
        foreach (var child in children)
        {
            if (child is not ArzElement element) continue;
            for (var i = 0; i < element.Attributes.Count; i++)
            {
                if (element.Attributes[i] is not ArzDirectiveAttribute { Kind: "key" } keyAttribute) continue;
                // The one written first is the key (a second is said of where it is written, with the attributes).
                key ??= keyAttribute.Value;
                if (keyOffset < 0) keyOffset = keyAttribute.ValueOffset;
                element.Attributes.RemoveAt(i);
                i--;
            }
        }

        return new ArzForeach
        {
            ItemName = split.item, ItemsCode = split.items, ItemsOffset = split.itemsOffset, KeyCode = key, KeyOffset = keyOffset, Children = children, Offset = start,
        };
    }

    private (string item, string items, int itemsOffset) SplitForeachHeader(string header, int offset, int headerOffset)
    {
        var depth = 0;
        var inIndex = -1;
        for (var i = 0; i < header.Length; i++)
        {
            var c = header[i];
            if (c == '(' || c == '[' || c == '{') depth++;
            else if (c == ')' || c == ']' || c == '}') depth--;
            else if (CsLex.SkipLiteral(header, i) is var end && end > i) { i = end - 1; }
            else if (depth == 0 && c == 'i' && i + 2 < header.Length && header[i + 1] == 'n'
                     && (i == 0 || char.IsWhiteSpace(header[i - 1]))
                     && !ArzLex.IsIdentPart(header[i + 2]))
            {
                inIndex = i;
                break;
            }
        }
        if (inIndex < 0)
            throw Fail($"@foreach 头部格式不对：'({header})'，应为 '@foreach (var item in items)'", offset);

        var declaration = header.Substring(0, inIndex).Trim();
        var (items, itemsOffset) = Trimmed(header.Substring(inIndex + 2), headerOffset + inIndex + 2);
        if (items.Length == 0) throw Fail("@foreach 的集合表达式为空", offset);

        var parts = declaration.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
        var itemName = parts.Length > 0 ? parts[parts.Length - 1] : string.Empty;
        if (itemName.Length == 0 || !ArzLex.IsIdentStart(itemName[0]))
            throw Fail($"@foreach 的循环变量必须是简单标识符：'({header})'", offset);
        return (itemName, items, itemsOffset);
    }

    private ArzIf ParseSwitch()
    {
        var start = _i;
        _i += 7;
        var (subject, subjectOffset) = ReadParenthesized();
        SkipWs();
        // The file ends behind a condition that is not closed: said there, and there is no block to begin.
        if (_i >= _n && _endSaid) return new ArzIf { Branches = new List<ArzBranch>(), Offset = start, Subject = subject, SubjectOffset = subjectOffset };
        if (Cur != '{') throw Fail("@switch (...) 后面需要 '{'", start);
        var brace = _i;
        _i++;

        var branches = new List<ArzBranch>();
        var tests = new List<ArzCase>();
        var isDefault = false;
        var branchOffset = _i;
        bool Stop() => AtWord("case") || AtWord("default") || AtWord("break") || Cur == '}';

        while (true)
        {
            SkipWsAndComments();
            // The file ends in the block, as while it is typed: what is in it so far is kept.
            if (_i >= _n)
            {
                SayEnd("@switch 块没有闭合的 '}'", brace);
                break;
            }
            if (Cur == '}')
            {
                _i++;
                break;
            }
            if (AtWord("break"))
            {
                _i += 5;
                SkipWs();
                if (Cur == ';') _i++;
                continue;
            }
            if (AtWord("case"))
            {
                _i += 4;
                tests.Add(ReadCaseTest());
                continue;
            }
            if (AtWord("default"))
            {
                _i += 7;
                SkipWs();
                if (Cur != ':') throw Fail("'default' 后面需要 ':'", _i);
                _i++;
                isDefault = true;
                continue;
            }

            var children = ParseChildren(Stop);
            var condition = isDefault
                ? null
                : string.Join(" || ", tests.Select(test => "(" + subject + ") == (" + test.Text + ")"));
            if (tests.Count == 0 && !isDefault)
                throw Fail("@switch 内必须是 'case 常量:' 或 'default:'", _i);
            branches.Add(new ArzBranch { Condition = condition, Children = children, Offset = branchOffset, Tests = tests });
            tests = [];
            isDefault = false;
            branchOffset = _i;
        }

        return new ArzIf { Branches = branches, Offset = start, Subject = subject, SubjectOffset = subjectOffset };
    }

    /// <returns>The constant a "case" is on, and where it starts in the file.</returns>
    private ArzCase ReadCaseTest()
    {
        SkipWs();
        var start = _i;
        var depth = 0;
        while (_i < _n)
        {
            var c = Cur;
            if (c == '(' || c == '[' || c == '{') depth++;
            else if (c == ')' || c == ']' || c == '}') depth--;
            else if (CsLex.SkipLiteral(_s, _i) is var end && end > _i) { _i = end; continue; }
            else if (c == ':' && depth == 0)
            {
                var (text, offset) = Trimmed(_s.Substring(start, _i - start), start);
                if (text.Length == 0) throw Fail("'case' 后面需要常量表达式", start);
                _i++;
                return new ArzCase(text, offset);
            }
            _i++;
        }
        throw Fail("'case' 表达式后面缺少 ':'", start);
    }

    // --- elements ---

    private ArzElement ParseElement()
    {
        var start = _i;
        _i++;
        var nameStart = _i;
        while (_i < _n && ArzLex.IsIdentPart(_s[_i])) _i++;
        var tag = _s.Substring(nameStart, _i - nameStart);
        if (tag.Length == 0) throw Fail("标签名为空", start);

        var selfClosing = ParseAttributes(tag, start, out var attributes);
        var children = new List<ArzNode>();
        var closeStart = -1;

        if (!selfClosing)
        {
            // The file ends in the attributes, as while the tag is typed: what was said of them there is enough.
            var inAttributes = _i >= _n;
            children = ParseChildren(() => At("</"));
            if (!At("</"))
            {
                // The file ends in the element, as while it is typed: the element and what is in it so far are kept.
                if (_i < _n) throw Fail($"标签 <{tag}> 没有闭合", start);
                if (!inAttributes) SayEnd($"标签 <{tag}> 没有闭合", start);
                return new ArzElement { Tag = tag, Attributes = attributes, Children = children, Offset = start, CloseOffset = closeStart };
            }
            _i += 2;
            closeStart = _i;
            while (_i < _n && ArzLex.IsIdentPart(_s[_i])) _i++;
            var closeTag = _s.Substring(closeStart, _i - closeStart);
            SkipWs();
            if (Cur != '>') throw Fail($"闭合标签 </{closeTag}> 后面缺少 '>'", closeStart);
            _i++;
            if (!string.Equals(closeTag, tag, StringComparison.Ordinal))
                _diagnostics.Add(new ArzDiagnostic("ARZ0003", $"闭合标签不匹配：期望 </{tag}>，实际是 </{closeTag}>", closeStart,
                    fixes: new ArzFix("改成 </" + tag + ">", new ArzEdit(closeStart, closeTag.Length, tag))));
        }

        return new ArzElement { Tag = tag, Attributes = attributes, Children = children, Offset = start, CloseOffset = closeStart };
    }

    private bool ParseAttributes(string tag, int elementStart, out List<ArzAttribute> attributes)
    {
        attributes = new List<ArzAttribute>();
        var written = new HashSet<string>(StringComparer.Ordinal);
        string? bindEvent = null;
        string? bindAfter = null;
        var bindAfterOffset = -1;
        string? bindFormat = null;
        var bindFormatOffset = -1;
        string? bindConverter = null;
        var bindConverterOffset = -1;
        var selfClosing = false;

        while (true)
        {
            var blanks = _i; // where the whitespace before the next attribute starts, with it
            SkipWs();
            if (_i >= _n)
            {
                // The file ends here, as while the tag is typed: the element is kept, with what was said of it.
                SayEnd($"<{tag}> 的属性区域没有结束（缺少 '>'）", elementStart);
                break;
            }
            if (At("/>"))
            {
                _i += 2;
                selfClosing = true;
                break;
            }
            if (Cur == '>')
            {
                _i++;
                break;
            }

            var attrStart = _i;
            var nameStart = _i;
            while (_i < _n && !char.IsWhiteSpace(Cur) && Cur != '=' && Cur != '>' && !(Cur == '/' && Peek(1) == '>')) _i++;
            var name = _s.Substring(nameStart, _i - nameStart);
            if (name.Length == 0) throw Fail("无法识别的属性", attrStart);
            // Written twice, the later one is the one that takes effect; that is nearly never what was meant. Of @key it is
            // the first: the loop is keyed by the one written first. Said once its value is read, with the whole of it.
            // @when is written once per condition (they are ANDed), so several are what was meant.
            var twice = name != "@when" && !written.Add(name);

            SkipWs();
            string? value = null;
            var valueOffset = -1;
            if (Cur == '=')
            {
                _i++;
                SkipWs();
                var quote = Cur;
                if (quote == '"' || quote == '\'')
                {
                    _i++;
                    valueOffset = _i;
                    value = ScanAttributeValue(quote, attrStart);
                }
                else
                {
                    var valueStart = _i;
                    while (_i < _n && !char.IsWhiteSpace(Cur) && Cur != '>' && !(Cur == '/' && Peek(1) == '>')) _i++;
                    value = _s.Substring(valueStart, _i - valueStart);
                    valueOffset = valueStart;
                }
            }

            if (twice)
                _diagnostics.Add(new ArzDiagnostic("ARZ0002", name == "@key" ? $"<{tag}> 上写了两个 @key，只有第一个生效" : $"<{tag}> 上写了两次 \"{name}\"，只有后写的生效", attrStart,
                    fixes: new ArzFix(name == "@key" ? "删掉第二个 @key" : "删掉第二次写的 " + name, new ArzEdit(blanks, _i - blanks, string.Empty))));

            if (name == "@bind:event")
            {
                bindEvent = value;
                continue;
            }

            if (name == "@bind:after")
            {
                bindAfter = value;
                bindAfterOffset = valueOffset;
                continue;
            }

            if (name == "@bind:format")
            {
                if (string.IsNullOrWhiteSpace(value))
                    _diagnostics.Add(new ArzDiagnostic("ARZ0002", "@bind:format 需要一个格式字符串，例如 @bind:format=\"N0\"", attrStart));
                else
                {
                    bindFormat = ArzLex.DecodeEntities(value!.Trim());
                    bindFormatOffset = valueOffset;
                }
                continue;
            }

            if (name == "@bind:converter")
            {
                if (string.IsNullOrWhiteSpace(value))
                    _diagnostics.Add(new ArzDiagnostic("ARZ0002", "@bind:converter 需要一个类型名：一个类，里面有静态的 Convert 和 ConvertBack", attrStart));
                else
                {
                    bindConverter = value;
                    bindConverterOffset = valueOffset;
                }
                continue;
            }

            // Anything else behind "@bind:" is not one of the four: said here, and the rest of the element reads on.
            if (name.StartsWith("@bind:", StringComparison.Ordinal))
            {
                _diagnostics.Add(new ArzDiagnostic("ARZ0002", $"没有 '{name}'：@bind: 后面是 event、after、format 或 converter", attrStart));
                continue;
            }

            var attribute = Classify(name, value, attrStart, valueOffset);
            if (attribute != null) attributes.Add(attribute);
        }

        var bound = attributes.OfType<ArzBindAttribute>().FirstOrDefault();
        if (bindEvent != null)
        {
            if (bound == null)
                _diagnostics.Add(new ArzDiagnostic("ARZ0002", "@bind:event 必须和 @bind-属性 写在同一个元素上", elementStart));
            else bound.EventOverride = bindEvent;
        }
        if (bindAfter != null)
        {
            if (bound == null)
                _diagnostics.Add(new ArzDiagnostic("ARZ0002", "@bind:after 必须和 @bind-属性 写在同一个元素上：它是绑定写回目标之后要运行的", elementStart));
            else
            {
                var (after, afterOffset) = CodeOf(bindAfter, bindAfterOffset);
                bound.After = after;
                bound.AfterOffset = afterOffset;
            }
        }
        if (bindFormat != null)
        {
            if (bound == null)
                _diagnostics.Add(new ArzDiagnostic("ARZ0002", "@bind:format 必须和 @bind-属性 写在同一个元素上：它是这个绑定的格式", elementStart));
            else
            {
                bound.Format = bindFormat;
                bound.FormatOffset = bindFormatOffset;
            }
        }
        if (bindConverter != null)
        {
            if (bound == null)
                _diagnostics.Add(new ArzDiagnostic("ARZ0002", "@bind:converter 必须和 @bind-属性 写在同一个元素上：它是这个绑定用的转换器", elementStart));
            else
            {
                var (converter, converterOffset) = CodeOf(bindConverter, bindConverterOffset);
                bound.Converter = converter;
                bound.ConverterOffset = converterOffset;
            }
        }

        return selfClosing;
    }

    private string ScanAttributeValue(char quote, int attrStart)
    {
        var start = _i;
        while (_i < _n)
        {
            if (Cur == quote)
            {
                var text = _s.Substring(start, _i - start);
                _i++;
                return text;
            }
            if (Cur == '@')
            {
                if (At("@@"))
                {
                    _i += 2;
                    continue;
                }
                if (ArzLex.IsTransitionAt(_s, _i))
                {
                    var end = ArzLex.ScanAtExpression(_s, _i);
                    if (end < 0)
                    {
                        // Not closed yet, as while it is typed: the expression is taken to the closing quote, and the rest of the
                        // file reads on (what the editor can say of the call being typed is said from there).
                        // Only where the value is closed after it: nothing behind a quote that never comes is readable.
                        var closing = _s.IndexOf(quote.ToString(), _i, StringComparison.Ordinal);
                        if (closing < 0) throw Fail("属性值里的表达式没有闭合", attrStart);
                        Say("属性值里的表达式没有闭合", attrStart);
                        _i = closing;
                        continue;
                    }
                    _i = end;
                    continue;
                }
            }
            _i++;
        }
        throw Fail("属性值缺少结束引号", attrStart);
    }

    /// <param name="valueOffset">Where the value starts in the file, for the C# in it to be found again (-1 without a value).</param>
    private ArzAttribute? Classify(string name, string? value, int offset, int valueOffset)
    {
        var required = value?.Trim() ?? string.Empty;

        if (name.StartsWith("@", StringComparison.Ordinal))
        {
            var body = name.Substring(1);

            if (body.StartsWith("on", StringComparison.Ordinal) && body.Length > 2)
            {
                if (required.Length == 0) throw Fail($"事件属性 {name} 需要一个处理程序表达式", offset);
                var eventName = body.Substring(2);
                var (handler, handlerOffset) = CodeOf(value, valueOffset);
                return new ArzEventAttribute
                {
                    Name = name,
                    Event = char.ToUpperInvariant(eventName[0]) + eventName.Substring(1),
                    Handler = handler,
                    HandlerOffset = handlerOffset,
                    Offset = offset,
                };
            }

            if (body == "bind")
            {
                var (target, targetOffset) = CodeOf(value, valueOffset);
                return new ArzBindAttribute { Name = name, Property = null, Target = target, TargetOffset = targetOffset, Offset = offset };
            }

            if (body.StartsWith("bind-", StringComparison.Ordinal))
            {
                var property = body.Substring(5);
                if (property.Length == 0 || !ArzLex.IsIdentStart(property[0]))
                {
                    _diagnostics.Add(new ArzDiagnostic("ARZ0002", $"@bind- 后面需要属性名，例如 @bind-Text=\"Draft\"", offset));
                    return null;
                }
                var (target, targetOffset) = CodeOf(value, valueOffset);
                return new ArzBindAttribute { Name = name, Property = property, Target = target, TargetOffset = targetOffset, Offset = offset };
            }

            if (body == "autofocus")
            {
                // A flag, like the HTML attribute of that name: it has no value.
                if (value != null)
                {
                    _diagnostics.Add(new ArzDiagnostic("ARZ0002", "@autofocus 不带值，直接写在要获得焦点的控件上", offset));
                    return null;
                }
                return new ArzDirectiveAttribute { Name = name, Kind = body, Offset = offset };
            }

            // Flags of a rule in a @style block: what is selected is the child, or the inside of the template, of what the rule around selects.
            if (_inStyle && (body == "child" || (body == "template" && value == null)))
            {
                if (value != null)
                {
                    _diagnostics.Add(new ArzDiagnostic("ARZ0002", name + " 不带值，直接写在嵌套的规则上", offset));
                    return null;
                }
                return new ArzDirectiveAttribute { Name = name, Kind = body, Offset = offset };
            }

            if (_inStyle && body == "when")
            {
                // A rule narrowed by a property's value: "@when=\"IsEnabled=false\"". The value is markup's text, not C#:
                // the emitter reads the property and its value as it reads a rule's setter.
                var condition = value?.Trim() ?? string.Empty;
                if (condition.Length == 0)
                {
                    _diagnostics.Add(new ArzDiagnostic("ARZ0002", "@when 需要一个值，写成 属性=值，例如 @when=\"IsEnabled=true\"", offset));
                    return null;
                }
                return new ArzDirectiveAttribute { Name = name, Kind = "when", Value = condition, ValueOffset = valueOffset, Offset = offset };
            }

            if (body == "key" || body == "ref" || body == "slot" || body == "content" || body == "template")
            {
                if (required.Length == 0) throw Fail($"指令属性 {name} 需要一个值", offset);
                var (code, codeOffset) = CodeOf(value, valueOffset);
                return new ArzDirectiveAttribute { Name = name, Kind = body, Value = code, ValueOffset = codeOffset, Offset = offset };
            }

            throw Fail(body == "child"
                ? "@child 只能写在 @style 块的规则上，不带值"
                : $"未知的指令属性 '{name}'（支持：@on事件, @bind-属性, @key, @ref, @slot, @content, @template, @autofocus；@style 规则里还有 @child、@template、@when）", offset);
        }

        if (value == null)
            return new ArzLiteralAttribute { Name = name, Value = "true", Offset = offset };

        var parts = SplitValue(value, valueOffset);
        var expressionCount = 0;
        foreach (var part in parts) if (part.IsExpr) expressionCount++;
        if (expressionCount == 0)
        {
            var text = new StringBuilder();
            foreach (var part in parts) text.Append(part.Text);
            return new ArzLiteralAttribute { Name = name, Value = text.ToString(), Offset = offset, ValueOffset = parts.Count == 1 ? parts[0].Offset : -1 };
        }
        if (parts.Count == 1)
            return new ArzBoundAttribute { Name = name, Code = parts[0].Text, Parts = parts, Offset = offset };
        return new ArzBoundAttribute { Name = name, Code = ArzCode.Concat(parts), Parts = parts, Offset = offset };
    }

    /// <summary>The C# of an attribute value, without the <c>@</c> that makes it code, and where it starts in the file.</summary>
    private static (string Code, int Offset) CodeOf(string? value, int valueOffset)
    {
        if (value == null) return (string.Empty, -1);
        var (text, at) = Trimmed(value, valueOffset);
        if (text.StartsWith("@(", StringComparison.Ordinal) && text.EndsWith(")", StringComparison.Ordinal))
            return Trimmed(text.Substring(2, text.Length - 3), at + 2);
        if (text.StartsWith("@", StringComparison.Ordinal)) return Trimmed(text.Substring(1), at + 1);
        return (text, at);
    }

    /// <param name="baseOffset">Where <paramref name="raw"/> starts in the file: the expression parts are its text from there on.</param>
    private static List<ArzPart> SplitValue(string raw, int baseOffset)
    {
        var parts = new List<ArzPart>();
        var builder = new StringBuilder();
        var builderStart = 0;

        void Flush(int end)
        {
            if (builder.Length == 0) return;
            parts.Add(new ArzPart(false, ArzLex.DecodeEntities(builder.ToString()), baseOffset + builderStart));
            builder.Clear();
        }

        var i = 0;
        while (i < raw.Length)
        {
            var c = raw[i];
            if (c == '@')
            {
                if (i + 1 < raw.Length && raw[i + 1] == '@')
                {
                    builder.Append('@');
                    i += 2;
                    continue;
                }
                if (ArzLex.IsTransitionAt(raw, i))
                {
                    var end = ArzLex.ScanAtExpression(raw, i);
                    // Not closed in the value, as while it is typed (said of the attribute): the rest of the value is the expression.
                    if (end < 0) end = raw.Length;
                    if (end > i)
                    {
                        Flush(i);
                        var (code, codeOffset) = raw[i + 1] == '('
                            ? Trimmed(raw.Substring(i + 2, end - i - 3), baseOffset + i + 2)
                            : (raw.Substring(i + 1, end - i - 1), baseOffset + i + 1);
                        parts.Add(new ArzPart(true, code, baseOffset + i, codeOffset));
                        i = end;
                        builderStart = i;
                        continue;
                    }
                }
            }
            if (builder.Length == 0) builderStart = i;
            builder.Append(c);
            i++;
        }
        Flush(raw.Length);
        return parts;
    }

    // --- whitespace ---

    private static bool IsStructural(ArzNode node) => node is ArzElement || node is ArzIf || node is ArzForeach;

    private static List<ArzNode> Normalize(List<ArzNode> nodes)
    {
        // Merge runs of text (e.g. "@@" escapes, or text split around skipped comments) before whitespace handling.
        var merged = new List<ArzNode>();
        foreach (var node in nodes)
        {
            if (node is ArzText text && merged.Count > 0 && merged[merged.Count - 1] is ArzText previousText) previousText.Value += text.Value;
            else merged.Add(node);
        }
        nodes = merged;

        var result = new List<ArzNode>();
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node is ArzText text)
            {
                var value = text.Value;
                var whitespaceOnly = value.Trim().Length == 0;
                if (whitespaceOnly)
                {
                    var previous = i > 0 ? nodes[i - 1] : null;
                    var next = i + 1 < nodes.Count ? nodes[i + 1] : null;
                    if (previous == null || next == null || (IsStructural(previous) && IsStructural(next))) continue;
                    value = " ";
                }
                else
                {
                    value = System.Text.RegularExpressions.Regex.Replace(value, @"\s*\n\s*", " ");
                    if (i == 0) value = value.TrimStart();
                    if (i == nodes.Count - 1) value = value.TrimEnd();
                }
                if (value.Length == 0) continue;
                text.Value = value;
            }
            result.Add(node);
        }
        return result;
    }
}
