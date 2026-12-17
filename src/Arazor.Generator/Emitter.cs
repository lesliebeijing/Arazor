using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Arazor.Generator;

internal static class ArzCode
{
    /// <summary>C# regular string literal.</summary>
    public static string Str(string text)
    {
        var builder = new StringBuilder(text.Length + 2).Append('"');
        foreach (var c in text)
        {
            switch (c)
            {
                case '\\': builder.Append("\\\\"); break;
                case '"': builder.Append("\\\""); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                default:
                    if (char.IsControl(c)) builder.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    else builder.Append(c);
                    break;
            }
        }
        return builder.Append('"').ToString();
    }

    /// <summary>Builds a string expression from alternating literal / expression parts (XAML-like text interpolation).</summary>
    public static string Concat(IReadOnlyList<ArzPart> parts)
    {
        if (parts.Count == 0) return "\"\"";
        if (parts.Count == 1) return parts[0].IsExpr ? "(" + parts[0].Text + ")" : Str(parts[0].Text);
        var builder = new StringBuilder();
        for (var i = 0; i < parts.Count; i++)
        {
            if (i == 0 && parts[0].IsExpr) builder.Append("\"\" + ");
            if (i > 0) builder.Append(" + ");
            builder.Append(parts[i].IsExpr ? "(" + parts[i].Text + ")" : Str(parts[i].Text));
        }
        return builder.ToString();
    }
}

/// <summary>How the children of an element are placed.</summary>
internal enum Place { Root, Children, Items, Content, Child, Text }

/// <summary>Emits the partial class for one .arazor file.</summary>
internal sealed class Emitter
{
    private const string Rt = "global::Arazor.Runtime";
    private const string Ctrl = "global::Avalonia.Controls.Control";
    private const string WrapperPrefix = "class __ArazorWrapper__\n{\n";

    /// <summary>Every [State] / [Param] member named X is backed by a private signal with this prefix.</summary>
    private const string SignalPrefix = "__sig_";

    private static readonly Regex Numeric = new Regex(@"^[+-]?\d+(\.\d+)?$", RegexOptions.Compiled);
    private static readonly Regex IdentifierChain = new Regex(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$", RegexOptions.Compiled);
    private static readonly Regex ClassName = new Regex(@"^[A-Za-z0-9_-]+$", RegexOptions.Compiled);
    private static readonly CSharpParseOptions ExpressionOptions = new CSharpParseOptions(LanguageVersion.Latest);

    // --- syntactic fallbacks, used only when the semantic model has no answer (tag type unresolved, or Arazor / Avalonia not referenced) ---

    /// <summary>Where the children of a well-known control go, by tag name.</summary>
    private static readonly Dictionary<string, ArzKind> ContentTable = new Dictionary<string, ArzKind>(StringComparer.Ordinal)
    {
        { "Panel", ArzKind.Children }, { "StackPanel", ArzKind.Children }, { "Grid", ArzKind.Children }, { "DockPanel", ArzKind.Children },
        { "WrapPanel", ArzKind.Children }, { "Canvas", ArzKind.Children }, { "UniformGrid", ArzKind.Children }, { "RelativePanel", ArzKind.Children },
        { "VirtualizingStackPanel", ArzKind.Children }, { "ReversibleStackPanel", ArzKind.Children }, { "SimpleGrid", ArzKind.Children },
        { "Border", ArzKind.Child }, { "Viewbox", ArzKind.Child }, { "Decorator", ArzKind.Child }, { "LayoutTransformControl", ArzKind.Child },
        { "VisualLayerManager", ArzKind.Child }, { "InsetClip", ArzKind.Child },
        { "TextBlock", ArzKind.Text }, { "SelectableTextBlock", ArzKind.Text }, { "Run", ArzKind.Text },
        { "ItemsControl", ArzKind.Items }, { "ListBox", ArzKind.Items }, { "ComboBox", ArzKind.Items }, { "Menu", ArzKind.Items },
        { "TreeView", ArzKind.Items }, { "TabControl", ArzKind.Items }, { "MenuItem", ArzKind.Items }, { "TabItem", ArzKind.Items },
        { "ContentControl", ArzKind.Content }, { "Button", ArzKind.Content }, { "RepeatButton", ArzKind.Content }, { "ToggleButton", ArzKind.Content },
        { "CheckBox", ArzKind.Content }, { "RadioButton", ArzKind.Content }, { "HyperlinkButton", ArzKind.Content }, { "DropDownButton", ArzKind.Content },
        { "SplitButton", ArzKind.Content }, { "ToggleSplitButton", ArzKind.Content }, { "UserControl", ArzKind.Content }, { "ScrollViewer", ArzKind.Content },
        { "Expander", ArzKind.Content }, { "GroupBox", ArzKind.Content }, { "HeaderedContentControl", ArzKind.Content }, { "SplitView", ArzKind.Content },
        { "TransitioningContentControl", ArzKind.Content }, { "ContentPresenter", ArzKind.Content }, { "Label", ArzKind.Content },
    };

    /// <summary>Property that <c>@bind</c> (without a name) binds for the given tag.</summary>
    private static readonly Dictionary<string, string> DefaultBindProperty = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        { "TextBox", "Text" }, { "PasswordBox", "Password" }, { "CheckBox", "IsChecked" }, { "RadioButton", "IsChecked" },
        { "ToggleButton", "IsChecked" }, { "Switch", "IsChecked" }, { "Slider", "Value" }, { "NumericUpDown", "Value" },
        { "ListBox", "SelectedIndex" }, { "ComboBox", "SelectedIndex" }, { "TabControl", "SelectedIndex" },
        { "DatePicker", "SelectedDate" }, { "TimePicker", "SelectedTime" },
    };

    /// <summary>
    /// Properties whose "XxxChanged" event is not raised with the change but posted for a later pass of the UI
    /// thread, as Avalonia does with <c>TextBox.TextChanged</c>. A state bound through such an event is a pass
    /// behind what the control shows (Enter pressed right after typing reads the text without its last character),
    /// so these are bound to the property itself. Keyed by the static <c>XxxProperty</c> field.
    /// </summary>
    private static readonly HashSet<string> ChangedEventsPostedForLater = new(StringComparer.Ordinal)
    {
        "global::Avalonia.Controls.TextBox.TextProperty",
    };

