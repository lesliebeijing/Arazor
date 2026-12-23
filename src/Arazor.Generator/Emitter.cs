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

/// <summary>How the children of an element are placed.</summary>
internal enum Place { Root, Children, Items, Content, Child, Text }

/// <summary>Emits the partial class for one .arazor file.</summary>
internal sealed class Emitter
{
    private const string Rt = "global::Arazor.Runtime";

    /// <summary>The control type of the target (<see cref="ArzTarget.Control"/>), as generated code writes it.</summary>
    private static readonly string Ctrl = ArzTarget.Global(ArzTarget.Control);
    private const string WrapperPrefix = "class __ArazorWrapper__\n{\n";

    /// <summary>Every [State] / [Param] member named X is backed by a private signal with this prefix.</summary>
    private const string SignalPrefix = "__sig_";

    private static readonly Regex Numeric = new Regex(@"^[+-]?\d+(\.\d+)?$", RegexOptions.Compiled);
    private static readonly Regex IdentifierChain = new Regex(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$", RegexOptions.Compiled);
    private static readonly Regex ClassName = new Regex(@"^[A-Za-z0-9_-]+$", RegexOptions.Compiled);
    private static readonly CSharpParseOptions ExpressionOptions = new CSharpParseOptions(LanguageVersion.Latest);

    // The tables of the syntactic fallbacks (where the children of a well-known control go, what @bind binds on it
    // by default, …) are the target's: they are in ArzTarget, the one place that names the UI framework.

    private enum HandlerForm { Lambda, MethodGroup, Statements }

    /// <summary>An empty method of the declaration class, whose body is the context an expression of the markup is read in.</summary>
    internal const string ScopeMethod = "private void __arzScope() {";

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

        /// <summary>Set when the tag type was resolved and is neither a control nor a component: nothing of the element is emitted.</summary>
        public NotControlKind? NotControl;

        /// <summary>True of a use of a component whose type arguments cannot be told (said by <see cref="ResolveTag"/>): nothing more of the element is emitted.</summary>
        public bool Broken;
    }

    /// <summary>What a tag is that cannot be in a view (ARZ0013).</summary>
    private enum NotControlKind { Store, Other }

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

    /// <summary>How an <c>[Effect]</c> method is registered with the scope: said by what it returns, and whether it takes a token.</summary>
    private enum EffectForm { Plain, Teardown, Async, AsyncToken, AsyncValueTask, AsyncValueTaskToken }

    private readonly List<(string Name, int Offset, EffectForm Form)> _effects = new List<(string Name, int Offset, EffectForm Form)>();

    /// <summary>The [Provide] members: their names and types, as written.</summary>
    private readonly List<(string Name, string Type)> _provides = new();

    /// <summary>The [Context] members: their names and types as written, and whether one is optional (its type is nullable).</summary>
    private readonly List<(string Name, string Type, bool Optional, int Offset)> _contexts = new();

    /// <summary>The [Shortcut] methods: how each is handed to the runtime, and the gesture as code.</summary>
    private readonly List<(string Method, string Gesture)> _shortcuts = new();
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
    /// <c>Position</c> is where an expression of the markup is read: the body of <see cref="ScopeMethod"/>, a method of the
    /// class, so that it is read as the code of a method reads it. Between the members it is not: there a member on its own
    /// is no <c>this.Member</c> to an operator, and <c>Tone + "80"</c> has no type.
    /// </summary>
    public ArzDeclaration BuildDeclarations()
    {
        _mapping = false;
        _sb.Clear();
        AppendClassHead();
        L(ScopeMethod);
        var position = _sb.Length;
        L("}");
        if (_doc.IsStyleSheet) L("protected override void Fill() { }");
        else
        {
            EmitMembers();
            if (!_doc.IsStore)
            {
                L("");
                L("protected override " + Ctrl + " Build() => throw new global::System.NotSupportedException();");
            }
        }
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
        _provides.Clear();
        _contexts.Clear();
        _shortcuts.Clear();
        _fragments.Clear();
        _uses.Clear();
        _codeBroken = false;
        _sb.Clear();
        SayDirectives();
        AppendClassHead();
        if (_doc.IsStyleSheet) EmitStyleSheet();
        else
        {
            EmitMembers();
            if (_doc.IsStore) EmitStoreEffects();
            else
            {
                EmitBuild();
                EmitProvides();
            }
        }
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
        if (_doc.IsStore)
        {
            // A store has no view, so nothing of it is built again under hot reload: it is patched like any other class,
            // and its state stays where it is. It is no new type, and carries no version.
            _sb.Append(_doc.Accessibility).Append(" partial class ").Append(_className);
            AppendTypeParameters();
            AppendBaseList(Rt + ".ArazorStore");
            _sb.Append("{\n");
            return;
        }
        // Under hot reload a changed component is not patched but becomes a new type: what is left of the old one keeps working
        // while its view is taken apart. The version is what makes every component that contains this one a new type too, so that
        // its new code builds the new one; the compiler of this run fills it in (ArzCompiler.Run). The same goes for a style sheet:
        // the new type is what the instance in its host is filled from. Not so a component with type parameters: .NET's
        // hot reload cannot write the update of a generic type that has the attribute (dotnet watch dies of a stack overflow
        // on the first change to the file), and patching one in place it gets wrong after a few changes (the assembly update
        // is refused, and nothing more is applied to the process). So that one is left without the attribute, with its
        // version: the changed constant is what makes .NET ask for the app to be restarted, once per change, and no more.
        if (!IsGenericComponent) _sb.Append("[global::System.Runtime.CompilerServices.CreateNewOnMetadataUpdate]\n");
        _sb.Append(_doc.Accessibility).Append(_doc.IsStyleSheet ? " sealed class " : " partial class ").Append(_className);
        AppendTypeParameters();
        AppendBaseList(Rt + (_doc.IsStyleSheet ? ".StyleSheet" : ".ArazorComponent"));
        _sb.Append("{\n");
        L(VersionPlace);
        // A file that does not parse is said so of its class, for the runtime (HotReload): such a version has nothing of
        // its own, and what the instance before it kept waits for the version that has room for it again, so that a
        // typo costs no state.
        if (_doc.Root == null && !_doc.IsStyleSheet) L("private const bool __arzUnparsed = true;");
    }

    /// <summary>
    /// The base list of the class, each on a line of its own where it is the file's own text: what <c>@inherits</c> names
    /// (<see cref="ArzDocument.Inherits"/>), else <paramref name="own"/>; then what each <c>@implements</c> names. Written as
    /// the user wrote it, on the map: a name of the file's is where the compiler's word about it is shown.
    /// </summary>
    private void AppendBaseList(string own)
    {
        _sb.Append(" : ");
        if (_doc.Inherits is { } inherits) WrittenOnItsOwnLine(inherits.Type, inherits.Offset);
        else _sb.Append(own);
        foreach (var (type, offset) in _doc.Implements)
        {
            _sb.Append(",");
            WrittenOnItsOwnLine(type, offset);
        }
        _sb.Append('\n');
        foreach (var constraint in _doc.TypeConstraints) WrittenOnItsOwnLine(constraint.Text, constraint.Offset);
    }

    /// <summary>
    /// A component with type parameters (<c>@typeparam</c>): under hot reload it is not made a new type, for the reason
    /// said where its class begins.
    /// </summary>
    private bool IsGenericComponent => !_doc.IsStyleSheet && _doc.TypeParameters.Count > 0;

    /// <summary>
    /// The type parameters of the class (<c>@typeparam</c>), each on a line of its own where it was written: a type
    /// parameter is declared by its name, and the compiler's word about one is shown where it is.
    /// </summary>
    private void AppendTypeParameters()
    {
        if (_doc.TypeParameters.Count == 0) return;
        _sb.Append('<');
        for (var i = 0; i < _doc.TypeParameters.Count; i++)
        {
            if (i > 0) _sb.Append(", ");
            WrittenOnItsOwnLine(_doc.TypeParameters[i].Name, _doc.TypeParameters[i].Offset);
        }
        _sb.Append(">\n");
    }

    private void WrittenOnItsOwnLine(string type, int offset)
    {
        _sb.Append('\n');
        Map(offset);
        Verbatim(type, offset);
        // Back to the generated file on the next line: what follows (a ",", "{") is not of the .arazor file.
        _sb.Append('\n');
        Unmap();
    }

    /// <summary>
    /// What <c>@inherits</c> and <c>@implements</c> name, asked of the types where there are any (<see cref="Build"/>):
    /// said at the name, as what is wrong with it.
    /// </summary>
    private void SayDirectives()
    {
        if (_doc.Inherits is { } inherits)
        {
            // A style sheet's class is made as a StyleSheet, and as nothing else; anywhere else the types are asked.
            if (_doc.IsStyleSheet)
                Warn("ARZ0002", "@inherits " + inherits.Type + "：@inherits 不能写在样式表里：样式表的类是 StyleSheet", inherits.Offset);
            else if (_binder?.BaseOf(_file, inherits.Type, _doc.IsStore ? _binder.StoreBase : _binder.ComponentBase, _doc.IsStore ? "store" : "组件") is { Error: { } error } asked)
                Warn(asked.Type == null ? "ARZ0005" : "ARZ0002", "@inherits " + inherits.Type + "：" + error, inherits.Offset);
        }
        foreach (var (type, offset) in _doc.Implements)
        {
            if (_binder?.InterfaceOf(_file, type) is { Error: { } error } asked)
                Warn(asked.Type == null ? "ARZ0005" : "ARZ0002", "@implements " + type + "：" + error, offset);
        }
        foreach (var (name, offset) in _doc.TypeParameters)
            if (_doc.IsStyleSheet)
                Warn("ARZ0002", "@typeparam " + name + "：@typeparam 不能写在样式表里：样式表的类是 StyleSheet", offset);
    }

    /// <summary>
    /// The namespaces in scope for the C# of a template: those every file sees, in the order they are written, then
    /// those of the file's <c>@using</c> directives, each once. What a tag name can be is looked up among them.
    /// </summary>
    internal static List<string> UsingsOf(ArzDocument document)
    {
        var usings = new List<string>(ArzTarget.Usings);
        foreach (var directive in document.Usings)
        {
            var text = directive;
            if (text.EndsWith(";")) text = text.Substring(0, text.Length - 1).Trim();
            if (!usings.Contains(text)) usings.Add(text);
        }
        return usings;
    }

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

    /// <summary>
    /// Said of a name the tag's type does not have (<c>ARZ0006</c>): a fix for each name it does have that is near
    /// enough in spelling to be the one meant — a typo, another case — the nearest first, three at most.
    /// </summary>
    private void WarnUnknownName(string message, TagInfo tag, ArzAttribute attribute)
    {
        if (tag.Resolved && attribute.Name.IndexOf('.') < 0 && !attribute.Name.StartsWith("@", StringComparison.Ordinal)
            && NearNames(attribute.Name, _binder!.SettableProperties(_file, tag.Semantic!).Select(member => member.Name)) is { } near)
            _diagnostics.Add(new ArzDiagnostic("ARZ0006", message, attribute.Offset, fixes: near.Select(name => new ArzFix("改成 " + name, new ArzEdit(attribute.Offset, attribute.Name.Length, name))).ToArray()));
        else Warn("ARZ0006", message, attribute.Offset);
    }

    /// <summary>
    /// The names near enough to <paramref name="written"/> to be what was meant: differing in case alone, or by a few
    /// characters (a third of the length, two at least). The nearest first, then alphabetically; three at most.
    /// </summary>
    private static string[]? NearNames(string written, IEnumerable<string> names)
    {
        var most = Math.Max(2, written.Length / 3);
        var near = names.Select(name => (Name: name, Distance: EditDistance(written, name)))
            .Where(one => one.Distance <= most)
            .OrderBy(one => one.Distance).ThenBy(one => one.Name, StringComparer.Ordinal)
            .Take(3).Select(one => one.Name).ToArray();
        return near.Length == 0 ? null : near;
    }

