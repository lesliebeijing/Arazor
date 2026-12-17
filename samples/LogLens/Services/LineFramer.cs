using System.Text;

namespace LogLens.Services;

/// <summary>
/// Turns a UTF-8 byte stream into complete lines. Partial characters and partial lines stay here until their
/// remaining bytes arrive. A line that is too long is cut and marked instead of growing without bound.
/// </summary>
public sealed class LineFramer
{
    public const int DefaultMaxLineChars = 32_768;
    public const string TruncatedMarker = " … [truncated]";

    private readonly int _maxLineChars;
    private readonly Decoder _decoder = new UTF8Encoding(false, false).GetDecoder();
    private readonly StringBuilder _line = new();
    private char[] _chars = new char[256];
    private bool _truncated;
    private bool _atStart = true;

    public LineFramer(int maxLineChars = DefaultMaxLineChars)
    {
        if (maxLineChars <= 0) throw new ArgumentOutOfRangeException(nameof(maxLineChars));
        _maxLineChars = maxLineChars;
    }

    public bool HasPendingLine => _line.Length > 0 || _truncated;

    public int PendingLength => _line.Length;

    public IReadOnlyList<string> Feed(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0) return Array.Empty<string>();

        var capacity = Encoding.UTF8.GetMaxCharCount(bytes.Length + 4);
        if (_chars.Length < capacity) _chars = new char[Math.Max(capacity, _chars.Length * 2)];
        var count = _decoder.GetChars(bytes, _chars, flush: false);

        var lines = new List<string>();
        for (var i = 0; i < count; i++)
        {
            var value = _chars[i];
            if (_atStart)
            {
                _atStart = false;
                if (value == '\uFEFF') continue;
            }

            if (value == '\n')
            {
                if (_line.Length > 0 && _line[^1] == '\r') _line.Length--;
                if (_truncated) _line.Append(TruncatedMarker);
                lines.Add(_line.ToString());
                _line.Clear();
                _truncated = false;
                continue;
            }

            if (_truncated) continue;
            if (_line.Length >= _maxLineChars)
            {
                _truncated = true;
                continue;
            }
            _line.Append(value);
        }

        return lines;
    }

    public void Reset()
    {
        _decoder.Reset();
        _line.Clear();
        _truncated = false;
        _atStart = true;
    }
}