    /// <summary>Enum-typed properties whose bare member names (Horizontal, Bold, …) get qualified when the property type is unknown.</summary>
    private static readonly Dictionary<string, string> EnumProperties = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        { "Orientation", "global::Avalonia.Layout.Orientation" },
        { "HorizontalAlignment", "global::Avalonia.Layout.HorizontalAlignment" },
        { "VerticalAlignment", "global::Avalonia.Layout.VerticalAlignment" },
        { "HorizontalContentAlignment", "global::Avalonia.Layout.HorizontalAlignment" },
        { "VerticalContentAlignment", "global::Avalonia.Layout.VerticalAlignment" },
        { "FontWeight", "global::Avalonia.Media.FontWeight" },
        { "TextWrapping", "global::Avalonia.Media.TextWrapping" },
    };

    private enum HandlerForm { Lambda, MethodGroup, Statements }

    /// <summary>Where the version of a component is written in its class until the compiler of the run knows it.</summary>
    internal const string VersionPlace = "private const string __arzVersion = \"0000000000000000\";";

    /// <summary>Hex digits of a version: enough that two different versions are never written the same.</summary>
    internal const int VersionLength = 16;

    private sealed class Ctx
    {
        public string Scope = "";

        /// <summary>The ChildList dynamic content is inserted into; empty while accumulating branch / row roots.</summary>
        public string List = "";

        /// <summary>Property behind <see cref="List"/> when it is a list content property ("Items").</summary>
        public string ListProperty = "Items";

        /// <summary>True inside a Content / Child property: there is room for exactly one child, so a block may only produce one.</summary>
        public bool SingleContent;
        public string? Accum;
        public string? Item;
        public string? ItemVer;
    }

    /// <summary>A tag with its placement decided (semantic when available, table-based otherwise).</summary>
    private sealed class TagInfo
    {
        public string Name = "";
        public ArzKind Kind;
        public string NewExpression = "";
        public string? ContentProperty;
        public ArzTag? Semantic;

        /// <summary>True when the tag type was resolved through the semantic model: members are then fully type-checked.</summary>
        public bool Resolved => Semantic != null && Semantic.Type != null;
    }

    private abstract class Unit { public int Offset; }

    private sealed class ElUnit : Unit { public ArzElement El = null!; }

    private sealed class TextUnit : Unit
    {
        public List<ArzPart> Parts = new List<ArzPart>();
        public bool IsSingleExpr => Parts.Count == 1 && Parts[0].IsExpr;
        public bool IsStatic => Parts.All(p => !p.IsExpr);
        public string StaticText => string.Concat(Parts.Select(p => p.Text));
        public string Expression => ArzCode.Concat(Parts);
    }

    private sealed class BlockUnit : Unit { public ArzNode Node = null!; }

    private readonly ArzFile _file;
    private readonly ArzDocument _doc;
    private readonly string _className;
    private readonly string _ns;
    private readonly string _fileName;
    private readonly StringBuilder _sb = new StringBuilder();
    private readonly int[] _lineStarts;
    private readonly List<ArzDiagnostic> _diagnostics = new List<ArzDiagnostic>();
    private readonly List<(string Name, int Offset)> _effects = new List<(string Name, int Offset)>();
    private readonly List<ArzFragment> _fragments = new List<ArzFragment>();
    private readonly Dictionary<string, Regex> _varPatterns = new Dictionary<string, Regex>(StringComparer.Ordinal);
    private readonly HashSet<ArzFile> _uses = new();
    private ArzBinder? _binder;
    private bool _mapping;
    private bool _mappedStale;
    private int _mappedLine = -1;
    private int _counter;
    private bool _codeBroken;

    public Emitter(ArzFile file, ArzDocument doc)
    {
        _file = file;
        _doc = doc;
        _fileName = System.IO.Path.GetFileName(file.Path) ?? file.Path;
        _className = ToIdentifier(System.IO.Path.GetFileNameWithoutExtension(file.Path));
        _ns = ResolveNamespace();
        var starts = new List<int> { 0 };
        for (var i = 0; i < file.Source.Length; i++)
        {
            if (file.Source[i] == '\n') starts.Add(i + 1);
        }
        _lineStarts = starts.ToArray();
    }

    public ArzFile File => _file;

    public IReadOnlyList<ArzDiagnostic> Diagnostics => _diagnostics;

    /// <summary>
    /// The class without the template: what the binder needs to see (members, parameters, state).
    /// <c>Position</c> is the offset right inside the class body and serves as the lookup context.
    /// </summary>
    public ArzDeclaration BuildDeclarations()
    {
        _mapping = false;
        _sb.Clear();
        AppendClassHead();
        var position = _sb.Length;
        EmitMembers();
        L("");
        L("protected override " + Ctrl + " Build() => throw new global::System.NotSupportedException();");
        CloseClass();
        return new ArzDeclaration(_file, _className, _ns, _sb.ToString(), position);
    }

    /// <returns>The class, and where in it the C# the user wrote is (<see cref="ArzEmission.Fragments"/>).</returns>
    public ArzEmission Build(ArzBinder? binder)
    {
        _binder = binder;
        _mapping = true;
        _mappedStale = false;
        _mappedLine = -1;
        _counter = 0;
        _diagnostics.Clear();
        _effects.Clear();
        _fragments.Clear();
        _uses.Clear();
        _codeBroken = false;
        _sb.Clear();
        AppendClassHead();
        EmitMembers();
        EmitBuild();
        CloseClass();

        // Stable across processes, so generated-file identities (and IDE state) do not churn between builds.
        var hash = StableHash(_file.Path);
        return new ArzEmission(_className + "." + hash + ".g.cs", _sb.ToString(), _fragments, _codeBroken, _uses);
    }

    private void AppendClassHead()
    {
        _sb.Append("// <auto-generated>\n//   Generated by Arazor.Generator from ").Append(ArzCode.Str(_fileName)).Append(". Do not edit.\n// </auto-generated>\n");
        _sb.Append("#nullable enable\n#pragma warning disable CS8600, CS8601, CS8602, CS8603, CS8604, CS8618, CS8625, CS1998, CS0169, CS0649, CS0414\n");

        // The usings are for the user's own C# inside the template; generated code always uses fully qualified names.
        foreach (var name in UsingsOf(_doc)) _sb.Append("using ").Append(name).Append(";\n");
        _sb.Append('\n');
        _sb.Append("namespace ").Append(_ns).Append("\n{\n");
        _sb.Append("/// <summary>Generated from ").Append(_fileName).Append(".</summary>\n");
        // Under hot reload a changed component is not patched but becomes a new type: what is left of the old one keeps working
        // while its view is taken apart. The version is what makes every component that contains this one a new type too, so that
        // its new code builds the new one; the compiler of this run fills it in (ArzCompiler.Run).
        _sb.Append("[global::System.Runtime.CompilerServices.CreateNewOnMetadataUpdate]\n");
        _sb.Append(_doc.Accessibility).Append(" partial class ").Append(_className).Append(" : ").Append(Rt).Append(".ArazorComponent\n{\n");
        L(VersionPlace);
        // A file that does not parse is said so of its class, for the runtime (HotReload): such a version has nothing of
        // its own, and what the instance before it kept waits for the version that has room for it again, so that a
        // typo costs no state.
        if (_doc.Root == null) L("private const bool __arzUnparsed = true;");
    }

    /// <summary>
    /// The namespaces in scope for the C# of a template: those every file sees, in the order they are written, then
    /// those of the file's <c>@using</c> directives, each once. What a tag name can be is looked up among them.
    /// </summary>
    internal static List<string> UsingsOf(ArzDocument document)
    {
        var usings = new List<string>
        {
            "System", "Avalonia", "Avalonia.Controls", "Avalonia.Controls.Primitives", "Avalonia.Layout", "Avalonia.Media",
            "Avalonia.Input", "Avalonia.Interactivity", "Arazor", "Arazor.Runtime",
        };
        foreach (var directive in document.Usings)
        {
            var text = directive;
            if (text.EndsWith(";")) text = text.Substring(0, text.Length - 1).Trim();
            if (!usings.Contains(text)) usings.Add(text);
        }
        return usings;
    }

    /// <summary>Property that <c>@bind</c> without a name binds on a control, when this table knows the control.</summary>
    internal static string? DefaultBindPropertyOf(string tag)
        => DefaultBindProperty.TryGetValue(tag, out var property) ? property : null;

    private void CloseClass()
    {
        _sb.Append("}\n}\n");
    }

    private static string StableHash(string text)
    {
        uint hash = 2166136261;
        foreach (var c in text)
        {
            hash ^= c;
            hash *= 16777619;
        }
        return hash.ToString("X8", CultureInfo.InvariantCulture);
    }

    // --- source mapping ---

    private int LineOf(int offset)
    {
        var lo = 0;
        var hi = _lineStarts.Length - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            if (_lineStarts[mid] <= offset) lo = mid + 1;
            else hi = mid - 1;
        }
        return hi + 1;
    }

    /// <summary>Points the compiler at a .arazor line so errors in user expressions are reported where they were written.</summary>
    private void Map(int offset)
    {
        if (!_mapping) return;
        var line = LineOf(offset);
        if (_mappedStale || line != _mappedLine)
        {
            _sb.Append("#line ").Append(line).Append(' ').Append(ArzCode.Str(_file.Path)).Append('\n');
        }
        _mappedLine = line;
        _mappedStale = false;
    }

    private void Unmap()
    {
        if (!_mapping) return;
        if (_mappedLine >= 0) _sb.Append("#line default\n");
        _mappedLine = -1;
        _mappedStale = false;
    }

    private void L(string text)
    {
        _sb.Append("    ");
        if (_mapping && text.IndexOf(MarkFrom) >= 0) Written(text);
        else _sb.Append(text);
        _sb.Append('\n');
        // The next generated line is no longer at the mapped position; a further statement needs a new #line.
        if (_mapping && _mappedLine >= 0) _mappedStale = true;
    }

    // --- where the user's C# is ---
    //
    // The user's C# goes into the generated text as the file has it. A language server that compiles the generated
    // text wants to know, for what the compiler says there, which characters of the .arazor file were meant. So each
    // piece is written down as it is written: which characters of the generated text, and where they come from.

    /// <summary>What a piece of the user's C# is wrapped in while a statement is being built. Nothing in C# code is ever one of these.</summary>
    private const char MarkFrom = '\u0001';
    private const char MarkCode = '\u0002';
    private const char MarkTo = '\u0003';
    private static readonly char[] Marks = { MarkFrom, MarkCode, MarkTo };

    /// <summary>
    /// A piece of the user's C# for a statement, with where it starts in the .arazor file. What comes out is what
    /// went in, between marks that <see cref="L(string)"/> takes out again when it writes the piece down. A piece that
    /// has a mark in it, or that is not the file's own text from <paramref name="at"/> on, goes as it is; so does
    /// everything after the C# inside <c>@code</c> was found not to read as C# (<see cref="_codeBroken"/>).
    /// </summary>
    private string U(string code, int at)
    {
        if (!_mapping || _codeBroken || code.Length == 0 || code.IndexOfAny(Marks) >= 0 || !IsFileText(code, at)) return code;
        return MarkFrom + at.ToString(CultureInfo.InvariantCulture) + MarkCode + code + MarkTo;
    }

    /// <summary>True when the file has exactly this text from this offset on.</summary>
    private bool IsFileText(string code, int at)
        => at >= 0 && at <= _file.Source.Length - code.Length && string.CompareOrdinal(_file.Source, at, code, 0, code.Length) == 0;

    /// <summary>Copies a statement to the buffer, taking the marks out and writing down what they held.</summary>
    private void Written(string text)
    {
        var i = 0;
        while (i < text.Length)
        {
            var from = text.IndexOf(MarkFrom, i);
            if (from < 0) break;
            _sb.Append(text, i, from - i);
            var code = text.IndexOf(MarkCode, from + 1);
            var to = code < 0 ? -1 : text.IndexOf(MarkTo, code + 1);
            // A mark without the rest of its pair is not one of ours: it is left out, and nothing is known of what follows.
            if (code < 0 || to < 0)
            {
                i = from + 1;
                continue;
            }
            int at;
            if (int.TryParse(text.Substring(from + 1, code - from - 1), NumberStyles.None, CultureInfo.InvariantCulture, out at))
                _fragments.Add(new ArzFragment(_sb.Length, to - code - 1, at));
            _sb.Append(text, code + 1, to - code - 1);
            i = to + 1;
        }
        if (i < text.Length) _sb.Append(text, i, text.Length - i);
    }

    /// <summary>A piece of the user's C# that goes in as the file has it, marks or no marks: a member of <c>@code</c>.</summary>
    private void Verbatim(string text, int at)
    {
        if (_mapping && IsFileText(text, at)) _fragments.Add(new ArzFragment(_sb.Length, text.Length, at));
        _sb.Append(text);
    }

    /// <summary>Where a node of the C# inside <c>@code</c> starts in the .arazor file.</summary>
    private int At(SyntaxNode node) => _doc.CodeOffset + node.SpanStart - WrapperPrefix.Length;

    /// <summary>Where a token of the C# inside <c>@code</c> starts in the .arazor file.</summary>
    private int At(SyntaxToken token) => _doc.CodeOffset + token.SpanStart - WrapperPrefix.Length;

    /// <summary>The expression of a value of mixed text and <c>@expressions</c>, each expression marked with where it was written.</summary>
    private string Concat(IReadOnlyList<ArzPart> parts)
        => ArzCode.Concat(parts.Select(part => part.IsExpr ? new ArzPart(true, U(part.Text, part.CodeOffset), part.Offset) : part).ToList());

    /// <summary>The expression of a bound attribute, marked with where it was written.</summary>
    private string Tracked(ArzBoundAttribute bound)
        => bound.Parts.Count == 1 ? U(bound.Parts[0].Text, bound.Parts[0].CodeOffset) : Concat(bound.Parts);

    private string Id(string prefix) => prefix + (_counter++).ToString(CultureInfo.InvariantCulture);

    private void Warn(string id, string message, int offset) => _diagnostics.Add(new ArzDiagnostic(id, message, offset));

    internal static string ToIdentifier(string name)
    {
        var builder = new StringBuilder();
        foreach (var c in name)
        {
            builder.Append(ArzLex.IsIdentPart(c) ? c : '_');
        }
        var text = builder.ToString();
        if (text.Length == 0 || char.IsDigit(text[0])) text = "_" + text;
        return text;
    }

    private string ResolveNamespace()
    {
        if (!string.IsNullOrWhiteSpace(_doc.Namespace)) return _doc.Namespace!.Trim();
        if (!string.IsNullOrWhiteSpace(_file.RootNamespace))
        {
            var directory = System.IO.Path.GetDirectoryName(_file.Path);
            var projectDirectory = directory;
            // In a build the folder is there; a file that is only looked at (an editor's copy) may name one that is not.
            try
            {
                while (projectDirectory != null && !System.IO.Directory.EnumerateFiles(projectDirectory, "*.csproj").Any())
                {
                    projectDirectory = System.IO.Path.GetDirectoryName(projectDirectory);
                }
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                projectDirectory = null;
            }
            var relative = projectDirectory != null && directory != null && directory.StartsWith(projectDirectory, StringComparison.Ordinal)
                ? directory.Substring(projectDirectory.Length).TrimStart('/', '\\')
                : string.Empty;
            var parts = relative.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(ToIdentifier)
                .Where(part => part.Length > 0 && part != "bin" && part != "obj")
                .ToList();
            if (relative.Contains("bin") || relative.Contains("obj")) return _file.RootNamespace!.Trim();
            return parts.Count == 0 ? _file.RootNamespace!.Trim() : _file.RootNamespace!.Trim() + "." + string.Join(".", parts);
        }
        return "Arazor.Components";
    }

    // --- @code members ---

    private static string AttributeKind(MemberDeclarationSyntax member)
    {
        foreach (var list in member.AttributeLists)
        {
            foreach (var attribute in list.Attributes)
            {
                var kind = ArazorAttributeKind(attribute);
                if (kind.Length > 0) return kind;
            }
        }
        return string.Empty;
    }

    private static string ArazorAttributeKind(AttributeSyntax attribute)
    {
        var name = attribute.Name.ToString();
        var last = name.Substring(name.LastIndexOf('.') + 1);
        if (last.EndsWith("Attribute", StringComparison.Ordinal)) last = last.Substring(0, last.Length - 9);
        return last == "State" || last == "Param" || last == "Derived" || last == "Effect" ? last : string.Empty;
    }

    /// <summary>User attributes other than Arazor's own, re-applied to the generated member ([field: …] targets have no backing field any more).</summary>
    private static string CarryAttributes(MemberDeclarationSyntax member)
    {
        var builder = new StringBuilder();
        foreach (var list in member.AttributeLists)
        {
            if (list.Target != null) continue;
            var kept = list.Attributes.Where(attribute => ArazorAttributeKind(attribute).Length == 0).ToArray();
            if (kept.Length == 0) continue;
            if (builder.Length > 0) builder.Append(' ');
            builder.Append('[').Append(string.Join(", ", kept.Select(attribute => attribute.ToString()))).Append(']');
        }
        return builder.ToString();
    }

    private static string KeepModifiers(SyntaxTokenList modifiers)
        => string.Join(" ", modifiers.Where(m =>
            m.IsKind(SyntaxKind.PublicKeyword) || m.IsKind(SyntaxKind.InternalKeyword) || m.IsKind(SyntaxKind.ProtectedKeyword) ||
            m.IsKind(SyntaxKind.PrivateKeyword) || m.IsKind(SyntaxKind.NewKeyword)).Select(m => m.Text));

    private int MemberOffset(SyntaxNode member) => _doc.CodeOffset + member.FullSpan.Start - WrapperPrefix.Length;

    /// <summary>Comments / blank lines written by the user, without their indentation (generated lines bring their own).</summary>
    private static string LeadingTrivia(SyntaxNode member) => member.GetLeadingTrivia().ToFullString().TrimEnd(' ', '\t');

    private void EmitMembers()
    {
        if (string.IsNullOrWhiteSpace(_doc.Code)) return;
        SyntaxTree tree;
        try { tree = CSharpSyntaxTree.ParseText(WrapperPrefix + _doc.Code + "\n}", options: ExpressionOptions); }
        catch { return; }
        var root = tree.GetCompilationUnitRoot();
        if (root.ContainsDiagnostics)
        {
            // Broken C# inside @code: emit it as-is so the compiler reports the real errors at their .arazor lines.
            Unmap();
            Map(_doc.CodeOffset);
            Verbatim(_doc.Code, _doc.CodeOffset);
            // From here on nothing is written down: the template is emitted as ever, but refers to members that
            // are not there, so what the compiler says of it is not worth passing on.
            _codeBroken = true;
            if (!_doc.Code.EndsWith("\n", StringComparison.Ordinal)) _sb.Append('\n');
            Unmap();
            return;
        }

        var wrapper = root.Members.OfType<ClassDeclarationSyntax>().FirstOrDefault();
        if (wrapper == null) return;

        foreach (var member in wrapper.Members)
        {
            switch (AttributeKind(member))
            {
                case "State": EmitState(member); break;
                case "Param": EmitSignalProperty(member, "[Param]"); break;
                case "Derived": EmitDerived(member); break;
                case "Effect": EmitEffectMethod(member); break;
                default: EmitVerbatim(member); break;
            }
        }
    }

    private void EmitVerbatim(MemberDeclarationSyntax member)
    {
        Unmap();
        Map(MemberOffset(member));
        var text = member.GetLeadingTrivia().ToFullString() + member.WithoutTrivia().ToString();
        Verbatim(text, MemberOffset(member));
        if (!text.EndsWith("\n", StringComparison.Ordinal)) _sb.Append('\n');
        _mappedStale = true;
    }

    /// <summary>
    /// [State] on a field: the field keeps its name and type from the user's point of view ("the declared name is the reactive value");
    /// the signal that stores it gets a private, prefixed name.
    /// </summary>
    private void EmitState(MemberDeclarationSyntax member)
    {
        if (member is PropertyDeclarationSyntax)
        {
            EmitSignalProperty(member, "[State]");
            return;
        }
        if (!(member is FieldDeclarationSyntax field) || field.Declaration.Variables.Count != 1)
        {
            Warn("ARZ0004", "[State] 必须用于单个实例字段（private string _name）或自动属性", MemberOffset(member));
            EmitVerbatim(member);
            return;
        }
        if (field.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword) || m.IsKind(SyntaxKind.ConstKeyword)))
        {
            Warn("ARZ0004", "[State] 不能用于 static / const 字段（信号属于组件实例）", MemberOffset(member));
            EmitVerbatim(member);
            return;
        }
        var typeSyntax = field.Declaration.Type;
        if (typeSyntax is IdentifierNameSyntax { IsVar: true })
        {
            Warn("ARZ0004", "[State] 字段需要显式类型（Signal<T> 要知道 T），例如 private int _count = 0;", MemberOffset(member));
            EmitVerbatim(member);
            return;
        }

        var variable = field.Declaration.Variables[0];
        var type = typeSyntax.ToString();
        var name = variable.Identifier.ValueText;
        var access = KeepModifiers(field.Modifiers);
        if (access.Length == 0) access = "private";
        var initializerSyntax = variable.Initializer?.Value;
        var initializer = initializerSyntax?.ToString() ?? "default(" + type + ")";
        var readOnly = field.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
        var signal = SignalPrefix + name;
        var typeHere = U(type, At(typeSyntax));
        var nameHere = U(name, At(variable.Identifier));
        var initializerHere = initializerSyntax == null ? initializer : U(initializer, At(initializerSyntax));

        Unmap();
        _sb.Append(LeadingTrivia(field));
        var attributes = CarryAttributes(member);
        L(access + " readonly " + Rt + ".Signal<" + typeHere + "> " + signal + " = new(" + initializerHere + ");");
        L(attributes.Length > 0 ? attributes + " " : string.Empty);
        L(access + " " + typeHere + " " + nameHere + " { get => " + signal + ".Value;" + (readOnly ? string.Empty : " set => " + signal + ".Value = value;") + " }");
    }

    /// <summary>[State] / [Param] on an auto-property: same name and accessibility, backed by a signal.</summary>
    private void EmitSignalProperty(MemberDeclarationSyntax member, string attributeName)
    {
        var property = (PropertyDeclarationSyntax)member;
        var accessors = property.AccessorList;
        var isAuto = property.ExpressionBody == null && accessors != null
                     && accessors.Accessors.Any(a => a.Keyword.IsKind(SyntaxKind.GetKeyword))
                     && accessors.Accessors.All(a => a.Body == null && a.ExpressionBody == null);
        if (!isAuto)
        {
            Warn("ARZ0004", attributeName + " 只能用于自动属性（{ get; set; }）", MemberOffset(member));
            EmitVerbatim(member);
            return;
        }
        if (property.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)))
        {
            Warn("ARZ0004", attributeName + " 不能用于 static 属性（信号属于组件实例）", MemberOffset(member));
            EmitVerbatim(member);
            return;
        }

        var type = property.Type.ToString();
        var name = property.Identifier.ValueText;
        var modifiers = KeepModifiers(property.Modifiers);
        if (modifiers.Length == 0) modifiers = "public";
        var initializerSyntax = property.Initializer?.Value;
        var initializer = initializerSyntax?.ToString() ?? "default(" + type + ")";
        var signal = SignalPrefix + name;
        var get = accessors!.Accessors.First(a => a.Keyword.IsKind(SyntaxKind.GetKeyword));
        var set = accessors.Accessors.FirstOrDefault(a => a.Keyword.IsKind(SyntaxKind.SetKeyword) || a.Keyword.IsKind(SyntaxKind.InitKeyword));
        var typeHere = U(type, At(property.Type));
        var nameHere = U(name, At(property.Identifier));
        var initializerHere = initializerSyntax == null ? initializer : U(initializer, At(initializerSyntax));

        Unmap();
        _sb.Append(LeadingTrivia(property));
        var attributes = CarryAttributes(member);
        L("private readonly " + Rt + ".Signal<" + typeHere + "> " + signal + " = new(" + initializerHere + ");");

        var getModifiers = KeepModifiers(get.Modifiers);
        var text = (attributes.Length > 0 ? attributes + " " : string.Empty) + modifiers + " " + typeHere + " " + nameHere +
                   " { " + (getModifiers.Length > 0 ? getModifiers + " " : string.Empty) + "get => " + signal + ".Value;";
        if (set != null)
        {
            var setModifiers = KeepModifiers(set.Modifiers);
            text += " " + (setModifiers.Length > 0 ? setModifiers + " " : string.Empty) + "set => " + signal + ".Value = value;";
        }
        L(text + " }");
    }

    private void EmitDerived(MemberDeclarationSyntax member)
    {
        if (!(member is PropertyDeclarationSyntax property) || property.AccessorList is { Accessors.Count: > 1 })
        {
            Warn("ARZ0004", "[Derived] 必须用于只读属性（=> 表达式 或 get { ... }）", MemberOffset(member));
            EmitVerbatim(member);
            return;
        }
        var type = property.Type.ToString();
        var name = property.Identifier.ValueText;
        var modifiers = KeepModifiers(property.Modifiers);
        if (modifiers.Length == 0) modifiers = "public";

        var expression = property.ExpressionBody?.Expression;
        var blockBody = property.AccessorList?.Accessors.FirstOrDefault()?.Body;
        string body;
        if (expression != null)
        {
            body = "(" + U(expression.ToString(), At(expression)) + ")";
        }
        else if (blockBody != null)
        {
            body = U(blockBody.ToString(), At(blockBody));
        }
        else
        {
            Warn("ARZ0004", "[Derived] 属性需要表达式体（=> ...）或 get { ... } 访问器", MemberOffset(member));
            EmitVerbatim(member);
            return;
        }
        var typeHere = U(type, At(property.Type));
        var nameHere = U(name, At(property.Identifier));

        // Created on first read rather than in a field initializer (the body may touch other instance state) and
        // owned by the component scope, so it stops observing its sources when the component is disposed.
        Unmap();
        _sb.Append(LeadingTrivia(property));
        var attributes = CarryAttributes(member);
        L("private " + Rt + ".Computed<" + typeHere + ">? __d_" + name + ";");
        Map(MemberOffset(member));
        L(attributes + (attributes.Length > 0 ? " " : string.Empty) + modifiers + " " + typeHere + " " + nameHere +
          " => (__d_" + name + " ??= this.Scope.Own(new " + Rt + ".Computed<" + type + ">(() => " + body + "))).Value;");
    }

    /// <summary>[Effect] on a parameterless method: the body runs as a scope-owned effect and re-runs when signals it read change.</summary>
    private void EmitEffectMethod(MemberDeclarationSyntax member)
    {
        if (member is MethodDeclarationSyntax { ParameterList.Parameters.Count: 0 } method)
        {
            EmitVerbatim(member);
            _effects.Add((method.Identifier.ValueText, At(method.Identifier)));
            return;
        }
        Warn("ARZ0004", "[Effect] 必须用于无参数的方法（void Observe() { ... }）", MemberOffset(member));
        EmitVerbatim(member);
    }

    // --- template ---

    private void EmitBuild()
    {
        Unmap();
        L("");
        L("protected override " + Ctrl + " Build()");
        L("{");
        L("var __s0 = this.Scope;");
        if (_doc.Root != null)
        {
            var root = EmitElement(_doc.Root, new Ctx { Scope = "__s0" });
            Unmap();
            foreach (var effect in _effects) L("__s0.Effect(" + U(effect.Name, effect.Offset) + ");");
            L("return " + root + ";");
        }
        else
        {
            L("return new global::Avalonia.Controls.TextBlock { Text = \"[Arazor] The template of this component could not be parsed.\" };");
        }
        L("}");
    }

    private TagInfo ResolveTag(ArzElement element)
    {
        var info = new TagInfo { Name = element.Tag };
        if (_binder != null)
        {
            var tag = _binder.ResolveTag(_file, element.Tag);
            info.Semantic = tag;
            if (tag.Type == null)
            {
                Warn("ARZ0005", "找不到类型 '" + element.Tag + "'（检查拼写、@using 或命名空间）", element.Offset);
            }
            else
            {
                info.ContentProperty = tag.ContentProperty;
            }
            info.Kind = tag.Type == null ? FallbackKind(element.Tag) : tag.Kind;
            info.NewExpression = tag.NewExpression;
        }
        else
        {
            info.Kind = FallbackKind(element.Tag);
            info.NewExpression = "new " + element.Tag + "()";
        }

        foreach (var attribute in element.Attributes)
        {
            if (!(attribute is ArzDirectiveAttribute { Kind: "content" } content)) continue;
            switch (content.Value.Trim())
            {
                case "Children": info.Kind = ArzKind.Children; break;
                case "Items": info.Kind = ArzKind.Items; info.ContentProperty ??= "Items"; break;
                case "Child": info.Kind = ArzKind.Child; info.ContentProperty ??= "Child"; break;
                case "Content": info.Kind = ArzKind.Content; info.ContentProperty ??= "Content"; break;
                case "Text": info.Kind = ArzKind.Text; break;
                default:
                    Warn("ARZ0002", "@content 只能是 Children / Items / Child / Content / Text", content.Offset);
                    break;
            }
        }
        return info;
    }

    private static ArzKind FallbackKind(string tag)
        => ContentTable.TryGetValue(tag, out var kind) ? kind : ArzKind.Component;

    private static Place PlacementOf(ArzKind kind)
    {
        switch (kind)
        {
            case ArzKind.Children: return Place.Children;
            case ArzKind.Items: return Place.Items;
            case ArzKind.Content: return Place.Content;
            case ArzKind.Child: return Place.Child;
            default: return Place.Text;
        }
    }

    private static string Assign(string target, ArzMember member, string value)
        => member.IsAttached
            ? member.Owner + ".Set" + member.Name + "(" + target + ", " + value + ")"
            : target + "." + member.Name + " = " + value;

    /// <summary>Name-based assignment (no type information): "Grid.Row" is taken for an attached property.</summary>
    private static string SyntacticAssign(string target, string name, string value)
    {
        var dot = name.IndexOf('.');
        if (dot > 0)
        {
            return name.Substring(0, dot) + ".Set" + name.Substring(dot + 1) + "(" + target + ", " + value + ")";
        }
        return target + "." + name + " = " + value;
    }

    private static bool IsTextProperty(string name)
    {
        var shortName = name.Substring(name.LastIndexOf('.') + 1);
        return shortName == "Text" || shortName == "Watermark" || shortName == "PlaceholderText";
    }

    private static bool IsKeywordLiteral(string text) => text == "true" || text == "false" || text == "null" || Numeric.IsMatch(text);

    /// <summary>Literal attribute → C# expression when the property type is unknown: text stays text, a few names get XAML-style conversion.</summary>
    private static string FallbackLiteral(string name, string raw)
    {
        var text = raw.Trim();
        var shortName = name.Substring(name.LastIndexOf('.') + 1);
        switch (shortName)
        {
            case "Margin":
            case "Padding":
            case "BorderThickness":
                if (Numeric.IsMatch(text) || (!IsKeywordLiteral(text) && text.IndexOf('(') < 0)) return Rt + ".Literals.Thickness(" + ArzCode.Str(text) + ")";
                break;
            case "CornerRadius":
                if (Numeric.IsMatch(text) || (!IsKeywordLiteral(text) && text.IndexOf('(') < 0)) return Rt + ".Literals.CornerRadius(" + ArzCode.Str(text) + ")";
                break;
            case "Background":
            case "Foreground":
            case "BorderBrush":
            case "Fill":
            case "Stroke":
                if (text.IndexOf('.') < 0) return Rt + ".Literals.Brush(" + ArzCode.Str(text) + ")";
                break;
        }
        if (EnumProperties.TryGetValue(shortName, out var enumType) && text.IndexOf('.') < 0 && IdentifierChain.IsMatch(text))
        {
            return enumType + "." + text;
        }
        return IsKeywordLiteral(text) ? text : ArzCode.Str(text);
    }

    private string Effect(Ctx ctx, string code, string statement)
    {
        var tracking = ctx.Item != null && UsesVar(code, ctx.Item) ? " _ = " + ctx.ItemVer + ".Value;" : string.Empty;
        return ctx.Scope + ".Effect(() => {" + tracking + " " + statement + "; });";
    }

    /// <summary>
    /// A function of the enclosing row's item: an @if condition, the source of a nested @foreach. The item is a
    /// plain object, so the function reads the row's version first: that is what makes it run again once the item changed.
    /// <paramref name="code"/> is what is read to find out whether it is about the item; <paramref name="tracked"/> is
    /// what goes in, the same code with the places it was written at.
    /// </summary>
    private string FollowsItem(Ctx ctx, string code, string tracked)
    {
        return ctx.Item != null && UsesVar(code, ctx.Item)
            ? "() => { _ = " + ctx.ItemVer + ".Value; return (" + tracked + "); }"
            : "() => (" + tracked + ")";
    }

    private bool UsesVar(string code, string name)
    {
        if (!_varPatterns.TryGetValue(name, out var pattern))
        {
            pattern = new Regex(@"(?<![\w.])" + Regex.Escape(name) + @"\b", RegexOptions.Compiled);
            _varPatterns[name] = pattern;
        }
        return pattern.IsMatch(code);
    }

    /// <summary>
    /// The condition of a branch as it goes in, with where the user wrote it: a condition of an <c>@if</c> whole, or, of a branch
    /// of an <c>@switch</c>, what it is made of — the subject and each constant of its cases, each where it was written.
    /// </summary>
    private string Tracked(ArzIf ifNode, ArzBranch branch)
    {
        if (branch.ConditionOffset >= 0 && branch.Condition is { } whole) return U(whole, branch.ConditionOffset);
        // What is not known where it was written goes as it is.
        var subject = ifNode.Subject;
        if (subject == null || branch.Tests.Count == 0) return branch.Condition ?? string.Empty;
        return string.Join(" || ", branch.Tests.Select(test => "(" + U(subject, ifNode.SubjectOffset) + ") == (" + U(test.Text, test.Offset) + ")"));
    }

    private static HandlerForm ClassifyHandler(string handler)
    {
        try
        {
            var parsed = SyntaxFactory.ParseExpression("(" + handler + ")", options: ExpressionOptions);
            if (!parsed.ContainsDiagnostics && parsed is ParenthesizedExpressionSyntax { Expression: var expression })
            {
                if (expression is LambdaExpressionSyntax) return HandlerForm.Lambda;
                if (expression is IdentifierNameSyntax || expression is MemberAccessExpressionSyntax) return HandlerForm.MethodGroup;
            }
        }
        catch
        {
            // treated as statements below
        }
        return HandlerForm.Statements;
    }

    private static int LambdaParameterCount(string handler)
    {
        var parsed = SyntaxFactory.ParseExpression("(" + handler + ")", options: ExpressionOptions);
        return parsed is ParenthesizedExpressionSyntax { Expression: ParenthesizedLambdaExpressionSyntax lambda }
            ? lambda.ParameterList.Parameters.Count
            : 1;
    }

    private static string Handler(string handler, HandlerForm form)
    {
        switch (form)
        {
            case HandlerForm.Lambda: return Rt + ".ArazorHandlers.Lambda(__arzSender, __arzArgs, " + handler + ")";
            case HandlerForm.MethodGroup: return Rt + ".ArazorHandlers.Invoke(__arzSender, __arzArgs, " + handler + ")";
            default: return "{ " + handler + "; }";
        }
    }

    private string EmitElement(ArzElement element, Ctx ctx)
    {
        var v = Id("__c");
        var tag = ResolveTag(element);
        Unmap();
        if (tag.Kind == ArzKind.Component)
        {
            // Through the runtime: when this view is built again during a hot reload, the component that was here may be
            // taken over rather than made anew (ArazorComponent.__reuse). Its type goes in as it is named now.
            var type = tag.NewExpression.Substring("new ".Length, tag.NewExpression.Length - "new ".Length - "()".Length);
            L("var " + v + " = __reuse<" + type + ">(() => " + tag.NewExpression + ");");
            if (_binder != null && tag.Semantic?.Type is { } named && _binder.DeclarationOf(named) is { } declaration) _uses.Add(declaration.File);
        }
        else
        {
            L("var " + v + " = " + tag.NewExpression + ";");
        }

        foreach (var attribute in element.Attributes)
        {
            if (!(attribute is ArzLiteralAttribute literal)) continue;
            var statement = LiteralStatement(tag, v, literal);
            if (statement == null) continue;
            Map(literal.Offset);
            L(statement);
        }

        if (tag.Kind == ArzKind.Component)
        {
            EmitComponentContent(element, v, tag, ctx);
        }
        else if (element.Attributes.Any(attribute => attribute is ArzDirectiveAttribute { Kind: "template" }))
        {
            EmitRowTemplate(element, v, tag, ctx);
        }
        else if (element.Children.Count > 0)
        {
            if (tag.Kind == ArzKind.Leaf)
            {
                Warn("ARZ0009", "<" + element.Tag + "> 不能包含子内容", element.Children[0].Offset);
            }
            else
            {
                EmitElementContent(element, v, tag, ctx);
            }
        }

        foreach (var attribute in element.Attributes)
        {
            if (attribute is ArzBoundAttribute bound)
            {
                var statement = BoundStatement(tag, v, bound, ctx);
                if (statement == null) continue;
                Map(bound.Offset);
                L(statement);
            }
            else if (attribute is ArzEventAttribute evt)
            {
                EmitEvent(tag, v, evt);
            }
            else if (attribute is ArzBindAttribute bind)
            {
                EmitBind(tag, v, bind, ctx);
            }
            else if (attribute is ArzDirectiveAttribute { Kind: "ref" } reference)
            {
                Map(reference.Offset);
                L(U(reference.Value, reference.ValueOffset) + " = " + v + ";");
            }
            else if (attribute is ArzDirectiveAttribute { Kind: "autofocus" })
            {
                Map(attribute.Offset);
                L(Rt + ".ArazorRuntime.FocusWhenShown(" + v + ");");
            }
            else if (attribute is ArzDirectiveAttribute { Kind: "key" })
            {
                Warn("ARZ0002", "@key 只能写在 @foreach 循环体的根元素上", attribute.Offset);
            }
        }

        return v;
    }

    private string? LiteralStatement(TagInfo tag, string v, ArzLiteralAttribute literal)
    {
        if (tag.Resolved)
        {
            var member = _binder!.ResolveProperty(_file, tag.Semantic!, literal.Name, out var error);
            if (member == null)
            {
                Warn("ARZ0006", error ?? ("没有可设置的属性 '" + literal.Name + "'"), literal.Offset);
                return null;
            }
            if (member.IsClasses) return ClassStatements(v, literal.Value, literal.Offset);
            var value = _binder.ConvertLiteral(_file, member, literal.Value, out var conversionError);
            if (value == null)
            {
                Warn("ARZ0007", conversionError ?? ("无法转换 '" + literal.Value + "'"), literal.Offset);
                return null;
            }
            return Assign(v, member, value) + ";";
        }
        if (literal.Name == "Classes" && ClassStatements(v, literal.Value, literal.Offset) is { } classes) return classes;
        return SyntacticAssign(v, literal.Name, FallbackLiteral(literal.Name, literal.Value)) + ";";
    }

    /// <summary>Classes="a b": the collection is read-only, every name is appended.</summary>
    private string? ClassStatements(string v, string raw, int offset)
    {
        var names = raw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0 || names.Any(name => !ClassName.IsMatch(name)))
        {
            Warn("ARZ0007", "Classes 需要空格分隔的类名，例如 Classes=\"primary large\"（动态值写成 @(...)）", offset);
            return null;
        }
        return string.Join(" ", names.Select(name => v + ".Classes.Add(" + ArzCode.Str(name) + ");"));
    }

    private string? BoundStatement(TagInfo tag, string v, ArzBoundAttribute bound, Ctx ctx)
    {
        var tracked = Tracked(bound);
        if (tag.Resolved)
        {
            var member = _binder!.ResolveProperty(_file, tag.Semantic!, bound.Name, out var error);
            if (member == null)
            {
                Warn("ARZ0006", error ?? ("没有可设置的属性 '" + bound.Name + "'"), bound.Offset);
                return null;
            }
            // Classes="a @expr": the names are replaced on every change (a "a b" string or any sequence of names).
            if (member.IsClasses) return Effect(ctx, bound.Code, Rt + ".ArazorRuntime.SetClasses(" + v + ", " + tracked + ")");
            // Image sources may be a dynamic string path as well as an IImage/Bitmap value. The overload is
            // selected by the C# compiler, so unrelated expression types still fail as before.
            var value = _binder!.IsImageType(member.Type) && _binder.IsStringExpression(_file, bound.Code)
                ? Rt + ".ArazorRuntime.ToImageSource(" + tracked + ", typeof(" + _className + ").Assembly)"
                : ArzBinder.IsText(member) ? Rt + ".ArazorRuntime.ToText(" + tracked + ")" : tracked;
            return Effect(ctx, bound.Code, Assign(v, member, value));
        }
        var fallback = tag.Kind != ArzKind.Component && IsTextProperty(bound.Name) ? Rt + ".ArazorRuntime.ToText(" + tracked + ")" : tracked;
        return Effect(ctx, bound.Code, SyntacticAssign(v, bound.Name, fallback));
    }

    /// <summary>Property that receives a component callback: "Click" first, then "OnClick". Must be delegate-typed.</summary>
    private string? ResolveCallback(TagInfo tag, ArzEventAttribute evt, HandlerForm form, out string? error)
    {
        var withParameters = default(ArzMember?);
        foreach (var candidate in new[] { evt.Event, "On" + evt.Event })
        {
            var member = _binder!.ResolveProperty(_file, tag.Semantic!, candidate, out _);
            if (member == null || !(member.Type is INamedTypeSymbol { TypeKind: TypeKind.Delegate })) continue;
            if (form == HandlerForm.Statements && !ArzBinder.IsDelegateWith(member, 0))
            {
                withParameters ??= member; // kept for the error message if nothing else matches
                continue;
            }
            error = null;
            return candidate;
        }
        if (withParameters != null)
        {
            error = "回调 '" + withParameters.Name + "' 带参数，请用 Lambda 写处理程序：@on" + evt.Event + "=\"(e) => { ... }\"";
            return null;
        }
        error = "组件 '" + tag.Name + "' 没有回调属性 '" + evt.Event + "' 或 'On" + evt.Event +
                "'（在 @code 里声明：[Param] public Action? On" + evt.Event + " { get; set; }）";
        return null;
    }

    private void EmitEvent(TagInfo tag, string v, ArzEventAttribute evt)
    {
        var form = ClassifyHandler(evt.Handler);
        var handler = U(evt.Handler, evt.HandlerOffset);
        if (tag.Kind == ArzKind.Component)
        {
            var target = evt.Event;
            if (tag.Resolved)
            {
                var callback = ResolveCallback(tag, evt, form, out var error);
                if (callback == null)
                {
                    Warn("ARZ0006", error!, evt.Offset);
                    return;
                }
                target = callback;
            }

            Map(evt.Offset);
            L(form == HandlerForm.Statements
                ? v + "." + target + " = () => { " + handler + "; };"
                : v + "." + target + " = " + handler + ";");
            return;
        }

        if (tag.Resolved && _binder!.ResolveEvent(tag.Semantic!, evt.Event) == null)
        {
            Warn("ARZ0006", "类型 '" + tag.Name + "' 上没有事件 '" + evt.Event + "'", evt.Offset);
            return;
        }
        if (form == HandlerForm.Lambda && LambdaParameterCount(evt.Handler) > 2)
        {
            Warn("ARZ0002", "事件 Lambda 最多 2 个参数：(sender, args)、(args) 或 ()", evt.Offset);
        }
        Map(evt.Offset);
        L(v + "." + evt.Event + " += (__arzSender, __arzArgs) => " + Handler(handler, form) + ";");
    }

    private void EmitBind(TagInfo tag, string v, ArzBindAttribute bind, Ctx ctx)
    {
        string? property = bind.Property;
        var semantic = tag.Semantic;
        if (tag.Kind == ArzKind.Component)
        {
            Warn("ARZ0008", "组件上的 @bind 暂不支持：用 @属性=\"值\" 传值，用 @on回调 接收变更", bind.Offset);
            return;
        }
        if (property == null && !DefaultBindProperty.TryGetValue(tag.Name, out property))
        {
            Warn("ARZ0008", "<" + tag.Name + "> 没有默认绑定属性，请显式写出，例如 @bind-Text=\"Draft\"", bind.Offset);
            return;
        }
        if (bind.Target.Length == 0)
        {
            Warn("ARZ0008", "@bind 需要一个可赋值的目标表达式", bind.Offset);
            return;
        }

        ArzMember? member = null;
        if (tag.Resolved)
        {
            member = _binder!.ResolveProperty(_file, semantic!, property, out var error);
            if (member == null)
            {
                Warn("ARZ0006", error!, bind.Offset);
                return;
            }
        }

        // Change notification: the CLR "XxxChanged" event when the type has one, otherwise the Avalonia property itself.
        string? eventName = bind.EventOverride;
        if (eventName == null && (member == null || _binder!.ResolveEvent(semantic!, property + "Changed") != null)) eventName = property + "Changed";
        // …unless that event comes later than the property (TextBox.TextChanged), which would leave the state a pass
        // behind. An event asked for with @bind:event is taken as it is.
        if (bind.EventOverride == null && eventName != null && member?.PropertyKey is { } key && ChangedEventsPostedForLater.Contains(key)) eventName = null;
        if (eventName != null && tag.Resolved && _binder!.ResolveEvent(semantic!, eventName) == null)
        {
            Warn("ARZ0006", "类型 '" + tag.Name + "' 上没有事件 '" + eventName + "'", bind.Offset);
            return;
        }
        if (eventName == null && member?.PropertyKey == null)
        {
            Warn("ARZ0008", "属性 '" + property + "' 没有变更通知，无法双向绑定（可用 @bind:event 指定事件）", bind.Offset);
            return;
        }

        var nullableBoolean = member != null ? ArzBinder.IsNullableBoolean(member) : property == "IsChecked";
        var target = U(bind.Target, bind.TargetOffset);
        Map(bind.Offset);
        L(Effect(ctx, bind.Target, v + "." + property + " = " + target));
        Map(bind.Offset);
        var read = v + "." + property + (nullableBoolean ? " == true" : string.Empty);
        if (eventName != null)
        {
            L(v + "." + eventName + " += (__arzSender, __arzArgs) => { " + target + " = " + read + "; };");
        }
        else
        {
            L(v + ".PropertyChanged += (__arzSender, __arzArgs) => { if (__arzArgs.Property == " + member!.PropertyKey + ") { " + target + " = " + read + "; } };");
        }
    }

    private void EmitElementContent(ArzElement element, string v, TagInfo tag, Ctx ctx)
    {
        var property = tag.ContentProperty ?? (tag.Kind == ArzKind.Child ? "Child" : tag.Kind == ArzKind.Items ? "Items" : "Content");
        var inner = new Ctx
        {
            Scope = ctx.Scope,
            Item = ctx.Item,
            ItemVer = ctx.ItemVer,
            ListProperty = property,
            SingleContent = tag.Kind == ArzKind.Content || tag.Kind == ArzKind.Child,
        };
        Unmap();
        if (tag.Kind == ArzKind.Inlines || (tag.Kind == ArzKind.Text && HasInlineChildElements(element)))
        {
            EmitInlineChildren(element, v, ctx, tag.Kind == ArzKind.Text);
            return;
        }
        var list = Id("__l");
        switch (tag.Kind)
        {
            case ArzKind.Children:
                L("var " + list + " = " + Rt + ".ChildList.Of((global::Avalonia.Controls.Panel)" + v + ");");
                break;
            case ArzKind.Items:
                L("var " + list + " = " + Rt + ".ChildList.OfItems((global::System.Collections.IList)" + v + "." + property + ");");
                break;
            case ArzKind.Child:
                // The cast-based adapters cover the standard bases; anything else goes through property accessors.
                L(tag.Semantic != null && !tag.Semantic.ContentIsDecorator
                    ? "var " + list + " = " + SingleProperty(v, property, tag.Semantic.Type!.ToDisplayString(), false) + ";"
                    : "var " + list + " = " + Rt + ".ChildList.OfChild((global::Avalonia.Controls.Decorator)" + v + ");");
                break;
            case ArzKind.Content:
                L(tag.Semantic != null && !tag.Semantic.ContentIsContentControl
                    ? "var " + list + " = " + SingleProperty(v, property, tag.Semantic.Type!.ToDisplayString(), true) + ";"
                    : "var " + list + " = " + Rt + ".ChildList.OfContent((global::Avalonia.Controls.ContentControl)" + v + ");");
                break;
            default:
                break; // Text: assigned straight to the Text property.
        }
        inner.List = list;
        EmitUnits(element.Children, inner, v, PlacementOf(tag.Kind), tag.Kind == ArzKind.Text ? "Text" : property);
    }

    /// <summary>Whether any direct child is an Avalonia Inline object rather than a Control.</summary>
    private bool HasInlineChildElements(ArzElement element)
    {
        if (_binder == null) return false;
        foreach (var child in element.Children)
        {
            if (child is not ArzElement childElement) continue;
            var childTag = _binder.ResolveTag(_file, childElement.Tag);
            if (childTag.Type != null && _binder.IsInlineType(childTag.Type)) return true;
        }
        return false;
    }

    /// <summary>
    /// TextBlock-style inline content is not a Control list: each text segment becomes a Run and each inline
    /// element a native Avalonia Inline added to the host's Inlines collection. It is static content, not part
    /// of the Control slot/key system.
    /// </summary>
    private void EmitInlineChildren(ArzElement element, string v, Ctx ctx, bool textBlock)
    {
        foreach (var unit in Group(element.Children))
        {
            switch (unit)
            {
                case TextUnit text:
                {
                    var run = Id("__r");
                    Unmap();
                    L("var " + run + " = new global::Avalonia.Controls.Documents.Run();");
                    EmitText(run, "Text", text, ctx);
                    L(v + ".Inlines.Add(" + run + ");");
                    break;
                }
                case ElUnit elementUnit:
                {
                    var childTag = ResolveTag(elementUnit.El);
                    if (childTag.Semantic?.Type == null || !_binder!.IsInlineType(childTag.Semantic.Type))
                    {
                        Warn("ARZ0002",
                            "<" + elementUnit.El.Tag + "> 不能作为文本控件的内联内容；这里只接受 Run/Span/Bold/Italic/Underline/LineBreak",
                            elementUnit.Offset);
                        break;
                    }
                    var inline = EmitElement(elementUnit.El, ctx);
                    Unmap();
                    L(v + ".Inlines.Add(" + inline + ");");
                    break;
                }
                case BlockUnit block:
                    Warn("ARZ0002", "内联文本内容不支持 @if / @foreach；请改用文本表达式或普通控件内容", block.Offset);
                    break;
            }
        }
        if (textBlock && element.Attributes.Any(attribute => attribute.Name == "Text"))
        {
            Warn("ARZ0002", "TextBlock 的 Text 属性和内联子内容不能同时使用；请删除其中一个", element.Offset);
        }
    }

    private static string SingleProperty(string v, string property, string ownerType, bool objectContent)
        => Rt + ".ChildList.OfProperty(" + v + ", __arzOwner => (" + Ctrl + (objectContent ? "?" : string.Empty) + ")((" + ownerType + ")__arzOwner)." + property +
           ", (__arzOwner, __arzValue) => ((" + ownerType + ")__arzOwner)." + property + " = __arzValue)";

    /// <summary>
    /// <c>@template="item"</c> on an items control: its children are the root control of one row, made for each
    /// item that comes into view and released when it leaves (RowTemplate). The source of the items is handed
    /// along for its type, which is the type of the item of a row.
    /// </summary>
    private void EmitRowTemplate(ArzElement element, string v, TagInfo tag, Ctx ctx)
    {
        var template = element.Attributes.OfType<ArzDirectiveAttribute>().First(attribute => attribute.Kind == "template");
        var source = element.Attributes.OfType<ArzBoundAttribute>().FirstOrDefault(attribute => attribute.Name == "ItemsSource");
        var name = template.Value;

        if (tag.Kind != ArzKind.Items)
        {
            Warn("ARZ0002", "@template 只能写在 ItemsControl 类的控件上（ListBox、ItemsControl、TabControl…），它的子内容才是条目", template.Offset);
            return;
        }
        if (name.Length == 0 || !ArzLex.IsIdentStart(name[0]) || !name.Skip(1).All(ArzLex.IsIdentPart))
        {
            Warn("ARZ0002", "@template 的值是行数据的名字，应是一个标识符，例如 @template=\"item\"", template.Offset);
            name = "__row";
        }
        if (source == null)
        {
            Warn("ARZ0002", "写了 @template 的控件要有 ItemsSource=\"@表达式\"：条目从那里来，表达式的类型也是行数据的类型", template.Offset);
        }
        if (element.Attributes.Any(attribute => attribute.Name == "ItemTemplate"))
        {
            Warn("ARZ0002", "写了 @template 就不要再写 ItemTemplate：子内容已经是条目的模板", template.Offset);
        }

        // The template is the root control of one row, as the template of a component is the root of the component.
        var units = Group(element.Children);
        var root = units.Count == 1 && units[0] is ElUnit elementUnit ? elementUnit.El : null;
        if (root == null)
        {
            Warn("ARZ0002", "行模板必须有且只有一个根元素（把内容放进一个 StackPanel / Grid / Border 里）",
                units.Count > 0 ? units[0].Offset : template.Offset);
        }
        if (source == null || root == null) return;

        var templateVariable = Id("__t");
        var scope = Id("__s");
        var version = Id("__v");
        Unmap();
        L("var " + templateVariable + " = " + Rt + ".ArazorRuntime.ItemTemplate(" + ctx.Scope + ", " + v + ",");
        Map(source.Offset);
        L(FollowsItem(ctx, source.Code, Tracked(source)) + ",");
        Unmap();
        L("(" + scope + ", " + version + ", " + name + ") =>");
        L("{");
        var control = EmitElement(root, new Ctx { Scope = scope, Item = name, ItemVer = version });
        Unmap();
        L("return " + control + ";");
        L("});");
    }

    private void EmitComponentContent(ArzElement element, string v, TagInfo tag, Ctx ctx)
    {
        var named = new Dictionary<string, List<ArzNode>>(StringComparer.Ordinal);
        var children = new List<ArzNode>();
        foreach (var child in element.Children)
        {
            string? slotName = null;
            if (child is ArzElement childElement)
            {
                // Only read here, not taken out: what the document contains stays what the file says.
                foreach (var attribute in childElement.Attributes)
                {
                    if (attribute is ArzDirectiveAttribute { Kind: "slot" } slot) slotName = slot.Value;
                }
            }
            if (slotName == null)
            {
                children.Add(child);
            }
            else
            {
                if (!named.TryGetValue(slotName, out var list)) named[slotName] = list = new List<ArzNode>();
                list.Add(child);
            }
        }

        if (children.Count > 0)
        {
            if (tag.Resolved && _binder!.ResolveProperty(_file, tag.Semantic!, "ChildContent", out _) == null)
            {
                Warn("ARZ0006", "组件 '" + tag.Name + "' 没有可设置的属性 'ChildContent'：默认插槽需要 public Func<Control>? ChildContent { get; set; }",
                    children[0].Offset);
            }
            else
            {
                EmitSlotFactory(v, "ChildContent", AsksAgain(tag, "ChildContent"), children, ctx);
            }
        }
        foreach (var pair in named)
        {
            if (tag.Resolved && _binder!.ResolveProperty(_file, tag.Semantic!, pair.Key, out var error) == null)
            {
                Warn("ARZ0006", "组件 '" + tag.Name + "' 的插槽 @slot=\"" + pair.Key + "\" 没有对应属性：" + error, pair.Value[0].Offset);
                continue;
            }
            EmitSlotFactory(v, pair.Key, AsksAgain(tag, pair.Key), pair.Value, ctx);
        }
    }

    /// <summary>
    /// Whether a slot property of the component makes it ask for the content again once the property is set: a
    /// [Param] or a [State], which is kept in a signal. A plain property does not, and the runtime fills the slot in
    /// place where the component is built already (<see cref="ArazorComponent.__slot"/>).
    /// </summary>
    private bool AsksAgain(TagInfo tag, string property)
    {
        if (!tag.Resolved || _binder!.ResolveProperty(_file, tag.Semantic!, property, out _)?.Symbol is not { } symbol) return false;
        foreach (var attribute in symbol.GetAttributes())
        {
            var last = attribute.AttributeClass?.Name ?? "";
            if (last.EndsWith("Attribute", StringComparison.Ordinal)) last = last.Substring(0, last.Length - 9);
            if (last == "State" || last == "Param") return true;
        }
        return false;
    }

    /// <summary>
    /// Slot content becomes a control factory owned by a dedicated child scope of the parent. It goes in through the
    /// runtime (<see cref="ArazorComponent.__slot"/>) under the name of the slot: the child calls it later, when its view
    /// is built, and what was in the slot before — during a hot reload — is taken over then, and the new content put
    /// where that was.
    /// </summary>
    private void EmitSlotFactory(string v, string property, bool asksAgain, List<ArzNode> nodes, Ctx ctx)
    {
        var scope = Id("__s");
        var inner = new Ctx { Scope = scope, Item = ctx.Item, ItemVer = ctx.ItemVer };
        Unmap();
        L(v + "." + property + " = __slot(" + v + ", \"" + property + "\", " + (asksAgain ? "true" : "false") + ", () =>");
        L("{");
        L("var " + scope + " = " + ctx.Scope + ".CreateChild();");

        if (nodes.Count == 1 && nodes[0] is ArzElement single)
        {
            var control = EmitElement(single, inner);
            Unmap();
            L(scope + ".RunPending();");
            L("return " + control + ";");
        }
        else
        {
            var panel = Id("__c");
            var list = Id("__l");
            L("var " + panel + " = new global::Avalonia.Controls.Panel();");
            L("var " + list + " = " + Rt + ".ChildList.Of((global::Avalonia.Controls.Panel)" + panel + ");");
            inner.List = list;
            EmitUnits(nodes, inner, panel, Place.Children, "Children");
            Unmap();
            L(scope + ".RunPending();");
            L("return " + panel + ";");
        }
        L("});");
    }

    private static List<Unit> Group(List<ArzNode> nodes)
    {
        var units = new List<Unit>();
        TextUnit? text = null;
        foreach (var node in nodes)
        {
            if (node is ArzElement element)
            {
                text = null;
                units.Add(new ElUnit { El = element, Offset = node.Offset });
            }
            else if (node is ArzIf || node is ArzForeach)
            {
                text = null;
                units.Add(new BlockUnit { Node = node, Offset = node.Offset });
            }
            else if (node is ArzText literal)
            {
                if (text == null)
                {
                    text = new TextUnit { Offset = node.Offset };
                    units.Add(text);
                }
                text.Parts.Add(new ArzPart(false, literal.Value, node.Offset));
            }
            else if (node is ArzExpression expression)
            {
                if (text == null)
                {
                    text = new TextUnit { Offset = node.Offset };
                    units.Add(text);
                }
                text.Parts.Add(new ArzPart(true, expression.Code, node.Offset, expression.CodeOffset));
            }
        }
        return units;
    }

    private string NewNode(ref string? previous)
    {
        var node = Id("__n");
        Unmap();
        if (previous == null)
        {
            L("var " + node + " = new " + Rt + ".ChildNode();");
        }
        else
        {
            L("var " + node + " = new " + Rt + ".ChildNode { Prev = " + previous + " };");
            L(previous + ".Next = " + node + ";");
        }
        previous = node;
        return node;
    }

    private void AddTo(string parent, string control, Place place, Ctx ctx)
    {
        switch (place)
        {
            case Place.Children: L(parent + ".Children.Add(" + control + ");"); break;
            case Place.Items: L("((global::System.Collections.IList)" + parent + "." + ctx.ListProperty + ").Add(" + control + ");"); break;
            case Place.Root: L(ctx.Accum + ".Add(" + control + ");"); break;
        }
    }

    private void EmitText(string target, string property, TextUnit text, Ctx ctx)
    {
        if (text.IsStatic)
        {
            Map(text.Offset);
            L(target + "." + property + " = " + ArzCode.Str(text.StaticText) + ";");
            return;
        }
        Map(text.Parts[0].Offset);
        L(Effect(ctx, text.Expression, target + "." + property + " = " + Tracked(text)));
    }

    /// <summary>The expression of text with <c>@expressions</c> in it, each one marked with where it was written.</summary>
    private string Tracked(TextUnit text) => Concat(text.Parts);

    private void EmitUnits(List<ArzNode> nodes, Ctx ctx, string parent, Place place, string property)
    {
        var units = Group(nodes);
        string? previous = null;
        for (var i = 0; i < units.Count; i++)
        {
            var unit = units[i];
            switch (place)
            {
                case Place.Children:
                case Place.Items:
                case Place.Root:
                    EmitIntoList(unit, ctx, parent, place, ref previous);
                    break;

                case Place.Child:
                case Place.Content:
                    if (i > 0)
                    {
                        Warn("ARZ0002", "该控件只能包含一个子内容，多余的内容已被忽略", unit.Offset);
                        break;
                    }
                    EmitIntoSingle(unit, ctx, parent, property, place == Place.Content);
                    break;

                case Place.Text:
                    if (unit is TextUnit text) EmitText(parent, property, text, ctx);
                    else Warn("ARZ0002", "该控件只能包含文本和 @表达式", unit.Offset);
                    break;
            }
        }
    }

    private void EmitIntoList(Unit unit, Ctx ctx, string parent, Place place, ref string? previous)
    {
        var text = unit as TextUnit;
        if (unit is ElUnit elementUnit)
        {
            var node = NewNode(ref previous);
            var control = EmitElement(elementUnit.El, ctx);
            Unmap();
            L(node + ".Bind(" + control + ");");
            AddTo(parent, control, place, ctx);
        }
        else if (unit is BlockUnit block)
        {
            var node = NewNode(ref previous);
            EmitBlock(block.Node, ctx, node);
        }
        else if (text != null && text.IsSingleExpr)
        {
            var node = NewNode(ref previous);
            var host = Id("__c");
            L("var " + host + " = new " + Rt + ".ArazorHost();");
            L(node + ".Bind(" + host + ");");
            AddTo(parent, host, place, ctx);
            Map(text.Parts[0].Offset);
            L(Effect(ctx, text.Expression, host + ".Child = " + Rt + ".ArazorRuntime.ToControl(" + Tracked(text) + ")"));
        }
        else if (text != null)
        {
            var node = NewNode(ref previous);
            var control = Id("__c");
            L("var " + control + " = new global::Avalonia.Controls.TextBlock();");
            L(node + ".Bind(" + control + ");");
            AddTo(parent, control, place, ctx);
            EmitText(control, "Text", text, ctx);
        }
    }

    private void EmitIntoSingle(Unit unit, Ctx ctx, string parent, string property, bool stringsAllowed)
    {
        var text = unit as TextUnit;
        if (unit is ElUnit elementUnit)
        {
            var control = EmitElement(elementUnit.El, ctx);
            Unmap();
            L(parent + "." + property + " = " + control + ";");
        }
        else if (unit is BlockUnit blockUnit)
        {
            string? previous = null;
            var node = NewNode(ref previous);
            EmitBlock(blockUnit.Node, ctx, node);
        }
        else if (text != null && text.IsSingleExpr)
        {
            Map(text.Parts[0].Offset);
            L(Effect(ctx, text.Expression, parent + "." + property + " = " + Rt + ".ArazorRuntime.ToControl(" + Tracked(text) + ")"));
        }
        else if (text != null && stringsAllowed)
        {
            EmitText(parent, property, text, ctx);
        }
        else if (text != null)
        {
            var control = Id("__c");
            L("var " + control + " = new global::Avalonia.Controls.TextBlock();");
            EmitText(control, "Text", text, ctx);
            Unmap();
            L(parent + "." + property + " = " + control + ";");
        }
    }

    private void EmitBlock(ArzNode node, Ctx ctx, string childNode)
    {
        if (node is ArzIf ifNode) EmitIf(ifNode, ctx, childNode);
        else if (node is ArzForeach foreachNode) EmitForeach(foreachNode, ctx, childNode);
    }

    private void EmitIf(ArzIf node, Ctx ctx, string childNode)
    {
        if (ctx.SingleContent)
        {
            foreach (var branch in node.Branches)
            {
                if (Group(branch.Children).Count(unit => !(unit is TextUnit)) > 1)
                {
                    Warn("ARZ0002", "该控件只能包含一个子内容：这个 @if 分支里有多个根元素，请包一层 StackPanel", branch.Offset);
                }
            }
        }

        var slot = Id("__b");
        Unmap();
        L("var " + slot + " = new " + Rt + ".IfSlot(" + ctx.Scope + ", " + ctx.List + ", " + childNode + ",");
        for (var i = 0; i < node.Branches.Count; i++)
        {
            var branch = node.Branches[i];
            var scope = Id("__s");
            var accum = Id("__r");
            Map(branch.Offset);
            var when = branch.Condition == null ? "null" : FollowsItem(ctx, branch.Condition, Tracked(node, branch));
            L("new " + Rt + ".IfSlot.Branch(" + when + ", " + scope + " =>");
            Unmap();
            L("{");
            L("var " + accum + " = new global::System.Collections.Generic.List<" + Ctrl + ">();");
            var inner = new Ctx { Scope = scope, List = ctx.List, Accum = accum, Item = ctx.Item, ItemVer = ctx.ItemVer };
            EmitUnits(branch.Children, inner, string.Empty, Place.Root, string.Empty);
            Unmap();
            L("return " + accum + ".ToArray();");
            L(i == node.Branches.Count - 1 ? "})" : "}),");
        }
        L(");");
    }

    private void EmitForeach(ArzForeach node, Ctx ctx, string childNode)
    {
        if (ctx.SingleContent)
        {
            Warn("ARZ0002", "@foreach 不能直接放在只接受一个子内容的控件里（只会剩下最后一行），请包一层 StackPanel", node.Offset);
        }

        var slot = Id("__b");
        var scope = Id("__s");
        var version = Id("__v");
        var accum = Id("__r");
        Unmap();
        L("var " + slot + " = " + Rt + ".Slots.ForEach(" + ctx.Scope + ", " + ctx.List + ", " + childNode + ",");
        Map(node.Offset);
        L(FollowsItem(ctx, node.ItemsCode, U(node.ItemsCode, node.ItemsOffset)) + ",");
        Unmap();
        L("(" + scope + ", " + version + ", " + node.ItemName + ") =>");
        L("{");
        L("var " + accum + " = new global::System.Collections.Generic.List<" + Ctrl + ">();");
        var inner = new Ctx { Scope = scope, List = ctx.List, Accum = accum, Item = node.ItemName, ItemVer = version };
        EmitUnits(node.Children, inner, string.Empty, Place.Root, string.Empty);
        Unmap();
        L("return " + accum + ".ToArray();");
        L("},");
        if (node.KeyCode != null)
        {
            Map(node.Offset);
            L(node.ItemName + " => (" + U(node.KeyCode, node.KeyOffset) + "));");
        }
        else
        {
            L("null);");
        }
    }
}
