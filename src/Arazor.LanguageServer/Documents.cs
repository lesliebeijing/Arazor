using System;
using System.Collections.Generic;

namespace Arazor.LanguageServer;

/// <summary>A place in a document as the protocol counts it: lines and characters from zero, characters in UTF-16 units.</summary>
public readonly record struct TextPosition(int Line, int Character);

/// <summary>A part of a document, from <see cref="Start"/> up to but not including <see cref="End"/>.</summary>
public readonly record struct TextRange(TextPosition Start, TextPosition End)
{
    public static TextRange Of(TextPosition position) => new(position, position);
}

/// <summary>A change to a document: <see cref="Text"/> replaces the range, or the whole document when the range is null.</summary>
public sealed record TextChange(TextRange? Range, string Text);

/// <summary>
/// The text of one open document, and what it takes to go between offsets (what the parser counts) and positions
/// (what the editor counts). Both are UTF-16 units, so a document with Chinese text and emoji in it needs no
/// conversion beyond finding the line.
/// </summary>
public sealed class DocumentText
{
    private readonly int[] _lineStarts;

    private DocumentText(string text, int[] lineStarts, int version)
    {
        Text = text;
        _lineStarts = lineStarts;
        Version = version;
    }

    public string Text { get; }

    /// <summary>What the editor gave for it, or -1 when it came from somewhere else.</summary>
    public int Version { get; }

    public static DocumentText Create(string text, int version = -1)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') starts.Add(i + 1);
        }
        return new DocumentText(text, starts.ToArray(), version);
    }

    public int LineCount => _lineStarts.Length;

    /// <summary>Where a line begins, not counting the characters that end the one before it.</summary>
    public int LineStart(int line) => _lineStarts[line];

    /// <summary>Where a line's text ends, before its line break.</summary>
    public int LineEnd(int line)
    {
        var end = line + 1 < _lineStarts.Length ? _lineStarts[line + 1] : Text.Length;
        if (end > _lineStarts[line] && Text[end - 1] == '\n') end--;
        if (end > _lineStarts[line] && Text[end - 1] == '\r') end--;
        return end;
    }

    /// <summary>The offset of a position. A position outside the text is the nearest one that is in it.</summary>
    public int OffsetAt(TextPosition position)
    {
        var line = Math.Clamp(position.Line, 0, _lineStarts.Length - 1);
        var start = _lineStarts[line];
        return Math.Clamp(start + Math.Max(position.Character, 0), start, LineEnd(line));
    }

    public TextPosition PositionAt(int offset)
    {
        offset = Math.Clamp(offset, 0, Text.Length);
        var lo = 0;
        var hi = _lineStarts.Length - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) >> 1;
            if (_lineStarts[mid] <= offset) lo = mid;
            else hi = mid - 1;
        }
        return new TextPosition(lo, Math.Min(offset - _lineStarts[lo], LineEnd(lo) - _lineStarts[lo]));
    }

    public TextRange RangeOf(int offset, int length)
        => new(PositionAt(offset), PositionAt(Math.Min(offset + Math.Max(length, 0), Text.Length)));

    /// <summary>Applies one change. The changes of a notification come in order, each to the text the one before left.</summary>
    public DocumentText Apply(TextChange change, int version)
    {
        if (change.Range is not { } range) return Create(change.Text, version);
        var start = OffsetAt(range.Start);
        var end = OffsetAt(range.End);
        return Create(Text.Substring(0, start) + change.Text + Text.Substring(end), version);
    }
}
