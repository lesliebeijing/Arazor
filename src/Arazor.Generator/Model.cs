using System;
using System.Collections.Generic;

namespace Arazor.Generator;

internal abstract class ArzNode
{
    public int Offset;
}

internal sealed class ArzText : ArzNode
{
    public string Value = "";
}

internal sealed class ArzExpression : ArzNode
{
    public string Code = "";

    /// <summary>Where <see cref="Code"/> starts in the file: it is the file's own text, character for character.</summary>
    public int CodeOffset = -1;
}

/// <summary>
/// A piece of the user's C# as the generated file has it: the characters [<see cref="Start"/>, <see cref="Start"/> +
/// <see cref="Length"/>) of the generated text are the <see cref="Length"/> characters the .arazor file has from
/// <see cref="Source"/> on. What the compiler says about them is thus said about an exact place in the file.
/// </summary>
internal readonly struct ArzFragment
{
    public ArzFragment(int start, int length, int source)
    {
        Start = start;
        Length = length;
        Source = source;
    }

    public int Start { get; }

    public int Length { get; }

    public int Source { get; }
}

internal abstract class ArzAttribute
{
    public string Name = "";
    public int Offset;
}

internal sealed class ArzLiteralAttribute : ArzAttribute
{
    public string Value = "";

    /// <summary>Where the value is in the file when it is one piece of text; -1 when it is a flag's or made of several.</summary>
    public int ValueOffset = -1;
}

internal sealed class ArzBoundAttribute : ArzAttribute
{
    /// <summary>C# expression (already merged into a concatenation for mixed literal/expression values).</summary>
    public string Code = "";

    /// <summary>
    /// What the value was made of. The code of an expression part is the file's text from <c>CodeOffset</c> on; the
    /// merged <see cref="Code"/> of several parts is not (quotes and plus signs were added), its parts are.
    /// </summary>
    public IReadOnlyList<ArzPart> Parts = Array.Empty<ArzPart>();
}

internal sealed class ArzEventAttribute : ArzAttribute
{
    public string Event = "";
    public string Handler = "";

    /// <summary>Where <see cref="Handler"/> starts in the file, or -1 when the handler is not the file's own text.</summary>
    public int HandlerOffset = -1;
}

internal sealed class ArzBindAttribute : ArzAttribute
{
    public string? Property;
    public string Target = "";
    public string? EventOverride;

    /// <summary>What <c>@bind:after</c> says runs once the target was written: a method's name, or statements.</summary>
    public string? After;

    /// <summary>Where <see cref="After"/> starts in the file, or -1 when it is not the file's own text.</summary>
    public int AfterOffset = -1;

    /// <summary>Where <see cref="Target"/> starts in the file, or -1 when the target is not the file's own text.</summary>
    public int TargetOffset = -1;

    /// <summary>What <c>@bind:format</c> says: the format the string side of the binding is written with, and read by where the type reads by one.</summary>
    public string? Format;

    /// <summary>Where <see cref="Format"/> starts in the file, or -1 when it is not the file's own text.</summary>
    public int FormatOffset = -1;

    /// <summary>What <c>@bind:converter</c> names, as written: a class with a static <c>Convert</c> and <c>ConvertBack</c>.</summary>
    public string? Converter;

    /// <summary>Where <see cref="Converter"/> starts in the file, or -1 when it is not the file's own text.</summary>
    public int ConverterOffset = -1;
}

internal sealed class ArzDirectiveAttribute : ArzAttribute
{
    /// <summary>key | ref | slot | content | template | autofocus | child (autofocus and child are flags and have no value; so is template in a rule of a @style block)</summary>
    public string Kind = "";
    public string Value = "";

    /// <summary>Where <see cref="Value"/> starts in the file, or -1 when the value is not the file's own text.</summary>
    public int ValueOffset = -1;
}

internal sealed class ArzElement : ArzNode
{
    public string Tag = "";
    public List<ArzAttribute> Attributes = new List<ArzAttribute>();
    public List<ArzNode> Children = new List<ArzNode>();

    /// <summary>
    /// Where the name in the closing tag is written ("<c>Counter</c>" in "<c>&lt;/Counter&gt;</c>"), or -1 when the element closes
    /// itself. It is the name that is there, even where it is not the one the start tag has (ARZ0003 says so).
    /// </summary>
    public int CloseOffset = -1;
}

/// <summary>A constant that a "case" of an <c>@switch</c> is on, and where it is written in the file.</summary>
internal readonly struct ArzCase
{
    public ArzCase(string text, int offset)
    {
        Text = text;
        Offset = offset;
    }

    public string Text { get; }

    public int Offset { get; }
}

