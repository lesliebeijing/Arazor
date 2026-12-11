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
}

internal abstract class ArzAttribute
{
    public string Name = "";
    public int Offset;
}

internal sealed class ArzLiteralAttribute : ArzAttribute
{
    public string Value = "";
}

internal sealed class ArzBoundAttribute : ArzAttribute
{
    /// <summary>C# expression (already merged into a concatenation for mixed literal/expression values).</summary>
    public string Code = "";
}

internal sealed class ArzEventAttribute : ArzAttribute
{
    public string Event = "";
    public string Handler = "";
}

internal sealed class ArzBindAttribute : ArzAttribute
{
    public string? Property;
    public string Target = "";
    public string? EventOverride;
}

internal sealed class ArzDirectiveAttribute : ArzAttribute
{
    /// <summary>key | ref | slot | content | template | autofocus (the last one is a flag and has no value)</summary>
    public string Kind = "";
    public string Value = "";
}

internal sealed class ArzElement : ArzNode
{
    public string Tag = "";
    public List<ArzAttribute> Attributes = new List<ArzAttribute>();
    public List<ArzNode> Children = new List<ArzNode>();
}

internal sealed class ArzBranch
{
    public string? Condition;
    public List<ArzNode> Children = new List<ArzNode>();
    public int Offset;
}

internal sealed class ArzIf : ArzNode
{
    public List<ArzBranch> Branches = new List<ArzBranch>();
}

internal sealed class ArzForeach : ArzNode
{
    public string ItemName = "";
    public string ItemsCode = "";
    public string? KeyCode;
    public List<ArzNode> Children = new List<ArzNode>();
}

internal sealed class ArzDocument
{
    public List<string> Usings = new List<string>();
    public string? Namespace;
    /// <summary>Accessibility of the generated partial class (<c>@accessibility public|internal</c>). Public by default.</summary>
    public string Accessibility = "public";
    public string Code = "";
    public int CodeOffset;
    public ArzElement? Root;
}

internal readonly struct ArzDiagnostic
{
    public readonly string Id;
    public readonly string Message;
    public readonly int Offset;

    public ArzDiagnostic(string id, string message, int offset)
    {
        Id = id;
        Message = message;
        Offset = offset;
    }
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