    /// <summary>How many single characters would turn one into the other (insertions, deletions and changes counted).</summary>
    private static int EditDistance(string a, string b)
    {
        var row = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) row[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var above = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                diagonal = above;
            }
        }
        return row[b.Length];
    }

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

    /// <summary>The attribute that says what the member is: the first of the four that is on it, as written.</summary>
    private static string AttributeKind(MemberDeclarationSyntax member)
    {
        foreach (var list in member.AttributeLists)
        {
            foreach (var attribute in list.Attributes)
            {
                var kind = ArazorAttributeKind(attribute);
                if (kind is "State" or "Param" or "Derived" or "Effect") return kind;
            }
        }
        return string.Empty;
    }

    /// <summary>
    /// The attributes on the member that say what else it is for the view: <c>[Provide]</c> (offered to what lies
    /// inside), <c>[Context]</c> (taken from what lies around), <c>[Shortcut]</c> (run on a key of the window).
    /// </summary>
    private static string[] ViewAttributes(MemberDeclarationSyntax member)
    {
        var found = new List<string>();
        foreach (var list in member.AttributeLists)
        {
            foreach (var attribute in list.Attributes)
            {
                var kind = ArazorAttributeKind(attribute);
                if (kind is "Provide" or "Context" or "Shortcut" && !found.Contains(kind)) found.Add(kind);
            }
        }
        return found.ToArray();
    }

    private static string ArazorAttributeKind(AttributeSyntax attribute)
    {
        var name = attribute.Name.ToString();
        var last = name.Substring(name.LastIndexOf('.') + 1);
        if (last.EndsWith("Attribute", StringComparison.Ordinal)) last = last.Substring(0, last.Length - 9);
        return last is "State" or "Param" or "Derived" or "Effect" or "Provide" or "Context" or "Shortcut" ? last : string.Empty;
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

    /// <summary>
    /// Where the member's own first token is (its attributes included). What is said of a member is said on its line:
    /// the offset its text is written from begins earlier, at the end of what stands before it.
    /// </summary>
    private int MemberStart(SyntaxNode member) => _doc.CodeOffset + member.SpanStart - WrapperPrefix.Length;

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
            // [Provide], [Context] and [Shortcut] are about where a component is in a view. A store is in none.
            var forView = ViewAttributes(member);
            if (_doc.IsStore && forView.Length > 0)
            {
                Warn("ARZ0004", string.Join("、", forView.Select(Named)) + " 只属于组件：store 没有视图，不在控件树里", MemberStart(member));
                forView = Array.Empty<string>();
            }
            // [Context] alone makes the member state, whose first value comes from what lies around (EmitContext).
            var context = forView.Contains("Context") && AttributeKind(member).Length == 0;
            switch (AttributeKind(member))
            {
                case "State": EmitState(member); break;
                case "Param":
                    // A parameter is what the parent that wrote the tag assigns; a store has no tag.
                    if (_doc.IsStore)
                    {
                        Warn("ARZ0004", "[Param] 只属于组件（它是父级在标记里赋的值）；store 里用 [State]", MemberStart(member));
                        EmitSignalProperty(member, "[State]");
                    }
                    else EmitSignalProperty(member, "[Param]");
                    break;
                case "Derived": EmitDerived(member); break;
                case "Effect": EmitEffectMethod(member); break;
                default:
                    if (context) EmitContext(member);
                    else EmitVerbatim(member);
                    break;
            }
            foreach (var attribute in forView)
            {
                if (attribute == "Provide") EmitProvide(member);
                else if (attribute == "Shortcut") EmitShortcut(member);
                else if (AttributeKind(member).Length > 0)
                    Warn("ARZ0004", "[Context] 不和 [State] / [Param] / [Derived] / [Effect] 同写：它自己就是状态", MemberStart(member));
            }
        }
    }

    // --- [Provide], [Context], [Shortcut]: where a component is in a view, and in the window ---

    /// <summary>
    /// [Context] on a field or an auto-property: state as any other, whose first value is what the components around
    /// offer (<see cref="EmitContexts"/>). The type as it is written says whether one has to: a nullable one may stay null.
    /// </summary>
    private void EmitContext(MemberDeclarationSyntax member)
    {
        var type = TypeOf(member);
        var made = member is PropertyDeclarationSyntax ? EmitSignalProperty(member, "[Context]") : EmitState(member, "[Context]");
        if (!made) return;
        var identifier = member is PropertyDeclarationSyntax property ? property.Identifier : ((FieldDeclarationSyntax)member).Declaration.Variables[0].Identifier;
        _contexts.Add((NameOf(member), type, IsNullableReference(type), At(identifier)));
    }

    /// <summary>[Provide]: the member as it is — a state, a parameter, a plain field or property — is what <see cref="EmitProvides"/> hands down.</summary>
    private void EmitProvide(MemberDeclarationSyntax member)
    {
        var type = TypeOf(member);
        if (NameOf(member).Length == 0 || type.Length == 0 || member.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)) ||
            (member is FieldDeclarationSyntax field && field.Declaration.Variables.Count != 1))
        {
            Warn("ARZ0004", "[Provide] 要用于单个实例字段或属性：交给里面的是这个成员的值", MemberStart(member));
            return;
        }
        // What is asked for is the type without the "?": a nullable one offers what it is when it has a value.
        _provides.Add((NameOf(member), IsNullableReference(type) ? type.TrimEnd('?') : type));
    }

    /// <summary>
    /// [Shortcut] on a method that takes nothing and returns nothing or a Task: it runs when the gesture is pressed
    /// in the window. The gesture is read here, at compile time, into a key and its modifiers: nothing is parsed at
    /// run time, which keeps it clear of reflection under NativeAOT.
    /// </summary>
    private void EmitShortcut(MemberDeclarationSyntax member)
    {
        const string shape = "[Shortcut] 要用于无参数、返回 void / Task / ValueTask 的方法（[Shortcut(\"Ctrl+S\")] void Save() { ... }）";
        if (member is not MethodDeclarationSyntax method || method.ParameterList.Parameters.Count > 0 ||
            Plain(method.ReturnType.ToString()) is not ("void" or "Task" or "ValueTask"))
        {
            Warn("ARZ0004", shape, MemberStart(member));
            return;
        }
        var name = U(method.Identifier.ValueText, At(method.Identifier));
        var asynchronous = Plain(method.ReturnType.ToString()) != "void";
        // Every gesture the method carries: what each platform binds ("Ctrl+Z" here, "Meta+Z" there) is several on one method.
        foreach (var list in member.AttributeLists)
        {
            foreach (var attribute in list.Attributes)
            {
                if (ArazorAttributeKind(attribute) != "Shortcut") continue;
                if (attribute.ArgumentList?.Arguments.FirstOrDefault()?.Expression is not LiteralExpressionSyntax literal)
                {
                    Warn("ARZ0007", "[Shortcut] 的手势要写成字符串字面量（\"Ctrl+S\"）", At(attribute));
                    return;
                }
                if (Gesture(literal.Token.ValueText, At(literal)) is not { } gesture) return; // said of where it is written
                _shortcuts.Add((asynchronous
                    ? "(global::System.Func<global::System.Threading.Tasks.Task>)(async () => await " + name + "())"
                    : name, gesture));
            }
        }
    }

    /// <summary>"Ctrl+Shift+K" as what the target's key gesture is made of, or null where it does not read (ARZ0007).</summary>
    private string? Gesture(string text, int offset)
    {
        var parts = text.Split('+');
        var modifiers = new List<string>();
        for (var i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].Trim().ToLowerInvariant())
            {
                case "ctrl": case "control": modifiers.Add("Control"); break;
                case "shift": modifiers.Add("Shift"); break;
                case "alt": modifiers.Add("Alt"); break;
                case "meta": case "cmd": case "command": case "super": case "win": case "windows": modifiers.Add("Meta"); break;
                default:
                    Warn("ARZ0007", "[Shortcut] 的手势 \"" + text + "\" 里 \"" + parts[i].Trim() + "\" 不是修饰键（Ctrl、Shift、Alt、Meta）", offset);
                    return null;
            }
        }
        var key = parts[parts.Length - 1].Trim();
        // The key as the enum names it ("s" is "S"); null where there is no such key, said with what comes to mind.
        var named = _binder == null ? key : _binder.KeyNameOf(_file, key);
        if (key.Length == 0 || named == null)
        {
            Warn("ARZ0007", "[Shortcut] 的手势 \"" + text + "\" 里 \"" + key + "\" 不是按键名（S、F5、Delete、Escape、Return …）", offset);
            return null;
        }
        var keyType = ArzTarget.Global(ArzTarget.Key);
        var modifierType = ArzTarget.Global(ArzTarget.KeyModifiers);
        return "new " + ArzTarget.Global(ArzTarget.KeyGesture) + "(" + keyType + "." + named +
               (modifiers.Count == 0 ? "" : ", " + modifierType + "." + string.Join(" | " + modifierType + ".", modifiers)) + ")";
    }

    /// <summary>
    /// What the component offers to what lies inside it (<c>[Provide]</c>): for each type, the member's value as it is
    /// now. Asked by <c>ArazorRuntime.ContextOf</c> when a component inside is built.
    /// </summary>
    private void EmitProvides()
    {
        if (_provides.Count == 0) return;
        Unmap();
        L("");
        // "protected" here even where the base member is protected internal: that is how another assembly overrides one.
        L("protected override bool __provides(global::System.Type type, out object? value)");
        L("{");
        foreach (var (name, type) in _provides) L("if (type == typeof(" + type + ")) { value = " + name + "; return true; }");
        L("value = null;");
        L("return false;");
        L("}");
    }

    /// <summary>
    /// What the components around offer the <c>[Context]</c> members (<c>[Provide]</c>): asked once at the start of the
    /// build for the first value of each, and followed from then on. An effect asks again: what it reads is the offering
    /// component's member as it is then, and where that is state and is written — another instance is handed down — the
    /// effect runs again and what was taken changes with it. The same value is not written again, and what the component
    /// wrote into the member itself stays until another one is offered.
    /// </summary>
    private void EmitContexts()
    {
        foreach (var (name, type, optional, offset) in _contexts)
        {
            // typeof takes the type without its "?"; the cast back to it keeps it.
            var take = Rt + ".ArazorRuntime.ContextOf(this, typeof(" + (optional ? type.TrimEnd('?') : type) + "), " + (optional ? "false" : "true") + ")";
            var signal = SignalPrefix + name;
            if (optional) L("if (" + take + " is { } __ctx) " + signal + ".Value = (" + type + ")__ctx;");
            else L(signal + ".Value = (" + type + ")" + take + "!;");
            // Peek: what the member has is not read as a dependency — the effect follows what is offered, and a value the
            // component wrote itself is kept until another one is offered.
            L("__s0.Effect(() => { var __now = " + take + "; if (!global::System.Object.Equals(" + signal + ".Peek(), __now)) " + signal + ".Value = (" + type + ")" + (optional ? "__now" : "__now!") + "; }, "
                + SaidMember(name, offset) + ");");
        }
    }

    private static string NameOf(MemberDeclarationSyntax member) => member switch
    {
        FieldDeclarationSyntax field => field.Declaration.Variables.Count == 1 ? field.Declaration.Variables[0].Identifier.ValueText : string.Empty,
        PropertyDeclarationSyntax property => property.Identifier.ValueText,
        _ => string.Empty,
    };

    private static string TypeOf(MemberDeclarationSyntax member) => member switch
    {
        FieldDeclarationSyntax field => field.Declaration.Type.ToString(),
        PropertyDeclarationSyntax property => property.Type.ToString(),
        _ => string.Empty,
    };

    /// <summary>
    /// Whether a type as it is written is a nullable reference type, as the compiler sees it where the file's code
    /// is; without types to ask, by how it is written (not one of the value types the language names).
    /// </summary>
    private bool IsNullableReference(string type)
        => _binder != null ? _binder.IsNullableReference(_file, type) : type.EndsWith("?", StringComparison.Ordinal) && !IsValueTypeKeyword(type);

    private static bool IsValueTypeKeyword(string type) => type.TrimEnd('?') is "bool" or "byte" or "sbyte" or "char" or "decimal" or "double" or "float" or "int" or "uint"
        or "long" or "ulong" or "short" or "ushort" or "nint" or "nuint";

    private static string Named(string kind) => "[" + kind + "]";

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
    private bool EmitState(MemberDeclarationSyntax member, string attributeName = "[State]")
    {
        if (member is PropertyDeclarationSyntax) return EmitSignalProperty(member, attributeName);
        if (!(member is FieldDeclarationSyntax field) || field.Declaration.Variables.Count != 1)
        {
            Warn("ARZ0004", attributeName + " 必须用于单个实例字段（private string _name）或自动属性", MemberStart(member));
            EmitVerbatim(member);
            return false;
        }
        if (field.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword) || m.IsKind(SyntaxKind.ConstKeyword)))
        {
            Warn("ARZ0004", attributeName + " 不能用于 static / const 字段（信号属于组件实例）", MemberStart(member));
            EmitVerbatim(member);
            return false;
        }
        var typeSyntax = field.Declaration.Type;
        if (typeSyntax is IdentifierNameSyntax { IsVar: true })
        {
            Warn("ARZ0004", attributeName + " 字段需要显式类型（Signal<T> 要知道 T），例如 private int _count = 0;", MemberStart(member));
            EmitVerbatim(member);
            return false;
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
        L(access + " readonly " + Rt + ".Signal<" + typeHere + "> " + signal + " = new(" + initializerHere + ", " + SaidMember(name, At(variable.Identifier)) + ");");
        L(attributes.Length > 0 ? attributes + " " : string.Empty);
        L(access + " " + typeHere + " " + nameHere + " { get => " + signal + ".Value;" + (readOnly ? string.Empty : " set => " + signal + ".Value = value;") + " }");
        return true;
    }

    /// <summary>[State] / [Param] / [Context] on an auto-property: same name and accessibility, backed by a signal.</summary>
    private bool EmitSignalProperty(MemberDeclarationSyntax member, string attributeName)
    {
        var property = (PropertyDeclarationSyntax)member;
        var accessors = property.AccessorList;
        var isAuto = property.ExpressionBody == null && accessors != null
                     && accessors.Accessors.Any(a => a.Keyword.IsKind(SyntaxKind.GetKeyword))
                     && accessors.Accessors.All(a => a.Body == null && a.ExpressionBody == null);
        if (!isAuto)
        {
            Warn("ARZ0004", attributeName + " 只能用于自动属性（{ get; set; }）", MemberStart(member));
            EmitVerbatim(member);
            return false;
        }
        if (property.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)))
        {
            Warn("ARZ0004", attributeName + " 不能用于 static 属性（信号属于组件实例）", MemberStart(member));
            EmitVerbatim(member);
            return false;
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
        L("private readonly " + Rt + ".Signal<" + typeHere + "> " + signal + " = new(" + initializerHere + ", " + SaidMember(name, At(property.Identifier)) + ");");

        var getModifiers = KeepModifiers(get.Modifiers);
        var text = (attributes.Length > 0 ? attributes + " " : string.Empty) + modifiers + " " + typeHere + " " + nameHere +
                   " { " + (getModifiers.Length > 0 ? getModifiers + " " : string.Empty) + "get => " + signal + ".Value;";
        if (set != null)
        {
            var setModifiers = KeepModifiers(set.Modifiers);
            text += " " + (setModifiers.Length > 0 ? setModifiers + " " : string.Empty) + "set => " + signal + ".Value = value;";
        }
        L(text + " }");
        return true;
    }

    private void EmitDerived(MemberDeclarationSyntax member)
    {
        if (!(member is PropertyDeclarationSyntax property) || property.AccessorList is { Accessors.Count: > 1 })
        {
            Warn("ARZ0004", "[Derived] 必须用于只读属性（=> 表达式 或 get { ... }）", MemberStart(member));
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
            Warn("ARZ0004", "[Derived] 属性需要表达式体（=> ...）或 get { ... } 访问器", MemberStart(member));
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
          " => (__d_" + name + " ??= this.Scope.Own(new " + Rt + ".Computed<" + type + ">(() => " + body + ", " + SaidMember(name, At(property.Identifier)) + "))).Value;");
    }

    /// <summary>
    /// [Effect] on a method: its body runs as a scope-owned effect and re-runs when what it read changes. What it
    /// returns says which kind: nothing; an IDisposable, let go before it runs again; a Task / ValueTask, for a
    /// body that awaits. Such a body may take one parameter, a CancellationToken.
    /// </summary>
    private void EmitEffectMethod(MemberDeclarationSyntax member)
    {
        string? error;
        if (member is MethodDeclarationSyntax method)
        {
            var (form, shape) = EffectFormOf(method);
            error = shape;
            if (error == null)
            {
                EmitVerbatim(method);
                _effects.Add((method.Identifier.ValueText, At(method.Identifier), form));
                return;
            }
        }
        else
        {
            error = "[Effect] 必须用于方法（void Observe() { ... }）";
        }
        Warn("ARZ0004", error, MemberStart(member));
        EmitVerbatim(member);
    }

    /// <summary>
    /// Which kind of effect an <c>[Effect]</c> method makes, by its signature as it is written: the names are
    /// looked at, not what they resolve to (a method of the component is in reach of the file's own usings).
    /// </summary>
    private static (EffectForm Form, string? Error) EffectFormOf(MethodDeclarationSyntax method)
    {
        const string noParameters = "[Effect] 必须用于无参数的方法，或只有一个 CancellationToken 参数的方法（void Observe() { ... } / async Task Observe(CancellationToken token) { ... }）";
        var parameters = method.ParameterList.Parameters;
        if (parameters.Count > 1) return (default, noParameters);
        var token = parameters.Count == 1;
        if (token && Plain(parameters[0].Type?.ToString() ?? "") != "CancellationToken") return (default, noParameters);

        var returns = Plain(method.ReturnType.ToString());
        var asynchronous = returns is "Task" or "ValueTask";
        if (token && !asynchronous)
            return (default, "[Effect] 带 CancellationToken 参数的方法要返回 Task 或 ValueTask（async Task Observe(CancellationToken token) { ... }）");
        if (asynchronous)
        {
            if (returns == "Task") return token ? (EffectForm.AsyncToken, null) : (EffectForm.Async, null);
            return token ? (EffectForm.AsyncValueTaskToken, null) : (EffectForm.AsyncValueTask, null);
        }
        if (returns == "IDisposable") return (EffectForm.Teardown, null);
        if (returns == "void") return (EffectForm.Plain, null);
        return (default, "[Effect] 的返回类型只能是 void、Task / ValueTask 或 IDisposable（IDisposable Observe() { ... } 返回的东西在下一次运行前释放）");
    }

    /// <summary>The name of a type as it is written, without the namespace it is in when that is BCL, and without a trailing ?.</summary>
    private static string Plain(string type)
    {
        if (type.StartsWith("global::", StringComparison.Ordinal)) type = type.Substring(8);
        if (type.StartsWith("System.Threading.Tasks.", StringComparison.Ordinal)) type = type.Substring("System.Threading.Tasks.".Length);
        else if (type.StartsWith("System.Threading.", StringComparison.Ordinal)) type = type.Substring("System.Threading.".Length);
        else if (type.StartsWith("System.", StringComparison.Ordinal)) type = type.Substring("System.".Length);
        return type.EndsWith("?", StringComparison.Ordinal) ? type.Substring(0, type.Length - 1) : type;
    }

    /// <summary>
    /// The line that registers an <c>[Effect]</c> method with the scope. The token-taking asynchronous forms are
    /// method groups; the others are wrapped into the one signature the runtime has for each kind.
    /// </summary>
    private string Register((string Name, int Offset, EffectForm Form) effect)
    {
        var name = U(effect.Name, effect.Offset);
        // Named, as the states and the derived values are: a run of it is said by it where effects are explained.
        var said = ArzCode.Str(_className + ".") + " + nameof(" + name + ")";
        const string asTask = "global::System.Threading.Tasks.TaskAsyncEnumerableExtensions.AsTask";
        switch (effect.Form)
        {
            case EffectForm.Teardown: return "__s0.EffectWithTeardown(" + name + ", " + said + ");";
            case EffectForm.AsyncToken: return "__s0.AsyncEffect(" + name + ", " + said + ");";
            case EffectForm.Async: return "__s0.AsyncEffect(() => " + name + "(), " + said + ");";
            case EffectForm.AsyncValueTaskToken: return "__s0.AsyncEffect(token => " + asTask + "(" + name + "(token)), " + said + ");";
            case EffectForm.AsyncValueTask: return "__s0.AsyncEffect(() => " + asTask + "(" + name + "()), " + said + ");";
            default: return "__s0.Effect(" + name + ", " + said + ");";
        }
    }

    /// <summary>
    /// The name of a member of what the file declares, as what it makes is named by: the class and the member, so that
    /// what a run of an effect is explained with (Rx.Explain) tells a source of another object (a store's) from one of
    /// the component's own. The member by <c>nameof</c>, its own name where it was written, on the map as any of the
    /// user's names is.
    /// </summary>
    private string SaidMember(string member, int offset) => ArzCode.Str(_className + ".") + " + nameof(" + U(member, offset) + ")";

    /// <summary>
    /// The name of a binding's effect: the attribute and the line it is written on, as the rules and the templates are
    /// by what they are.
    /// </summary>
    private string Explained(string what, int offset) => _className + "." + what + (offset >= 0 ? "@" + LineOf(offset) : "");

    // --- template ---

    private void EmitBuild()
    {
        Unmap();
        L("");
        L("protected override " + Ctrl + " Build()");
        L("{");
        L("var __s0 = this.Scope;");
        EmitContexts();
        EmitStyles();
        if (_doc.Root != null)
        {
            var root = EmitElement(_doc.Root, new Ctx { Scope = "__s0" });
            Unmap();
            foreach (var effect in _effects) L(Register(effect));
            foreach (var shortcut in _shortcuts) L("this.__shortcut(" + shortcut.Gesture + ", " + shortcut.Method + ");");
            L("return " + root + ";");
        }
        else
        {
            L("return new " + ArzTarget.Global(ArzTarget.TextBlock) + " { Text = \"[Arazor] The template of this component could not be parsed.\" };");
        }
        L("}");
    }

    /// <summary>
    /// What starts the <c>[Effect]</c> methods of a store: the constructor of <c>ArazorStore</c> calls it, after
    /// <c>OnInit</c>. The scope of a store is bound to no thread, so an effect runs where the store's state is written.
    /// Nothing is written where the file has no such method.
    /// </summary>
    private void EmitStoreEffects()
    {
        if (_effects.Count == 0) return;
        Unmap();
        L("");
        L("protected override void __effects()");
        L("{");
        L("var __s0 = this.Scope;");
        foreach (var effect in _effects) L(Register(effect));
        L("}");
    }

    // --- @style ---

    private static readonly string StyleType = ArzTarget.Global(ArzTarget.Style);
    private static readonly string SelectorsType = ArzTarget.Global(ArzTarget.Selectors);

    private static readonly Regex PseudoClass = new Regex(@"^:[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);

    /// <summary>A property's type as it was declared, its nullability included: what a setter of it is typed by.</summary>
    private static readonly SymbolDisplayFormat Declared = SymbolDisplayFormat.FullyQualifiedFormat
        .WithMiscellaneousOptions(SymbolDisplayFormat.FullyQualifiedFormat.MiscellaneousOptions | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    /// <summary>
    /// The rules of the file's <c>@style</c> block, shown on the component from inside an effect of its scope: a rule
    /// made from what it read is made anew when that changes. Nothing is emitted where there are no types to go by.
    /// </summary>
    private void EmitStyles()
    {
        if (_doc.Styles.Count == 0) return;
        Unmap();
        L("__s0.Effect(() =>");
        L("{");
        var shown = EmitRules(_doc.Styles, null, false, false);
        Unmap();
        L("__styles(" + string.Join(", ", shown) + ");");
        L("}, " + ArzCode.Str(_className + ".@style") + ");");
    }

    /// <summary>A style sheet file: the class is a <c>StyleSheet</c>, and this is what it shows, made the same way.</summary>
    private void EmitStyleSheet()
    {
        Unmap();
        L("");
        L("protected override void Fill()");
        L("{");
        foreach (var definition in ThemeDefinitions()) L(definition);
        L("Scope.Effect(() =>");
        L("{");
        var shown = EmitRules(_doc.Styles, null, false, false);
        Unmap();
        L("__show(" + string.Join(", ", shown) + ");");
        L("}, " + ArzCode.Str(_className + ".@style") + ");");
        L("}");
    }

    /// <summary>
    /// What the <c>@theme</c> block of the sheet says, as the call that defines the variables: the name, its value, and what
    /// it is in the dark theme where written. A variable written twice for one theme is said, and so is one that has a
    /// value in <c>@dark</c> alone.
    /// </summary>
    private List<string> ThemeDefinitions()
    {
        var lines = new List<string>();
        if (_doc.Theme is not { } theme) return lines;
        var light = new Dictionary<string, ArzThemeVariable>(StringComparer.Ordinal);
        var dark = new Dictionary<string, ArzThemeVariable>(StringComparer.Ordinal);
        foreach (var variable in theme.Variables)
        {
            var forTheme = variable.Dark ? dark : light;
            if (forTheme.TryGetValue(variable.Name, out var before))
                Warn("ARZ0002", "主题变量 '" + variable.Name + "' 写了两次（" + (variable.Dark ? "@dark 块里，第一次在 " : "第一次在 ") + LineOf(before.Offset) + " 行）", variable.Offset);
            else forTheme.Add(variable.Name, variable);
        }
        foreach (var atNight in dark)
        {
            if (!light.ContainsKey(atNight.Key)) Warn("ARZ0015", "主题变量 '" + atNight.Key + "' 只在 @dark 里有值：@theme 里也要有它，那是亮色主题下的值", atNight.Value.Offset);
        }
        if (light.Count == 0) return lines;
        var definitions = light.Values.Select(value => "(" + ArzCode.Str(value.Name) + ", " + ArzCode.Str(value.Value) + ", "
            + (dark.TryGetValue(value.Name, out var atNight) ? ArzCode.Str(atNight.Value) : "null") + ")");
        lines.Add("__theme(" + string.Join(", ", definitions) + ");");
        return lines;
    }

    /// <summary>
    /// The rules of a <c>@style</c> block, and those nested in the rule whose selector is <paramref name="outer"/>:
    /// a nested rule is a style of its own, selected by where it lies in what the rule around selects — right in it
    /// (<paramref name="inChild"/>), in its template (<paramref name="inTemplate"/>), or anywhere below it.
    /// </summary>
    /// <returns>
    /// The names of the variables the styles made are bound to, this rule's and its nested ones', in the order they
    /// are written — which is the order in which the later ones win.
    /// </returns>
    private List<string> EmitRules(List<ArzNode> rules, string? outer, bool inChild, bool inTemplate)
    {
        var shown = new List<string>();
        if (_binder == null)
        {
            if (rules.Count > 0) Warn("ARZ0005", "没有类型信息，@style 无法编译（检查项目是否引用了 Arazor.Runtime 和界面框架）", _doc.StyleOffset);
            return shown;
        }
        foreach (var rule in rules)
        {
            if (rule is not ArzElement element)
            {
                Warn("ARZ0010", "@style 里只能写规则：一个标签，带上它选的类名和它要设置的属性，里面只有嵌套的规则（文本、@if、表达式都不行）", rule.Offset);
                continue;
            }
            EmitRule(element, outer, inChild, inTemplate, shown);
        }
        return shown;
    }

    /// <summary>
    /// One rule: the element's tag is the type it selects, <c>Classes</c> and <c>Name</c> narrow that, and every other
    /// attribute is a setter. Written as a style when it sets anything; the rules nested in it are written from its
    /// selector either way — by its <c>@child</c> / <c>@template</c>, right in what it selects or in its template.
    /// What is written is bound to a variable, whose name goes into <paramref name="shown"/>.
    /// </summary>
    private void EmitRule(ArzElement element, string? outer, bool inChild, bool inTemplate, List<string> shown)
    {
        var tag = ResolveTag(element, rule: true);
        if (tag.Semantic?.Type == null || tag.NotControl != null) return; // ARZ0005 / ARZ0013 were said by ResolveTag
        // A rule selects by the exact type: a component with type parameters is one type for each of its arguments.
        if (tag.Semantic.Type.TypeParameters.Length > 0)
        {
            Warn("ARZ0002", "<" + element.Tag + "> 是泛型组件（@typeparam）：@style 规则按精确类型选，选不了它（样式写在它自己的文件里，或者给它一个非泛型的外壳）", element.Offset);
            return;
        }

        var classes = new List<string>();
        int classesAt = -1;
        string? name = null;
        var whens = new List<(string Condition, int Offset)>();
        var setters = new List<string>();
        var child = false;
        var template = false;
        var refused = false;
        foreach (var attribute in element.Attributes)
        {
            switch (attribute)
            {
                case ArzLiteralAttribute { Name: ArzTarget.ClassesAttribute } byClass:
                {
                    if (RuleClasses(byClass.Value, byClass.Offset) is { } names)
                    {
                        classes.AddRange(names);
                        classesAt = byClass.Offset;
                    }
                    else refused = true;
                    break;
                }
                case ArzBoundAttribute { Name: ArzTarget.ClassesAttribute } or ArzBoundAttribute { Name: ArzTarget.NameAttribute }:
                    refused = true;
                    Warn("ARZ0010", "规则选中什么不能是算出来的：Classes 和 Name 里只写名字（要按状态换样子，在标记里换类名，或用 @(...) 设置属性）", attribute.Offset);
                    break;
                case ArzLiteralAttribute { Name: ArzTarget.NameAttribute } byName:
                    name = byName.Value;
                    break;
                case ArzDirectiveAttribute { Kind: ArzTarget.ChildAttribute }:
                    child = true;
                    break;
                case ArzDirectiveAttribute { Kind: ArzTarget.TemplateAttribute, Value: "" }:
                    template = true;
                    break;
                case ArzDirectiveAttribute { Kind: "when", Value: var condition }:
                    whens.Add((condition, attribute.Offset));
                    break;
                case ArzLiteralAttribute literal:
                {
                    if (RuleProperty(tag, literal) is not { } member)
                    {
                        refused = true;
                        break;
                    }
                    string? said, doubt;
                    string? value;
                    if (ArzBinder.ThemeName(literal.Value) is { } variable)
                    {
                        // Read in the effect the rules are made in: the rule is made anew when the theme changes.
                        value = _binder!.ThemeValue(_file, member, variable, out said, out doubt);
                        if (value != null && doubt != null) _diagnostics.Add(new ArzDiagnostic("ARZ0015", doubt, literal.Offset, isWarning: true));
                    }
                    else
                    {
                        value = _binder!.ConvertLiteral(_file, member, literal.Value, out said);
                        doubt = null;
                    }
                    if (value == null)
                    {
                        refused = true;
                        Warn("ARZ0007", said ?? ("无法转换 '" + literal.Value + "'"), literal.Offset);
                    }
                    else setters.Add(SetterOf(member, value));
                    break;
                }
                case ArzBoundAttribute bound:
                {
                    if (RuleProperty(tag, bound) is not { } member)
                    {
                        refused = true;
                        break;
                    }
                    var value = Tracked(bound);
                    setters.Add(SetterOf(member, ArzBinder.IsText(member) ? Rt + ".ArazorRuntime.ToText(" + value + ")" : GivenBy(member, bound, value) ?? value));
                    break;
                }
                default:
                    refused = true;
                    Warn("ARZ0010", "规则里只能写它选的类名、名字和要设置的属性，不能写 " + attribute.Name
                        + "（事件、@bind、@ref 等属于标记；规则里的 @template 不带值）", attribute.Offset);
                    break;
            }
        }

        var nested = element.Children.OfType<ArzElement>().Any();
        // (Not said of a rule whose attributes or content were said to be no setters or no rules already.)
        var nothingElse = !refused && element.Children.All(child => child is ArzElement);
        if (setters.Count == 0 && !nested && nothingElse && !child && !template)
            Warn("ARZ0010", "这条规则没有设置任何属性，也没有嵌套的规则", element.Offset);
        if ((child || template) && !nested)
            Warn("ARZ0010", "@" + (template ? ArzTarget.TemplateAttribute : ArzTarget.ChildAttribute) + " 说的是嵌套的规则选的是直接子级还是模板里的控件：这条规则里面没有嵌套的规则", element.Offset);
        else if (child && template)
            Warn("ARZ0010", "一条规则上 @child 和 @template 只能写一个", element.Offset);

        // The selector: the type, narrowed by its classes and name; of a nested rule, within what the rule around
        // selects — anywhere below it, or, by the flag on that rule, right in it or in its template.
        var selector = outer ?? "__arzS";
        if (outer != null)
        {
            var combinator = inChild ? "Child" : inTemplate ? "Template" : "Descendant";
            selector = SelectorsType + "." + combinator + "(" + selector + ")";
        }
        var type = tag.NewExpression.Substring("new ".Length, tag.NewExpression.Length - "new ".Length - "()".Length);
        // Is<T> matches the type and what derives from it (OfType<T> is the exact type): a rule written for ListBox
        // reaches a control of a library that extends it, as it does in Avalonia's own XAML styling.
        selector = SelectorsType + ".Is<" + type + ">(" + selector + ")";
        foreach (var byClass in classes) selector = SelectorsType + ".Class(" + selector + ", " + ArzCode.Str(byClass) + ")";
        if (name != null) selector = SelectorsType + ".Name(" + selector + ", " + ArzCode.Str(name) + ")";
        foreach (var (condition, offset) in whens)
        {
            if (WhenSelector(tag, condition, selector, offset) is not { } narrowed) { refused = true; break; }
            selector = narrowed;
        }

        // A class no element writes while an element writes one near it that no rule selects: said where the rule asks
        // for it, as the element is said of at where it writes the other.
        if (classesAt >= 0 && !refused)
            foreach (var (asked, like) in _binder!.Mistyped(classes.Where(byClass => byClass[0] != ':')))
                _diagnostics.Add(new ArzDiagnostic("ARZ0017", "规则选的类 '" + asked + "' 没有哪个元素写它，元素写的是 '" + string.Join("'、'", like) + "'（没有规则选中它）：是这里写错了？", classesAt, isWarning: true));
        if (setters.Count > 0)
        {
            var made = Id("__arzRule");
            Map(element.Offset);
            L("var " + made + " = new " + StyleType + "(__arzS => " + selector + ") { Setters = { " + string.Join(", ", setters) + " } };");
            Unmap();
            shown.Add(made);
        }
        shown.AddRange(EmitRules(element.Children, selector, child, template));
    }

    /// <summary>
    /// What a rule's <c>Classes</c> says it selects: a name each, and a pseudo-class written with its ":" in front,
    /// alone or right behind a name, as the selector takes it. Null when something in it is neither, which is said.
    /// </summary>
    private string[]? RuleClasses(string raw, int offset)
    {
        var names = new List<string>();
        foreach (var token in raw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = token.Split(':');
            // A name, or nothing in front of a pseudo-class written on its own; then any number of pseudo-classes.
            var wellFormed = (parts[0].Length == 0 || ClassName.IsMatch(parts[0]))
                            && parts.Skip(1).All(part => PseudoClass.IsMatch(":" + part));
            if (!wellFormed)
            {
                Warn("ARZ0007", "规则里的 Classes 需要类名和伪类，例如 Classes=\"primary\"、Classes=\"primary :pointerover\" 或 Classes=\"primary:pointerover\"", offset);
                return null;
            }
            if (parts[0].Length > 0) names.Add(parts[0]);
            names.AddRange(parts.Skip(1).Select(part => ":" + part));
        }
        if (names.Count == 0)
        {
            Warn("ARZ0007", "规则里的 Classes 需要至少一个类名或伪类", offset);
            return null;
        }
        return names.ToArray();
    }

    /// <summary>The property a rule sets: one with a key behind it, as a setter goes by the key. Said so when it is not.</summary>
    /// <summary>
    /// One <c>@when</c> of a rule applied to its selector: <c>Property=value</c>, branches joined by <c>|</c> for OR,
    /// and <c>!</c> in front of a branch for NOT. Several @when attributes of one rule are ANDed by the caller. Every
    /// property and value is read as a setter's is; null (with what is wrong said) where one cannot be.
    /// </summary>
    private string? WhenSelector(TagInfo tag, string condition, string selector, int offset)
    {
        var branches = condition.Split('|');
        var made = new List<string>(branches.Length);
        foreach (var raw in branches)
        {
            var branch = raw.Trim();
            var negate = branch.StartsWith("!", StringComparison.Ordinal);
            if (negate) branch = branch.Substring(1).Trim();
            var equals = branch.IndexOf('=');
            if (equals <= 0 || equals == branch.Length - 1)
            {
                Warn("ARZ0010", "@when 要写成 属性=值，例如 @when=\"IsEnabled=true\"；| 分隔或，! 放在前面取反", offset);
                return null;
            }
            var name = branch.Substring(0, equals).Trim();
            var literal = branch.Substring(equals + 1).Trim();
            var member = _binder!.ResolveProperty(_file, tag.Semantic!, name, out var error);
            if (member == null)
            {
                Warn("ARZ0006", error ?? ("类型上没有属性 '" + name + "'"), offset);
                return null;
            }
            if (member.PropertyKey == null)
            {
                Warn("ARZ0011", "样式规则里不能按属性 '" + name + "' 选择：它不是样式属性（没有 XxxProperty）", offset);
                return null;
            }
            var value = _binder.ConvertLiteral(_file, member, literal, out var said);
            if (value == null)
            {
                Warn("ARZ0007", said ?? ("无法把 '" + literal + "' 读成 " + member.Type.Name), offset);
                return null;
            }
            var atom = SelectorsType + ".PropertyEquals(" + selector + ", " + member.PropertyKey + ", " + value + ")";
            made.Add(negate ? SelectorsType + ".Not(" + selector + ", " + atom + ")" : atom);
        }
        return made.Count == 1 ? made[0] : SelectorsType + ".Or(" + string.Join(", ", made) + ")";
    }

    private ArzMember? RuleProperty(TagInfo tag, ArzAttribute attribute)
    {
        var member = _binder!.ResolveProperty(_file, tag.Semantic!, attribute.Name, out var error);
        if (member == null)
        {
            WarnUnknownName(error ?? ("没有可设置的属性 '" + attribute.Name + "'"), tag, attribute);
            return null;
        }
        if (member.PropertyKey == null)
        {
            Warn("ARZ0011", "样式规则里不能设置 '" + attribute.Name + "'：它不是样式属性（没有 " + attribute.Name + "Property 字段）。[State] / [Param] 和手写的普通属性在标记里用 @(...) 设置", attribute.Offset);
            return null;
        }
        return member;
    }

    /// <summary>
    /// A setter typed by the property: the value has to be of the property's type, or the C# will not compile — a
    /// rule's expression is checked the way an attribute's is, not when the style is first shown.
    /// </summary>
    private static string SetterOf(ArzMember member, string value)
        => Rt + ".ArazorRuntime.Setter<" + member.Type.ToDisplayString(Declared) + ">(" + member.PropertyKey + ", " + value + ")";

    /// <summary>
    /// The tag of an element as the element uses it (<see cref="ArzBinder.ResolveUse"/>); of a rule of a <c>@style</c> block
    /// (<paramref name="rule"/>), the tag as it is named, for a rule selects by the type and gives nothing.
    /// </summary>
    private TagInfo ResolveTag(ArzElement element, bool rule = false)
    {
        var info = new TagInfo { Name = element.Tag };
        if (_binder != null)
        {
            var tag = rule ? _binder.ResolveTag(_file, element.Tag) : _binder.ResolveUse(_file, element);
            info.Semantic = tag;
            foreach (var (id, message, at) in tag.Said) Warn(id, message, at);
            info.Broken = tag.Broken;
            if (tag.Type == null)
            {
                Warn("ARZ0005", "找不到类型 '" + element.Tag + "'（检查拼写、@using 或命名空间）", element.Offset);
            }
            else
            {
                info.ContentProperty = tag.ContentProperty;
                if (!tag.IsControl)
                {
                    info.NotControl = tag.IsStore ? NotControlKind.Store : NotControlKind.Other;
                    Warn("ARZ0013", tag.IsStore
                            ? "<" + element.Tag + "> 是 store（只有 @code 的 .arazor 文件），不是控件：store 在 @code 里 new，标记里读它的值"
                            : "<" + element.Tag + "> 不是控件，不能当标签用：标签是界面控件、文本内联对象或 Arazor 组件的类型名", element.Offset);
                }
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
        => ArzTarget.ContentTable.TryGetValue(tag, out var kind) ? kind : ArzKind.Component;

    /// <summary>
    /// The type a tag is made of: of a component with type parameters (<c>@typeparam</c>), with what the element gives
    /// for them — as they were written on the tag, on the map (<c>TItem="TodoItem"</c>), else as they were inferred.
    /// </summary>
    private string ConstructedType(TagInfo tag)
    {
        var made = NewOf(tag);
        return made.StartsWith("new ", StringComparison.Ordinal) && made.EndsWith("()", StringComparison.Ordinal) ? made.Substring(4, made.Length - 6) : made;
    }

    /// <summary>The "new" expression of a tag: see <see cref="ConstructedType"/>.</summary>
    private string NewOf(TagInfo tag)
    {
        if (tag.Semantic?.Arguments is not { Count: > 0 } arguments) return tag.NewExpression;
        // "new global::Ns.Picker<T>()": the head as the binder wrote it, then each argument as it is here.
        var open = tag.NewExpression.IndexOf('<');
        if (open < 0) return tag.NewExpression;
        var made = new StringBuilder().Append(tag.NewExpression, 0, open + 1);
        for (var i = 0; i < arguments.Count; i++)
        {
            if (i > 0) made.Append(", ");
            var argument = arguments[i];
            // What was written is the file's text where it says it is; anything else is the binder's word for the type.
            made.Append(argument.Text is { } text && IsFileText(text, argument.Offset) ? U(text, argument.Offset) : argument.Type.ToDisplayString(ArzBinder.Fq));
        }
        return made.Append(">()").ToString();
    }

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
        if (ArzTarget.EnumProperties.TryGetValue(shortName, out var enumType) && text.IndexOf('.') < 0 && IdentifierChain.IsMatch(text))
        {
            return enumType + "." + text;
        }
        return IsKeywordLiteral(text) ? text : ArzCode.Str(text);
    }

    private string Effect(Ctx ctx, string code, string statement, string attribute, int offset)
    {
        var tracking = ctx.Item != null && UsesVar(code, ctx.Item) ? " _ = " + ctx.ItemVer + ".Value;" : string.Empty;
        return ctx.Scope + ".Effect(() => {" + tracking + " " + statement + "; }, " + ArzCode.Str(Explained(attribute, offset)) + ");";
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
        if (tag.NotControl != null || tag.Broken)
        {
            // ARZ0013 was said by ResolveTag, or the type arguments of the component could not be told. Nothing of the element
            // is written, so that is all that is said of it.
            L("var " + v + " = new " + ArzTarget.Global(ArzTarget.TextBlock) + " { Text = \"[Arazor] <" + element.Tag + "> is not a control.\" };");
            return v;
        }
        if (tag.Kind != ArzKind.Component) CheckAccessibleName(element, tag);
        if (tag.Kind == ArzKind.Component)
        {
            // Through the runtime: when this view is built again during a hot reload, the component that was here may be
            // taken over rather than made anew (ArazorComponent.__reuse). Its type goes in as it is named now.
            // A type argument written on the tag is the user's: the compiler is pointed at the line it was written on.
            if (tag.Semantic?.Arguments.FirstOrDefault(argument => argument.Text != null) is { } written) Map(written.Offset);
            L("var " + v + " = __reuse<" + ConstructedType(tag) + ">(() => " + NewOf(tag) + ");");
            if (_binder != null && tag.Semantic?.Type is { } named && _binder.DeclarationOf(named) is { } declaration) _uses.Add(declaration.File);
        }
        else
        {
            L("var " + v + " = " + tag.NewExpression + ";");
        }

        foreach (var attribute in element.Attributes)
        {
            if (!(attribute is ArzLiteralAttribute literal)) continue;
            // What gives a component a type argument ("TItem=\"TodoItem\"") is of the type the element makes, not a property of it.
            if (tag.Semantic?.Arguments.Any(argument => argument.Attribute == literal.Name) == true) continue;
            // A value that reads a design variable ("var(Surface)") is set in an effect, to be set again when the theme changes.
            var statement = tag.Resolved && ArzBinder.ThemeName(literal.Value) != null
                ? ThemeStatement(tag, v, literal, ctx)
                : LiteralStatement(tag, v, literal);
            if (statement == null) continue;
            Map(literal.Offset);
            L(statement);
        }

        // A <ContextMenu> among the children is not content: it is the right-click menu of the element, set on it below.
        var menus = ContextMenusOf(element);
        var content = menus.Count == 0 ? element : Without(element, menus);

        if (tag.Kind == ArzKind.Component)
        {
            EmitComponentContent(content, v, tag, ctx);
        }
        else if (element.Attributes.Any(attribute => attribute is ArzDirectiveAttribute { Kind: "template" }))
        {
            EmitRowTemplate(content, v, tag, ctx);
        }
        else if (content.Children.Count > 0)
        {
            if (tag.Kind == ArzKind.Leaf)
            {
                Warn("ARZ0009", "<" + element.Tag + "> 不能包含子内容", content.Children[0].Offset);
            }
            else
            {
                EmitElementContent(content, v, tag, ctx);
            }
        }
        foreach (var menu in menus)
        {
            var made = EmitElement(menu, ctx);
            Unmap();
            L(v + "." + ArzTarget.ContextMenuAttribute + " = " + made + ";");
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
                Warn("ARZ0002", "@key 只能写在 @foreach 循环体的根元素上，或者 @template 行的根元素上", attribute.Offset);
            }
        }

        return v;
    }

    /// <summary>
    /// A button-like control whose content is nothing readable (empty, or an icon) and that has no
    /// <c>AutomationProperties.Name</c> (or <c>LabeledBy</c>) has no accessible name: said where it is written. Only
    /// what is certainly not text is said, so an element that may hold a label (a custom component) is left alone.
    /// </summary>
    private void CheckAccessibleName(ArzElement element, TagInfo tag)
    {
        if (tag.Semantic?.Type is not INamedTypeSymbol type || !ArzTarget.IsButton(type)) return;
        if (element.Attributes.Any(attribute =>
                attribute.Name == "AutomationProperties.Name" || attribute.Name == "AutomationProperties.LabeledBy" ||
                attribute.Name.EndsWith(".AutomationProperties.Name", StringComparison.Ordinal) ||
                attribute.Name.EndsWith(".AutomationProperties.LabeledBy", StringComparison.Ordinal))) return;
        var content = element.Attributes.FirstOrDefault(attribute => attribute.Name == "Content");
        if (content is ArzBoundAttribute) return; // what it says is not known here: it may be text
        if (content is ArzLiteralAttribute { Value: var text } && !string.IsNullOrWhiteSpace(text)) return;
        // Only an element with markup under it is surely graphic: a button written empty may get its content from
        // elsewhere (a style, a closure), and is left alone.
        if (!element.Children.Any(child => child is ArzElement) || HasReadableText(element)) return;
        _diagnostics.Add(new ArzDiagnostic("ARZ0019", "<" + element.Tag + "> 的内容只有图形、没有可访问名称。给按钮写文字，或写 AutomationProperties.Name=\"…\"（需要把 AutomationProperties 的命名空间 @using 进来）。", element.Offset, isWarning: true));
    }

    private static readonly HashSet<string> TextTags = new(StringComparer.Ordinal)
    {
        "TextBlock", "Run", "Span", "Bold", "Italic", "Underline", "Label", "AccessText",
    };

    private static readonly HashSet<string> GraphicalTags = new(StringComparer.Ordinal)
    {
        "PathIcon", "Image", "Path", "Ellipse", "Rectangle", "Line", "Polygon", "Polyline",
        "Border", "Panel", "StackPanel", "Grid", "DockPanel", "WrapPanel", "Canvas", "Viewbox", "Decorator",
    };

    /// <summary>Whether the children can show text a reader would say as the button's name. Unknown elements are taken to perhaps hold one.</summary>
    private static bool HasReadableText(ArzElement element)
    {
        foreach (var child in element.Children)
        {
            if (child is ArzText text) { if (!string.IsNullOrWhiteSpace(text.Value)) return true; continue; }
            if (child is ArzExpression) return true;
            if (child is not ArzElement inner) continue;
            if (TextTags.Contains(inner.Tag)) return true;
            if (inner.Attributes.Any(attribute => attribute.Name is "Text" or "Content" or "Header")) return true;
            if (inner.Children.Count > 0 && HasReadableText(inner)) return true;
            if (!GraphicalTags.Contains(inner.Tag)) return true;
        }
        return false;
    }

    /// <summary>The <c>&lt;ContextMenu&gt;</c> children of an element, where there are any; a second one is said so and kept.</summary>
    private List<ArzElement> ContextMenusOf(ArzElement element)
    {
        List<ArzElement>? menus = null;
        foreach (var child in element.Children)
        {
            if (child is not ArzElement candidate) continue;
            var type = _binder?.ResolveTag(_file, candidate.Tag).Type;
            var menu = type != null ? _binder!.IsContextMenu(type) : type == null && _binder == null && candidate.Tag == "ContextMenu";
            if (!menu) continue;
            if (menus != null) Warn("ARZ0002", "一个元素只能有一个 <ContextMenu> 子元素", candidate.Offset);
            (menus ??= new List<ArzElement>()).Add(candidate);
        }
        return menus ?? Empty;
    }

    private static readonly List<ArzElement> Empty = new();

    /// <summary>The element as it is with other children: what it says of itself is kept.</summary>
    private static ArzElement Without(ArzElement element, List<ArzElement> menus)
    {
        var copy = new ArzElement { Tag = element.Tag, Offset = element.Offset, CloseOffset = element.CloseOffset };
        copy.Attributes.AddRange(element.Attributes);
        copy.Children.AddRange(element.Children.Where(child => child is not ArzElement asElement || !menus.Contains(asElement)));
        return copy;
    }

    /// <summary>
    /// An attribute whose value is a design variable (<c>var(Surface)</c>): an effect of the scope, so that the property is
    /// set again when the theme being shown changes. The variable is a string, read as the literal of the property's type is.
    /// </summary>
    private string? ThemeStatement(TagInfo tag, string v, ArzLiteralAttribute literal, Ctx ctx)
    {
        var member = _binder!.ResolveProperty(_file, tag.Semantic!, literal.Name, out var error);
        if (member == null)
        {
            WarnUnknownName(error ?? ("没有可设置的属性 '" + literal.Name + "'"), tag, literal);
            return null;
        }
        if (member.IsClasses)
        {
            Warn("ARZ0007", "Classes 需要空格分隔的类名，读不了主题变量（要按主题换类名，用 @(...) 表达式）", literal.Offset);
            return null;
        }
        var value = _binder.ThemeValue(_file, member, ArzBinder.ThemeName(literal.Value)!, out var said, out var doubt);
        if (value == null)
        {
            Warn("ARZ0007", said ?? ("读不了 '" + literal.Value + "'"), literal.Offset);
            return null;
        }
        if (doubt != null) _diagnostics.Add(new ArzDiagnostic("ARZ0015", doubt, literal.Offset, isWarning: true));
        return Effect(ctx, literal.Value, Assign(v, member, value), literal.Name, literal.Offset);
    }

    private string? LiteralStatement(TagInfo tag, string v, ArzLiteralAttribute literal)
    {
        if (tag.Resolved)
        {
            var member = _binder!.ResolveProperty(_file, tag.Semantic!, literal.Name, out var error);
            if (member == null)
            {
                WarnUnknownName(error ?? ("没有可设置的属性 '" + literal.Name + "'"), tag, literal);
                return null;
            }
            if (member.IsClasses) return ClassStatements(tag, v, literal.Value, literal.Offset);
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

    /// <summary>
    /// The same, of an element whose type is known: a class no rule of the project selects does nothing, said of where
    /// the rules say what is wrong with it — it is mistyped, or its rules select other types.
    /// </summary>
    private string? ClassStatements(TagInfo tag, string v, string raw, int offset)
    {
        if (ClassStatements(v, raw, offset) is not { } statements) return null;
        foreach (var unselected in _binder!.Unselected(tag.Semantic!.Type, raw))
            _diagnostics.Add(new ArzDiagnostic("ARZ0016", unselected.Near.Length > 0
                ? "类名 '" + unselected.Name + "' 没有哪条 @style 规则选中它（是不是 '" + string.Join("'、'", unselected.Near) + "'？）：类名写错了"
                : "类名 '" + unselected.Name + "' 的规则选的都是 " + string.Join("、", unselected.Types) + "，没有一条选 " + tag.Semantic.Type!.Name + "：规则的类型写错了，或者这个元素不该写它",
                offset, isWarning: true));
        return statements;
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
            if (member.IsClasses) return Effect(ctx, bound.Code, Rt + ".ArazorRuntime.SetClasses(" + v + ", " + tracked + ")", bound.Name, bound.Offset);
            // The value whole a call of a template (@Row(item) given to Child): shown in a host of its own, where the property takes a control.
            if (bound.Parts.Count == 1 && bound.Parts[0].IsExpr)
            {
                var part = bound.Parts[0];
                var (call, said) = TemplateCall(part.Text, part.CodeOffset, part.Offset, whole: true);
                if (said) return null;
                if (call != null)
                {
                    if (!_binder!.TakesControl(member.Type))
                    {
                        Warn("ARZ0002", "属性 '" + member.Name + "' 要的是 " + member.Type.ToDisplayString() + "，模板 " + call.Template + " 给的是一个控件", part.Offset);
                        return null;
                    }
                    var host = Id("__c");
                    L("var " + host + " = new " + Rt + ".TemplateHost(" + ctx.Scope + ");");
                    Show(call, ctx, host, bound.Code);
                    return Assign(v, member, host) + ";";
                }
            }
            else
            {
                // "text @Row(item)": a template is shown, not read as part of a text.
                foreach (var part in bound.Parts)
                {
                    if (part.IsExpr) TemplateCall(part.Text, part.CodeOffset, part.Offset, whole: false);
                }
            }
            // Image sources may be a dynamic string path as well as an IImage/Bitmap value. The overload is
            // selected by the C# compiler, so unrelated expression types still fail as before.
            var value = _binder!.IsImageType(member.Type) && _binder.IsStringExpression(_file, bound.Code)
                ? Rt + ".ArazorRuntime.ToImageSource(" + tracked + ", typeof(" + _className + ").Assembly)"
                : ArzBinder.IsText(member) ? Rt + ".ArazorRuntime.ToText(" + tracked + ")" : GivenBy(member, bound, tracked) ?? tracked;
            return Effect(ctx, bound.Code, Assign(v, member, value), bound.Name, bound.Offset);
        }
        var fallback = tag.Kind != ArzKind.Component && IsTextProperty(bound.Name) ? Rt + ".ArazorRuntime.ToText(" + tracked + ")" : tracked;
        return Effect(ctx, bound.Code, SyntacticAssign(v, bound.Name, fallback), bound.Name, bound.Offset);
    }

    /// <summary>
    /// The C# that gives <paramref name="member"/> the value of the expression bound to it (<paramref name="code"/> is
    /// that expression as the generated code has it): the expression, or what reads it as the literal form of the
    /// member's type when it is a string given to a brush, a color, a thickness, a font
    /// (<c>Foreground="@(_failed ? "#EF4444" : "#22C55E")"</c>). Null where the expression is left as it is; a string
    /// that would be read wrong at run time is said here, as a literal that cannot be converted is.
    /// </summary>
    private string? GivenBy(ArzMember member, ArzBoundAttribute bound, string code)
    {
        var value = _binder!.ExpressionFor(_file, member, bound.Code, code, out var error);
        if (value == null && error != null) Warn("ARZ0007", error, bound.Offset);
        return value;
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
            EmitComponentBind(tag, v, bind, ctx);
            return;
        }
        property ??= ArzTarget.DefaultBindPropertyOf(tag.Name);
        if (property == null)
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
        if (bind.EventOverride == null && eventName != null && member?.PropertyKey is { } key && ArzTarget.ChangedEventsPostedForLater.Contains(key)) eventName = null;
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
        // How the value goes both ways where the types are known: by C#, or through text, a cast, a type test or a converter.
        var plan = member != null ? Plan(bind, member.Type, nullableBoolean ? _binder!.Boolean : member.Type, of: true, property, property) : new ArzBinding();
        if (plan.Broken) return;
        var target = U(bind.Target, bind.TargetOffset);
        var after = After(bind);
        var shown = Shown(plan, target);
        // Through text: while the control has the focus what was typed stays as typed — formatting it under the cursor ("1" as
        // "$1.00") would end the typing —, and it is shown as the target is when the focus leaves.
        var typed = plan.Converted && ArzBinder.IsText(member!) && _binder!.IsInput(tag.Semantic!.Type);
        Map(bind.Offset);
        var given = v + "." + property + " = " + shown;
        // What the target is, read first: an effect that read it only when the control was not focused would no
        // longer follow the target once it was.
        L(Effect(ctx, bind.Target, typed ? "var __arzShown = " + shown + "; if (!" + v + ".IsFocused) " + v + "." + property + " = __arzShown" : given, property, bind.Offset));
        if (typed) L(v + ".LostFocus += (__arzSender, __arzArgs) => { " + given + "; };");
        Map(bind.Offset);
        var read = v + "." + property + (nullableBoolean ? " == true" : string.Empty);
        var written = Written(plan, read, target, after);
        if (eventName != null)
        {
            L(v + "." + eventName + " += (__arzSender, __arzArgs) => { " + written + " };");
        }
        else
        {
            L(v + ".PropertyChanged += (__arzSender, __arzArgs) => { if (__arzArgs.Property == " + member!.PropertyKey + ") { " + written + " } };");
        }
    }

    /// <summary>
    /// How the binding goes both ways (<see cref="ArzBinder.BindingOf"/>), said where it cannot; what the target's type is
    /// is asked of the compiler, and where it cannot say, C# is left to.
    /// </summary>
    private ArzBinding Plan(ArzBindAttribute bind, ITypeSymbol takes, ITypeSymbol back, bool of, string takesName, string handsBack)
    {
        if (_binder == null) return new ArzBinding();
        return _binder.BindingOf(_file, _binder.TypeOf(_file, bind.Target), takes, back, bind, of, takesName, handsBack, bind.TargetOffset >= 0 ? bind.TargetOffset : bind.Offset, Warn);
    }

    /// <summary>
    /// The target as what the control is given: as it is; as text, with the format where there is one; by a numeric cast; by
    /// the converter.
    /// </summary>
    private static string Shown(ArzBinding plan, string target)
    {
        if (plan.Forward == ArzWay.Converter) return plan.ConverterType + ".Convert(" + target + ")";
        if (plan.Forward == ArzWay.Text)
        {
            var format = plan.Format is { } given ? ArzCode.Str(given) : null;
            if (format != null && plan.Nullable) return "(" + target + ".HasValue ? " + target + ".Value.ToString(" + format + ") : null)";
            return target + (format != null ? ".ToString(" + format + ")" : ".ToString()");
        }
        if (plan.Forward == ArzWay.Cast) return "(" + plan.ValueType + ")" + target + (plan.Nullable ? ".GetValueOrDefault()" : string.Empty);
        return target;
    }

    /// <summary>
    /// What the control hands back, written into the target where it can be: as it is; by a cast; where an object holds one
    /// of the target's type; read from text where the text reads; by the converter, unless it throws. <paramref name="after"/>
    /// follows the write, and comes only where there was one.
    /// </summary>
    private static string Written(ArzBinding plan, string read, string target, string after)
    {
        switch (plan.Back)
        {
            case ArzWay.Read: return Read(plan, read, target, after);
            case ArzWay.Converter:
                return "try { " + target + " = " + plan.ConverterType + ".ConvertBack(" + read + ");" + after + " } catch (global::System.FormatException) { }";
            case ArzWay.Of:
                return "if (" + read + " is " + plan.PatternType + " __arzParsed) { " + target + " = __arzParsed;" + after + " }"
                    + (plan.AcceptsNull ? " else if (" + read + " is null) { " + target + " = null;" + after + " }" : string.Empty);
            case ArzWay.Cast:
                read = "(" + plan.TargetType + ")" + read + (plan.HandsNullable ? ".GetValueOrDefault()" : string.Empty);
                break;
        }
        return target + " = " + read + ";" + after;
    }

    /// <summary>
    /// Text read into the target, with the culture the app runs in (what the user sees is what is read back): numbers by
    /// the culture, however they are written with <c>@bind:format</c>; dates, times and <c>Guid</c> by the format where there
    /// is one, by the culture otherwise; <c>bool</c>, <c>char</c> and enums by name. Text that does not read — typed to half,
    /// as "12." or "-" — writes nothing; a nullable target is made null by empty text.
    /// </summary>
    private static string Read(ArzBinding plan, string read, string target, string after)
    {
        const string culture = "global::System.Globalization.CultureInfo.CurrentCulture";
        string parse;
        var format = plan.Format is { } pattern ? ArzCode.Str(pattern) : string.Empty;
        switch (plan.Form)
        {
            case "number": parse = "!global::Arazor.Runtime.Literals.IsPartialNumber(" + read + ") && " + plan.FormType + ".TryParse(" + read + ", global::System.Globalization.NumberStyles.Any, " + culture + ", out var __arzParsed)"; break;
            case "nint":
            case "bool":
            case "char": parse = plan.FormType + ".TryParse(" + read + ", out var __arzParsed)"; break;
            case "date":
            case "offset":
            case "dateOnly":
                parse = plan.FormType + (plan.Format == null ? ".TryParse(" + read + ", " : ".TryParseExact(" + read + ", " + format + ", ") + culture
                    + ", global::System.Globalization.DateTimeStyles.None, out var __arzParsed)";
                break;
            case "timeOnly":
            case "span":
                parse = plan.FormType + (plan.Format == null ? ".TryParse(" + read + ", " : ".TryParseExact(" + read + ", " + format + ", ") + culture + ", out var __arzParsed)";
                break;
            case "guid":
                parse = plan.Format == null ? plan.FormType + ".TryParse(" + read + ", out var __arzParsed)" : plan.FormType + ".TryParseExact(" + read + ", " + format + ", out var __arzParsed)";
                break;
            case "enum": parse = "global::System.Enum.TryParse<" + plan.FormType + ">(" + read + ", true, out var __arzParsed)"; break;
            default: return target + " = " + read + ";" + after;
        }
        var written = target + " = __arzParsed;" + after;
        return plan.Nullable
            ? "if (string.IsNullOrWhiteSpace(" + read + ")) { " + target + " = null;" + after + " } else if (" + parse + ") { " + written + " }"
            : "if (" + parse + ") { " + written + " }";
    }

    /// <summary>
    /// <c>@bind-Xxx="target"</c> on a component: the value goes into the parameter <c>Xxx</c> as any bound attribute does, and
    /// comes back through the component's callback — <c>XxxChanged</c>, or <c>OnXxxChanged</c>, whose last parameter is the
    /// new value — which writes the target. <c>@bind</c> alone binds the one parameter that has such a callback. With
    /// <c>@bind:after</c>, what it says runs once the target was written.
    /// </summary>
    private void EmitComponentBind(TagInfo tag, string v, ArzBindAttribute bind, Ctx ctx)
    {
        const string how = "（在 @code 里声明：[Param] public Action<值的类型>? XxxChanged { get; set; }，回调的最后一个参数是新值）";
        if (!tag.Resolved)
        {
            // Without the type there are no parameters and no callbacks to bind through.
            Warn("ARZ0008", "没有 '" + tag.Name + "' 的类型信息，不能在它上面 @bind（要绑定，得知道它的参数和回调）", bind.Offset);
            return;
        }
        if (bind.EventOverride != null) Warn("ARZ0002", "组件上的 @bind 不用 @bind:event：值是通过组件的回调回来的", bind.Offset);
        if (bind.Target.Length == 0)
        {
            Warn("ARZ0008", "@bind 需要一个可赋值的目标表达式", bind.Offset);
            return;
        }
        var property = bind.Property;
        if (property == null)
        {
            var bindable = _binder!.BindableProperties(_file, tag.Semantic!);
            if (bindable.Count != 1)
            {
                Warn("ARZ0008", bindable.Count == 0
                        ? "组件 '" + tag.Name + "' 没有可绑定的参数：要有成对的 Xxx 参数和 XxxChanged（或 OnXxxChanged）回调" + how
                        : "组件 '" + tag.Name + "' 有几个可绑定的参数（" + string.Join("、", bindable.Select(member => member.Name)) + "），写明是哪一个：@bind-" + bindable[0].Name + "=\"…\"",
                    bind.Offset);
                return;
            }
            property = bindable[0].Name;
        }
        var member = _binder!.ResolveProperty(_file, tag.Semantic!, property, out var error);
        if (member == null)
        {
            Warn("ARZ0006", error!, bind.Offset);
            return;
        }
        var callback = _binder.ChangeCallbackOf(_file, tag.Semantic!, property, member, out var near);
        var delegateType = (INamedTypeSymbol)member.Type;
        if (callback == null)
        {
            Warn("ARZ0008", near != null
                    ? "回调 '" + near.Name + "' 的最后一个参数要是 " + delegateType.ToDisplayString() + "（参数 " + property + " 的类型），它才能把新值交回来"
                    : "组件 '" + tag.Name + "' 没有回调属性 '" + property + "Changed' 或 'On" + property + "Changed" + "'" + how,
                bind.Offset);
            return;
        }
        var callbackType = (INamedTypeSymbol)callback.Type;
        if (!ArzBinder.ReturnsNothingOrTask(callbackType))
        {
            Warn("ARZ0008", "回调 '" + callback.Name + "' 要返回 void 或 Task，才能把新值交回来", bind.Offset);
            return;
        }
        var (value, back) = ArzBinder.TypesOfBind(member, callback);
        // How the value goes both ways, where the types are known: by C#, or through text, a cast or a converter; said where it cannot.
        var plan = Plan(bind, value, back ?? value, of: false, "参数 '" + property + "'", "回调 '" + callback.Name + "'");
        if (plan.Broken) return;

        var target = U(bind.Target, bind.TargetOffset);
        var given = plan.Forward == ArzWay.Direct && ArzBinder.IsText(member) ? Rt + ".ArazorRuntime.ToText(" + target + ")" : Shown(plan, target);
        Map(bind.Offset);
        L(Effect(ctx, bind.Target, Assign(v, member, given), property, bind.Offset));

        // The callback: its parameters as they are declared, the last one the new value; async where it returns a task.
        var invoke = callbackType.DelegateInvokeMethod!;
        var last = "__arzArg" + (invoke.Parameters.Length - 1);
        var parameters = string.Join(", ", invoke.Parameters.Select((parameter, i) => parameter.Type.ToDisplayString() + " __arzArg" + i));
        Map(bind.Offset);
        L(v + "." + callback.Name + " = " + (ArzBinder.ReturnsTask(callbackType) ? "async " : string.Empty) + "(" + parameters + ") => { "
            + Written(plan, last, target, After(bind)) + " };");
    }

    /// <summary>What <c>@bind:after</c> says, to go after the target was written: a method's name is called, statements end with a ";".</summary>
    private string After(ArzBindAttribute bind)
    {
        if (bind.After == null) return string.Empty;
        var code = U(bind.After, bind.AfterOffset).TrimEnd();
        if (code.Length == 0) return string.Empty;
        if (ClassifyHandler(bind.After) == HandlerForm.MethodGroup) return " " + code + "();";
        return " " + code + (code.EndsWith(";") || code.EndsWith("}") ? string.Empty : ";");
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
                L("var " + list + " = " + Rt + ".ChildList.Of((" + ArzTarget.Global(ArzTarget.Panel) + ")" + v + ");");
                break;
            case ArzKind.Items:
                L("var " + list + " = " + Rt + ".ChildList.OfItems((global::System.Collections.IList)" + v + "." + property + ");");
                break;
            case ArzKind.Child:
                // The cast-based adapters cover the standard bases; anything else goes through property accessors.
                L(tag.Semantic != null && !tag.Semantic.ContentIsDecorator
                    ? "var " + list + " = " + SingleProperty(v, property, tag.Semantic.Type!.ToDisplayString(), false) + ";"
                    : "var " + list + " = " + Rt + ".ChildList.OfChild((" + ArzTarget.Global(ArzTarget.Decorator) + ")" + v + ");");
                break;
            case ArzKind.Content:
                L(tag.Semantic != null && !tag.Semantic.ContentIsContentControl
                    ? "var " + list + " = " + SingleProperty(v, property, tag.Semantic.Type!.ToDisplayString(), true) + ";"
                    : "var " + list + " = " + Rt + ".ChildList.OfContent((" + ArzTarget.Global(ArzTarget.ContentControl) + ")" + v + ");");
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
                    L("var " + run + " = new " + ArzTarget.Global(ArzTarget.Run) + "();");
                    EmitText(run, "Text", text, ctx);
                    L(v + ".Inlines.Add(" + run + ");");
                    break;
                }
                case ElUnit elementUnit:
                {
                    var childTag = ResolveTag(elementUnit.El);
                    if (childTag.NotControl != null) break; // ARZ0013 was said by ResolveTag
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

        var units = Group(element.Children);
        var root = units.Count == 1 && units[0] is ElUnit elementUnit ? elementUnit.El : null;

        // No children, and the name is that of a template the component was given (a Template<TItem> member, written by
        // whoever uses it): each row is that, built where the rows of an items control are.
        if (units.Count == 0 && _binder != null && _binder.TemplateOf(_file, name) != null)
        {
            // Said above where there is no source: nothing more is written then.
            if (source == null) return;
            if (_binder.TemplateOfList(_file, name, source.Code) is { } mismatch)
            {
                Warn("ARZ0002", mismatch, template.ValueOffset >= 0 ? template.ValueOffset : template.Offset);
                return;
            }
            Unmap();
            L(Rt + ".ArazorRuntime.ItemTemplateOf(" + ctx.Scope + ", " + v + ",");
            Map(source.Offset);
            L(FollowsItem(ctx, source.Code, Tracked(source)) + ", () => " + U(name, template.ValueOffset) + ");");
            return;
        }

        // The template is the root control of one row, as the template of a component is the root of the component.
        if (root == null)
        {
            Warn("ARZ0002", "行模板必须有且只有一个根元素（把内容放进一个 StackPanel / Grid / Border 里）",
                units.Count > 0 ? units[0].Offset : template.Offset);
        }
        if (source == null || root == null) return;

        // @key on the root of the row: the row's identity, what its row is kept by when it is out of view and comes
        // back, or the list is changed under it. Taken off the root here, as the key of a @foreach row is: the rest
        // of the element is read as any element is.
        string? keyCode = null;
        var keyOffset = -1;
        for (var i = 0; i < root.Attributes.Count; i++)
        {
            if (root.Attributes[i] is not ArzDirectiveAttribute { Kind: "key" } keyAttribute) continue;
            keyCode ??= keyAttribute.Value;
            if (keyOffset < 0) keyOffset = keyAttribute.ValueOffset;
            root.Attributes.RemoveAt(i);
            i--;
        }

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
        L("},");
        if (keyCode != null)
        {
            Map(keyOffset >= 0 ? keyOffset : template.Offset);
            L(name + " => (" + U(keyCode, keyOffset) + "));");
        }
        else
        {
            L("null);");
        }
    }

    private void EmitComponentContent(ArzElement element, string v, TagInfo tag, Ctx ctx)
    {
        // The children by the slot each goes to: the one its @slot names, else the default. Only read here, not taken
        // out: what the document contains stays what the file says.
        var slots = new List<(string Name, List<ArzNode> Nodes)>();
        foreach (var child in element.Children)
        {
            var name = child is ArzElement { } written ? DirectiveOf(written, "slot")?.Value ?? "ChildContent" : "ChildContent";
            var found = slots.FindIndex(slot => slot.Name == name);
            if (found < 0) slots.Add((name, new List<ArzNode> { child }));
            else slots[found].Nodes.Add(child);
        }

        foreach (var (name, nodes) in slots)
        {
            ArzMember? member = null;
            if (tag.Resolved)
            {
                member = _binder!.ResolveProperty(_file, tag.Semantic!, name, out var error);
                if (member == null)
                {
                    if (name != "ChildContent")
                        Warn("ARZ0006", "组件 '" + tag.Name + "' 的插槽 @slot=\"" + name + "\" 没有对应属性：" + error, nodes[0].Offset);
                    else if (!nodes.Any(node => node is ArzElement { } written && DirectiveOf(written, "template") != null))
                        Warn("ARZ0006", "组件 '" + tag.Name + "' 没有可设置的属性 'ChildContent'：默认插槽需要 public Func<Control>? ChildContent { get; set; }", nodes[0].Offset);
                    else
                    {
                        // The children are a template: it goes to a template parameter, which @slot names.
                        var given = _binder!.SettableProperties(_file, tag.Semantic!).Where(property => _binder.ContextOf(property.Type) != null).Select(property => property.Name).ToArray();
                        Warn("ARZ0006", given.Length == 0
                                ? "组件 '" + tag.Name + "' 没有可设置的属性 'ChildContent'，也没有模板参数：声明一个（[Param] public Template<行数据的类型>? Row { get; set; }），子内容用 @slot=\"Row\" 给它"
                                : "组件 '" + tag.Name + "' 没有可设置的属性 'ChildContent'：写了 @template 的内容是给模板参数的，用 @slot=\"" + given[0] + "\" 指明是哪一个（它有：" + string.Join("、", given) + "）",
                            nodes[0].Offset);
                    }
                    continue;
                }
            }

            // A slot whose parameter is a Template<TItem>: its children are a template, built for each item the component shows.
            if (member != null && _binder!.ContextOf(member.Type) != null)
            {
                EmitTemplateFactory(v, name, nodes, ctx);
                continue;
            }
            // @template on a child of a slot that is no template parameter: the data it names would be nowhere. Said once here,
            // and taken off the control, which is content like any other.
            var plain = new List<ArzNode>(nodes.Count);
            foreach (var node in nodes)
            {
                if (node is ArzElement { } written && DirectiveOf(written, "template") is { } directive)
                {
                    Warn("ARZ0002", "组件 '" + tag.Name + "' 的插槽 '" + name + "' 不是模板参数，拿不到 @template 的数据：把参数声明为 Template<T>（[Param] public Template<行数据的类型>? " +
                                   name + " { get; set; }），组件里用 @" + name + "(item) 显示它", directive.Offset);
                    plain.Add(WithoutDirectives(written));
                    continue;
                }
                plain.Add(node);
            }
            EmitSlotFactory(v, name, AsksAgain(tag, name), plain, ctx);
        }
    }

    /// <summary>The directive of a kind (<c>slot</c>, <c>template</c>) an element is written with, where it is written with one.</summary>
    private static ArzDirectiveAttribute? DirectiveOf(ArzElement element, string kind)
        => element.Attributes.OfType<ArzDirectiveAttribute>().FirstOrDefault(attribute => attribute.Kind == kind);

    /// <summary>
    /// The element without the directives that said where it goes (<c>@slot</c>) and what it is (<c>@template</c>): the
    /// control it is has neither. What it says of itself is kept.
    /// </summary>
    private static ArzElement WithoutDirectives(ArzElement element)
    {
        var copy = new ArzElement { Tag = element.Tag, Offset = element.Offset, CloseOffset = element.CloseOffset };
        copy.Attributes.AddRange(element.Attributes.Where(attribute => attribute is not ArzDirectiveAttribute { Kind: "slot" or "template" }));
        copy.Children.AddRange(element.Children);
        return copy;
    }

    /// <summary>
    /// The template a component is given for a slot (<c>@template="row"</c> on the element that is it, where the slot's
    /// parameter is a <c>Template&lt;TItem&gt;</c>): a function that builds the root control of one item, in the scope the
    /// component hands it and with the signal that says the item changed — what looks at the item runs again in place
    /// then. Unlike a slot (<see cref="EmitSlotFactory"/>) it is not gone into again during a hot reload: the component
    /// shows it where it will.
    /// </summary>
    private void EmitTemplateFactory(string v, string property, List<ArzNode> nodes, Ctx ctx)
    {
        var written = nodes.Select(node => node is ArzElement { } element
            ? (Node: node, Element: element, Directive: DirectiveOf(element, "template"))
            : (Node: node, Element: (ArzElement?)null, Directive: (ArzDirectiveAttribute?)null)).ToList();
        var first = written.Where(pair => pair.Directive != null).Select(pair => pair.Directive).FirstOrDefault();
        var name = first?.Value ?? "__row";
        if (first != null && (name.Length == 0 || !ArzLex.IsIdentStart(name[0]) || !name.Skip(1).All(ArzLex.IsIdentPart)))
        {
            Warn("ARZ0002", "@template 的值是这一行的数据的名字，应是一个标识符，例如 @template=\"row\"", first.Offset);
            name = "__row";
        }
        foreach (var (_, _, directive) in written)
        {
            if (directive == null || directive.Value == name || directive == first) continue;
            Warn("ARZ0002", "同一个插槽里的 @template 要用同一个名字：这里是 \"" + directive.Value + "\"，第一个是 \"" + first!.Value + "\"", directive.Offset);
        }

        var scope = Id("__s");
        var version = Id("__v");
        Unmap();
        L(v + "." + property + " = (" + scope + ", " + version + ", " + name + ") =>");
        L("{");
        EmitSlotBody(written.Select(pair => pair.Element != null ? (ArzNode)WithoutDirectives(pair.Element) : pair.Node).ToList(),
            new Ctx { Scope = scope, Item = name, ItemVer = version });
        L("};");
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
        EmitSlotBody(nodes, inner);
        L("});");
    }

    /// <summary>What a slot factory, or a template, gives back: the one root control of the content, or a Panel that holds each.</summary>
    private void EmitSlotBody(List<ArzNode> nodes, Ctx inner)
    {
        if (nodes.Count == 1 && nodes[0] is ArzElement single)
        {
            var control = EmitElement(single, inner);
            Unmap();
            L(inner.Scope + ".RunPending();");
            L("return " + control + ";");
        }
        else
        {
            var panel = Id("__c");
            var list = Id("__l");
            L("var " + panel + " = new " + ArzTarget.Global(ArzTarget.Panel) + "();");
            L("var " + list + " = " + Rt + ".ChildList.Of((" + ArzTarget.Global(ArzTarget.Panel) + ")" + panel + ");");
            inner.List = list;
            EmitUnits(nodes, inner, panel, Place.Children, "Children");
            Unmap();
            L(inner.Scope + ".RunPending();");
            L("return " + panel + ";");
        }
    }

    /// <summary>
    /// The expression of a piece of the markup as a call of a template the component was given (<c>@Row(item)</c>): the
    /// call, or null where it is none. <c>Said</c> is true where it was one and is not as it should be, which is said
    /// here: called inside a larger expression (<paramref name="whole"/> false), or called with something the template is
    /// not for.
    /// </summary>
    private (ArzTemplateCall? Call, bool Said) TemplateCall(string code, int codeOffset, int offset, bool whole)
    {
        if (_binder == null) return (null, false);
        var call = _binder.TemplateCall(_file, code, codeOffset, out var inside, out var error);
        if (call != null && !whole) inside = true;
        if (inside) Warn("ARZ0002", "模板调用 @Row(item) 要单独写：作为子内容，或作为 Child 这类要一个控件的属性的值。它给的是一个控件，不能再用在表达式里", offset);
        else if (error != null) Warn("ARZ0002", error, offset);
        return inside || error != null ? (null, true) : (call, false);
    }

    /// <summary>
    /// Shows a template the component was given for one item in <paramref name="host"/> (<c>@Row(item)</c>). In the row
    /// whose item it is (<c>@Row(item)</c> inside the <c>@template="item"</c> that is it), it is shown once, in a scope of
    /// the row's, and what looks at the item runs again in place when the item changed. Elsewhere it is an effect of the
    /// scope around it (<paramref name="code"/> is the expression as it was written, for what it reads): shown on a scope
    /// of its own each time what it is called with changes, and what was shown before is let go of then.
    /// </summary>
    private void Show(ArzTemplateCall call, Ctx ctx, string host, string code)
    {
        var template = U(call.Template, call.TemplateOffset);
        var item = U(call.Item, call.ItemOffset);
        // In place: the effect reads the template, and nothing else — not the version of the row's item, which the effects
        // inside the template read, each for what it looks at.
        if (ctx.Item != null && ctx.ItemVer != null && call.Item == ctx.Item)
        {
            if (call.TemplateOffset >= 0) Map(call.TemplateOffset);
            L(ctx.Scope + ".Effect(() => { " + host + ".Show(" + template + ", " + ctx.Scope + ", " + ctx.ItemVer + ", " + item + "); }, " + ArzCode.Str(Explained(call.Template, call.TemplateOffset)) + ");");
            return;
        }
        if (call.TemplateOffset >= 0) Map(call.TemplateOffset);
        L(Effect(ctx, code, host + ".Show(" + template + ", () => " + item + ")", call.Template, call.TemplateOffset));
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
        // A template is shown, not read as text: @Row(item) inside "text @Row(item)" is said here.
        foreach (var part in text.Parts)
        {
            if (part.IsExpr) TemplateCall(part.Text, part.CodeOffset, part.Offset, whole: false);
        }
        Map(text.Parts[0].Offset);
        L(Effect(ctx, text.Expression, target + "." + property + " = " + Tracked(text), property, text.Parts[0].Offset));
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
            var part = text.Parts[0];
            var (call, said) = TemplateCall(part.Text, part.CodeOffset, part.Offset, whole: true);
            var host = Id("__c");
            // A template shown for one item (@Row(item)) has a host of its own; nothing is put where what was wrong with the call was said.
            L("var " + host + " = new " + Rt + (call != null || said ? ".TemplateHost(" + ctx.Scope + ")" : ".ArazorHost()") + ";");
            L(node + ".Bind(" + host + ");");
            AddTo(parent, host, place, ctx);
            if (call != null) Show(call, ctx, host, text.Expression);
            else if (!said)
            {
                Map(part.Offset);
                L(Effect(ctx, text.Expression, host + ".Child = " + Rt + ".ArazorRuntime.ToControl(" + Tracked(text) + ")", "Child", part.Offset));
            }
        }
        else if (text != null)
        {
            var node = NewNode(ref previous);
            var control = Id("__c");
            L("var " + control + " = new " + ArzTarget.Global(ArzTarget.TextBlock) + "();");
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
            var part = text.Parts[0];
            var (call, said) = TemplateCall(part.Text, part.CodeOffset, part.Offset, whole: true);
            if (call != null || said)
            {
                // A template shown for one item (@Row(item)) has a host of its own; nothing is put where what was wrong with the call was said.
                var host = Id("__c");
                L("var " + host + " = new " + Rt + ".TemplateHost(" + ctx.Scope + ");");
                Unmap();
                L(parent + "." + property + " = " + host + ";");
                if (call != null) Show(call, ctx, host, text.Expression);
            }
            else
            {
                Map(part.Offset);
                L(Effect(ctx, text.Expression, parent + "." + property + " = " + Rt + ".ArazorRuntime.ToControl(" + Tracked(text) + ")", property, part.Offset));
            }
        }
        else if (text != null && stringsAllowed)
        {
            EmitText(parent, property, text, ctx);
        }
        else if (text != null)
        {
            var control = Id("__c");
            L("var " + control + " = new " + ArzTarget.Global(ArzTarget.TextBlock) + "();");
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