internal sealed class ArzBranch
{
    public string? Condition;

    /// <summary>
    /// Where <see cref="Condition"/> starts in the file. -1 for the condition of an @switch branch: that one is made here, out of
    /// <see cref="Tests"/> and the subject, each of which is where the user wrote it.
    /// </summary>
    public int ConditionOffset = -1;

    /// <summary>The constants of the "case" labels a branch of an @switch begins with. Empty everywhere else.</summary>
    public List<ArzCase> Tests = new List<ArzCase>();
    public List<ArzNode> Children = new List<ArzNode>();
    public int Offset;
}

internal sealed class ArzIf : ArzNode
{
    public List<ArzBranch> Branches = new List<ArzBranch>();

    /// <summary>What an @switch is on ("Tab" in "<c>@switch (Tab)</c>"), and where it is written. Null for an @if.</summary>
    public string? Subject;

    public int SubjectOffset = -1;
}

internal sealed class ArzForeach : ArzNode
{
    public string ItemName = "";
    public string ItemsCode = "";
    public string? KeyCode;

    /// <summary>Where <see cref="ItemsCode"/> starts in the file.</summary>
    public int ItemsOffset = -1;

    /// <summary>Where <see cref="KeyCode"/> starts in the file.</summary>
    public int KeyOffset = -1;
    public List<ArzNode> Children = new List<ArzNode>();
}

/// <summary>
/// A design variable of a <c>@theme</c> block: its name, its value as written, and whether it is what the variable is
/// while the dark theme is shown.
/// </summary>
internal sealed class ArzThemeVariable
{
    public string Name = "";
    public string Value = "";
    public int Offset;
    public bool Dark;
}

/// <summary>The <c>@theme</c> block of a style sheet file: the design variables of the application, for the light theme and for the dark one.</summary>
internal sealed class ArzThemeBlock : ArzNode
{
    public List<ArzThemeVariable> Variables = new List<ArzThemeVariable>();
}

internal sealed class ArzDocument
{
    public List<string> Usings = new List<string>();
    public string? Namespace;
    /// <summary>Accessibility of the generated partial class (<c>@accessibility public|internal</c>). Public by default.</summary>
    public string Accessibility = "public";
    /// <summary>The file's <c>@inherits</c>: the base class as it was written, and where its name starts; null where the file has none.</summary>
    public (string Type, int Offset)? Inherits;
    /// <summary>The file's <c>@implements</c>: each interface as it was written, and where its name starts, in the order written.</summary>
    public List<(string Type, int Offset)> Implements = new();
    /// <summary>The file's <c>@typeparam</c>: the type parameters of its class, each by where it is written, in the order written.</summary>
    public List<(string Name, int Offset)> TypeParameters = new();
    /// <summary>The <c>where</c> constraints written after a type parameter (<c>where T : class, new()</c>), in the order written.</summary>
    public List<(string Name, string Text, int Offset)> TypeConstraints = new();
    public string Code = "";
    public int CodeOffset;
    public ArzElement? Root;

    /// <summary>What the <c>@style</c> block says: a rule an element (the nested rules in its children), and whatever else is in it, to be said so.</summary>
    public List<ArzNode> Styles = new List<ArzNode>();

    /// <summary>Where the "<c>@</c>" of the <c>@style</c> block is, or -1 where the file has none.</summary>
    public int StyleOffset = -1;

    /// <summary>Where the "<c>}</c>" of the <c>@style</c> block ends, or -1 where the file has none.</summary>
    public int StyleEnd = -1;

    /// <summary>The <c>@theme</c> block of the file, where it has one: its design variables.</summary>
    public ArzThemeBlock? Theme;

    /// <summary>
    /// True of a file that has a <c>@style</c> or a <c>@theme</c> block and no markup: a style sheet, made into a class of
    /// <c>StyleSheet</c>, not a component.
    /// </summary>
    public bool IsStyleSheet;

    /// <summary>
    /// True of a file that has a <c>@code</c> block and no markup at all: a store, made into a class of <c>ArazorStore</c> —
    /// state, computed values and effects with no view.
    /// </summary>
    public bool IsStore;

    /// <summary>
    /// Every piece of markup the file has at its top: its rules, then its view. What a tag or an attribute of the
    /// file is written in is under one of these, whichever of the two it is for.
    /// </summary>
    public IEnumerable<ArzNode> Markup => Root == null ? Styles : Styles.Append<ArzNode>(Root);
}

