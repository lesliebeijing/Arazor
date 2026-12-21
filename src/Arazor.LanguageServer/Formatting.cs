using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Arazor.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;

namespace Arazor.LanguageServer;

/// <summary>
/// The document with its whitespace made even. Markup is indented by how deep it lies: a child one level under its
/// element, a closing tag and the <c>}</c> of a block under what they close; the attributes of a tag that goes on
/// over several lines under its first attribute. The <c>@code</c> block is C#, laid out as Roslyn lays out C# (the
/// formatter the C# extensions use). What is said is never changed: prose (the text of an element), the lines inside
/// a comment or a multi-line expression keep their text, only their trailing whitespace goes. A markup line stays a
/// line: nothing is joined or split, so a range of lines is formatted the same alone.
/// </summary>
internal static class Formatting
{
    /// <summary>
    /// Lines of the document, from <see cref="From"/> to <see cref="To"/> (both in), replaced by <see cref="Text"/>: its
    /// lines as formatted, joined by the document's line breaks. One line for one where only the indentation changed; the
    /// whole content of a <c>@code</c> block for itself, where Roslyn may bring a brace onto a line of its own.
    /// </summary>
    public sealed record Edit(int From, int To, string Text);

    /// <summary>
    /// What formatting the document comes to, in the order of the file: an edit per line that is not as it should be, and
    /// one for the <c>@code</c> block where Roslyn lays it out otherwise. Empty where all is as it should be.
    /// </summary>
    public static async Task<IReadOnlyList<Edit>> EditsAsync(DocumentText document, ArzDocument? parsed, int tabSize, bool spaces, CancellationToken cancellation)
    {
        var source = Split(document.Text);
        var eol = document.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var layout = new Layout(spaces ? new string(' ', Math.Max(1, tabSize)) : "\t");
        // The lines the @code block takes, and what Roslyn makes of its content; null where there is none, or none that
        // Roslyn could lay out.
        var code = parsed is { Code.Length: > 0 }
            ? await CSharpBlockAsync(parsed.Code, document.PositionAt(parsed.CodeOffset).Line, document.PositionAt(parsed.CodeOffset + parsed.Code.Length).Line,
                tabSize, spaces, cancellation).ConfigureAwait(false)
            : null;
        var edits = new List<Edit>();
        for (var i = 0; i < source.Length; i++)
        {
            var laid = layout.Lay(source[i], i, code);
            if (laid != source[i]) edits.Add(new Edit(i, i, laid));
        }
        // The block as a whole: its lines as Roslyn lays them out, in place of the lines it has.
        if (code is { Lines.Length: > 0 } block && string.Join(eol, block.Lines) != string.Join(eol, source.Skip(block.From + 1).Take(block.To - block.From - 1)))
            edits.Add(new Edit(block.From + 1, block.To - 1, string.Join(eol, block.Lines)));
        return edits.OrderBy(edit => edit.From).ToArray();
    }

