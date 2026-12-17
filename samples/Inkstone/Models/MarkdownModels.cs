namespace Inkstone.Models;

/// <summary>One block in the rendered note. The parser assigns keys that are stable across edits.</summary>
public abstract record MdBlock
{
    public string Key { get; init; } = "";
}

public sealed record MdHeading(int Level, IReadOnlyList<MdInline> Inlines) : MdBlock;

public sealed record MdParagraph(IReadOnlyList<MdInline> Inlines) : MdBlock;

public sealed record MdCode(string Language, string Code) : MdBlock;

public sealed record MdQuote(IReadOnlyList<MdInline> Inlines) : MdBlock;

public sealed record MdList(bool Ordered, IReadOnlyList<MdListItem> Items) : MdBlock;

public sealed record MdListItem(string Marker, IReadOnlyList<MdInline> Inlines);

public sealed record MdRule : MdBlock;

public sealed record MdImageBlock(
    string Alt,
    string Source,
    string? Title,
    string? ResolvedPath,
    bool IsRemote) : MdBlock;

public abstract record MdInline;

public sealed record MdText(string Text) : MdInline;

public sealed record MdStrong(IReadOnlyList<MdInline> Inlines) : MdInline;

public sealed record MdEmphasis(IReadOnlyList<MdInline> Inlines) : MdInline;

public sealed record MdCodeSpan(string Code) : MdInline;

public sealed record MdLink(string Url, IReadOnlyList<MdInline> Inlines) : MdInline;

public sealed record MdImageInline(
    string Alt,
    string Source,
    string? Title,
    string? ResolvedPath,
    bool IsRemote) : MdInline;

public sealed record MdHardBreak : MdInline;