/// <summary>What to write in a file in place of <paramref name="Length"/> characters from <paramref name="Offset"/>: one edit of a fix.</summary>
internal readonly struct ArzEdit
{
    public readonly int Offset;
    public readonly int Length;
    public readonly string Text;

    public ArzEdit(int offset, int length, string text)
    {
        Offset = offset;
        Length = length;
        Text = text;
    }
}

/// <summary>
/// A change to the file that takes a diagnostic away, the same whatever was meant: a comment of C# made one of Razor's,
/// a closing tag made to match, a property renamed to the one meant. Offered by an editor next to what it says.
/// Several fixes may answer to one diagnostic (each name it could be), each with its own edits.
/// </summary>
internal sealed class ArzFix
{
    public readonly string Title;
    public readonly IReadOnlyList<ArzEdit> Edits;

    public ArzFix(string title, params ArzEdit[] edits)
    {
        Title = title;
        Edits = edits;
    }
}

internal readonly struct ArzDiagnostic
{
    public readonly string Id;
    public readonly string Message;
    public readonly int Offset;

    /// <summary>Of what is certainly not what was meant, but may be: said as a warning, and the build goes on.</summary>
    public readonly bool IsWarning;

    /// <summary>How many characters of the file it is about, for it to be underlined whole; one where only a place is said.</summary>
    public readonly int Length;

    /// <summary>
    /// What takes this away where that is mechanical, with what to call each; empty where what was meant is not to be
    /// guessed. More than one where several names could be meant.
    /// </summary>
    public readonly IReadOnlyList<ArzFix> Fixes;

    public ArzDiagnostic(string id, string message, int offset, bool isWarning = false, int length = 1, params ArzFix[] fixes)
    {
        Id = id;
        Message = message;
        Offset = offset;
        IsWarning = isWarning;
        Length = length;
        Fixes = fixes;
    }

    /// <summary>True where nothing takes it away: the one who wrote it has to say what was meant.</summary>
    public bool HasFix => Fixes.Count > 0;
}

internal sealed class ArzParseException : Exception
{
    public int Offset { get; }

    public ArzParseException(string message, int offset) : base(message)
    {
        Offset = offset;
    }
}

/// <summary>One parsed .arazor file. Equality is by path + source text, which is what drives incremental caching.</summary>
internal sealed class ArzFile : IEquatable<ArzFile?>
{
    public static readonly ArzFile None = new ArzFile(string.Empty, string.Empty, null, null, Array.Empty<ArzDiagnostic>());

    public string Path { get; }
    public string Source { get; }
    public string? RootNamespace { get; }
    public ArzDocument? Document { get; }
    public IReadOnlyList<ArzDiagnostic> Diagnostics { get; }

    public bool IsNone => ReferenceEquals(this, None);

    private ArzFile(string path, string source, string? rootNamespace, ArzDocument? document, IReadOnlyList<ArzDiagnostic> diagnostics)
    {
        Path = path;
        Source = source;
        RootNamespace = rootNamespace;
        Document = document;
        Diagnostics = diagnostics;
    }

    public static ArzFile Parse(string path, string source, string? rootNamespace)
    {
        ArzDocument? document;
        List<ArzDiagnostic> diagnostics;
        try
        {
            var result = ArzParser.Parse(source, path);
            document = result.Document;
            diagnostics = result.Diagnostics;
        }
        catch (ArzParseException ex)
        {
            document = null;
            diagnostics = new List<ArzDiagnostic> { new ArzDiagnostic("ARZ0001", ex.Message, ex.Offset) };
        }
        catch (Exception ex)
        {
            document = null;
            diagnostics = new List<ArzDiagnostic> { new ArzDiagnostic("ARZ0001", "解析失败: " + ex.Message, 0) };
        }
        return new ArzFile(path, source, rootNamespace, document, diagnostics);
    }

    public bool Equals(ArzFile? other)
    {
        if (ReferenceEquals(this, other)) return true;
        return other is not null
            && string.Equals(Path, other.Path, StringComparison.Ordinal)
            && string.Equals(Source, other.Source, StringComparison.Ordinal)
            && string.Equals(RootNamespace, other.RootNamespace, StringComparison.Ordinal);
    }

    public override bool Equals(object? obj) => Equals(obj as ArzFile);

    public override int GetHashCode()
    {
        unchecked
        {
            var hash = StringComparer.Ordinal.GetHashCode(Path ?? string.Empty);
            hash = (hash * 31) ^ StringComparer.Ordinal.GetHashCode(Source ?? string.Empty);
            hash = (hash * 31) ^ (RootNamespace?.GetHashCode() ?? 0);
            return hash;
        }
    }
}