    private static string[] Split(string text)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++) lines[i] = lines[i].TrimEnd('\r');
        return lines;
    }

    /// <summary>The <c>@code</c> block's lines as Roslyn lays them out: <see cref="Block.From"/> + 1 up to <see cref="Block.To"/> - 1.</summary>
    private sealed record Block(int From, int To, string[] Lines);

    /// <summary>
    /// Where the lines of the file lie. Walks them in order; what a line ends with says where the next one lies, and
    /// what is still open over the end of a line — a tag, a string, a comment, the parentheses of an expression.
    /// </summary>
    private sealed class Layout
    {
        private readonly string _indentation;
        private readonly bool _tabs;
        private int _depth;            // how deep the next line lies
        private bool _inTag;           // a start tag is open: its attributes go on
        private int _attributeColumn = -1; // where the tag's first attribute lies: the ones after it, on their own lines, lie under it
        private char _quote;           // a string is open (' or ")
        private bool _inComment;       // a @* comment is open: its lines are not touched
        private bool _inHtmlComment;   // an <!-- comment is open: the same
        private int _parens;           // parentheses of an expression are open: its lines are not touched
        private int _themeDepth = -1;  // inside a @theme block: its lines are what it says, not prose
        private bool _inCode;          // inside a @code block that Roslyn could not lay out: left as it is
        private bool _afterCase;       // the line before (blanks aside) began a branch of a @switch: a branch after it shares its body

        public Layout(string indentation)
        {
            _indentation = indentation;
            _tabs = indentation == "\t";
        }

        public string Lay(string raw, int index, Block? code)
        {
            var line = raw.Trim();
            // The lines the @code block takes are said as a whole, apart (EditsAsync): nothing of them here.
            if (code is { } block && index > block.From && index < block.To) return raw;
            if (line.Length == 0) return string.Empty;

            if (_inComment || _inHtmlComment || _inCode || _parens > 0)
            {
                // The inside of something that goes on over several lines: said as it is. What it closes at its end is read.
                var kept = raw.TrimEnd();
                int opened;
                if (_inComment && line.EndsWith("*@", StringComparison.Ordinal)) { _inComment = false; opened = 0; }
                else if (_inHtmlComment && line.EndsWith("-->", StringComparison.Ordinal)) { _inHtmlComment = false; opened = 0; }
                else if (_inCode && line == "}") { _inCode = false; opened = 0; }
                else opened = Scan(line, tags: _inTag, 0);
                Deeper(opened);
                return kept;
            }
            if (_inTag)
            {
                // What goes on in a start tag: an attribute, or the end of the tag, lies under the tag's first attribute
                // (one level in where the tag's name is alone on its line); the rest (a value, an expression that goes on
                // over several lines) is said as it is. The tag that ends here opens what it opens.
                var attribute = _quote == 0 && (line[0] == '/' || line[0] == '>' || IsAttribute(line));
                var under = _tabs || _attributeColumn < 0 ? Indent(_depth + 1) : new string(' ', _attributeColumn);
                Deeper(Scan(line, tags: true, 0));
                return attribute ? under + line : raw.TrimEnd();
            }

            if (line.StartsWith("@code", StringComparison.Ordinal) && line.EndsWith("{", StringComparison.Ordinal))
            {
                _depth = 0;
                _quote = '\0';
                _themeDepth = -1;
                if (code == null) _inCode = true;
                return line;
            }
            if (IsProse(line))
            {
                Scan(line, tags: false, 0);
                return raw.TrimEnd();
            }

            // Under what it closes where it begins with the closing of it: a brace, a closing tag. (The "break;" that ends
            // the body of a case lies with the body; what comes after it lies one level out.) A branch written right
            // behind another ("case 1:" then "case 2:", one body for both) lies where that one does.
            var beginsCase = BeginsCase(line);
            var closes = line[0] == '}' || line.StartsWith("</", StringComparison.Ordinal) || (beginsCase && _afterCase);
            var text = Indent(Math.Max(0, _depth - (closes ? 1 : 0))) + line;
            var change = Scan(line, tags: true, text.Length - line.Length);
            Deeper(beginsCase && _afterCase ? change - 1 : change);
            _afterCase = beginsCase;
            return text;
        }

        /// <summary>The line after lies as much deeper as the line says; out of a @theme block, that block is closed.</summary>
        private void Deeper(int change)
        {
            _depth = Math.Max(0, _depth + change);
            if (_themeDepth >= 0 && _depth < _themeDepth) _themeDepth = -1;
        }

        private string Indent(int depth)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < depth; i++) builder.Append(_indentation);
            return builder.ToString();
        }

        /// <summary>
        /// A line that says prose rather than markup: it begins with none of what markup begins with — a tag, a
        /// <c>@</c>, a brace, the keyword of a branch — and does not lie in a <c>@theme</c> block.
        /// </summary>
        private bool IsProse(string line)
            => line[0] != '<' && line[0] != '@' && line[0] != '}' && line[0] != '{' && _themeDepth < 0
               && !BeginsCase(line) && !EndsCase(line) && !line.StartsWith("else", StringComparison.Ordinal);

        /// <summary>
        /// Where the first attribute of the start tag at <paramref name="at"/> lies in its line (its indentation not
        /// counted), or -1 where the tag has none on that line.
        /// </summary>
        private static int FirstAttribute(string line, int at)
        {
            var i = at + 1;
            while (i < line.Length && (char.IsLetterOrDigit(line[i]) || line[i] == '_' || line[i] == '.' || line[i] == ':' || line[i] == '-')) i++;
            while (i < line.Length && char.IsWhiteSpace(line[i])) i++;
            return i < line.Length && line[i] != '>' && line[i] != '/' ? i : -1;
        }

        /// <summary>Whether a line is an attribute written on its own ("FontSize=\"12\""), where a tag's attributes go on.</summary>
        private static bool IsAttribute(string line)
        {
            var i = line[0] == '@' ? 1 : 0;
            if (i >= line.Length || !char.IsLetter(line[i]) && line[i] != '_' && line[i] != ':') return false;
            while (i < line.Length && (char.IsLetterOrDigit(line[i]) || line[i] == '_' || line[i] == '.' || line[i] == ':' || line[i] == '-')) i++;
            while (i < line.Length && char.IsWhiteSpace(line[i])) i++;
            return i < line.Length && line[i] == '=';
        }

        /// <summary>The first line of the body of a branch of a <c>@switch</c>: what follows lies one level deeper.</summary>
        private static bool BeginsCase(string line) => line.StartsWith("case ", StringComparison.Ordinal) || line.StartsWith("default:", StringComparison.Ordinal);

        /// <summary>The last line of the body of a branch: the next branch lies one level out, where this one does.</summary>
        private static bool EndsCase(string line)
            => line.StartsWith("break;", StringComparison.Ordinal) || line.StartsWith("continue;", StringComparison.Ordinal)
               || (line.StartsWith("return", StringComparison.Ordinal) && line.EndsWith(";", StringComparison.Ordinal));

        /// <summary>
        /// Reads the line to its end, following what is still open, and says how much deeper the line after it lies: one
        /// per element it opens and does not close on this line, one per block it opens (<c>@if (…) {</c>, <c>@style</c>,
        /// <c>@theme</c>, a branch of a <c>@switch</c>), less what it closes. Strings are skipped, so is what lies in
        /// parentheses (an expression), and so is a comment.
        /// </summary>
        private int Scan(string line, bool tags, int indented)
        {
            var change = 0;
            for (var i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (_inComment)
                {
                    if (c == '*' && i + 1 < line.Length && line[i + 1] == '@') { _inComment = false; i++; }
                    continue;
                }
                if (_inHtmlComment)
                {
                    if (c == '-' && i + 2 < line.Length && line[i + 1] == '-' && line[i + 2] == '>') { _inHtmlComment = false; i += 2; }
                    continue;
                }
                if (_quote != 0)
                {
                    if (c == _quote && line[i - 1] != '\\') _quote = '\0';
                    continue;
                }
                if (c == '"' || c == '\'') { _quote = c; continue; }
                if (c == '@' && i + 1 < line.Length && line[i + 1] == '*') { _inComment = true; i++; continue; }
                if (c == '(') { _parens++; continue; }
                if (c == ')') { _parens = Math.Max(0, _parens - 1); continue; }
                if (_inTag)
                {
                    // The tag ends at its ">": self-closing where a "/" is the last thing before it.
                    if (c == '>')
                    {
                        if (line[i - 1] != '/') change++;
                        _inTag = false;
                    }
                    continue;
                }
                if (_parens > 0) continue;
                if (!tags) continue;
                if (c == '<')
                {
                    if (i + 1 < line.Length && line[i + 1] == '/') { change--; i++; continue; }
                    // A comment in HTML: like one of Razor's, nothing in it is markup.
                    if (i + 3 < line.Length && line[i + 1] == '!' && line[i + 2] == '-' && line[i + 3] == '-')
                    {
                        var end = line.IndexOf("-->", i + 4, StringComparison.Ordinal);
                        if (end < 0) { _inHtmlComment = true; break; }
                        i = end + 2;
                        continue;
                    }
                    _inTag = true;
                    _attributeColumn = indented + FirstAttribute(line, i);
                }
                else if (c == '{')
                {
                    change++;
                    if (line.StartsWith("@theme", StringComparison.Ordinal)) _themeDepth = _depth + change;
                }
                else if (c == '}') change--;
            }
            if (EndsCase(line)) change--;
            if (BeginsCase(line)) change++;
            return change;
        }
    }

    /// <summary>
    /// The content of a <c>@code</c> block laid out by Roslyn, as the members of a class are. Null where Roslyn could
    /// not lay it out (a member half written): the block is then left as it is.
    /// </summary>
    private static async Task<Block?> CSharpBlockAsync(string code, int from, int to, int tabSize, bool spaces, CancellationToken cancellation)
    {
        try
        {
            using var workspace = new AdhocWorkspace();
            var project = workspace.AddProject("__ArazorCode", LanguageNames.CSharp);
            var document = workspace.AddDocument(project.Id, "Code.cs", SourceText.From("class __ArazorCode\n{" + code + "}", Encoding.UTF8));
            var options = workspace.Options
                .WithChangedOption(FormattingOptions.UseTabs, LanguageNames.CSharp, !spaces)
                .WithChangedOption(FormattingOptions.IndentationSize, LanguageNames.CSharp, Math.Max(1, tabSize));
            var formatted = (await Formatter.FormatAsync(document, options, cancellation).ConfigureAwait(false))
                .GetTextAsync(cancellation).ConfigureAwait(false).GetAwaiter().GetResult().ToString();
            var lines = Split(formatted);
            // Laid out as: the class, its "{", what the block says, its "}". The block's own braces are the file's: the text
            // between them starts and ends with a line break, which is the line break before (after) each of them. Roslyn
            // may bring a brace onto a line of its own, so the block is said whole, not line for line.
            if (lines.Length < 4 || lines[^1].Trim() != "}" || lines[0].Trim() != "class __ArazorCode" || lines[1].Trim() != "{") return null;
            var body = lines.Skip(2).Take(lines.Length - 3).ToArray();
            return new Block(from, to, body);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }
}
