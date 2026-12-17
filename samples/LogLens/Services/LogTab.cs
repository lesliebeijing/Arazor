using Arazor.Runtime;
using LogLens.Models;

namespace LogLens.Services;

/// <summary>
/// The UI-facing state of one open log file. All methods are called on the UI thread; the only field the reader
/// touches is <see cref="Paused"/>, which is volatile.
/// </summary>
public sealed class LogTab
{
    public const int DefaultCapacity = 20_000;

    private readonly int _capacity;
    private readonly List<LogLine> _buffer = new();
    private volatile bool _paused;

    public LogTab(string filePath, int capacity = DefaultCapacity)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        FilePath = filePath;
        var title = Path.GetFileName(filePath);
        Title = string.IsNullOrEmpty(title) ? filePath : title;
        _capacity = capacity;
    }

    public Guid Id { get; } = Guid.NewGuid();

    public string FilePath { get; }

    public string Title { get; }

    public int Capacity => _capacity;

    public ReactiveList<LogLine> VisibleLines { get; } = new();

    public string Search { get; private set; } = "";

    public int LevelIndex { get; private set; }

    public bool Paused
    {
        get => _paused;
        set => _paused = value;
    }

    public string Status { get; set; } = "正在读取…";

    public bool InitialLoadComplete { get; set; }

    public bool Closed { get; set; }

    public CancellationTokenSource? Cancellation { get; set; }

    public Task? TailTask { get; set; }

    public Task? ConsumerTask { get; set; }

    public long BufferedCount => _buffer.Count;

    public long DroppedCount { get; private set; }

    public long TotalRead { get; private set; }

    public IReadOnlyList<LogLine> BufferedLines => _buffer;

    /// <summary>Adds a batch, trims the oldest lines, then appends matching new lines to the visible list.</summary>
    public void AppendLines(IReadOnlyList<LogLine> lines)
    {
        if (lines.Count == 0) return;

        TotalRead += lines.Count;
        var oldCount = _buffer.Count;
        for (var i = 0; i < lines.Count; i++) _buffer.Add(lines[i]);

        var excess = Math.Max(0, oldCount + lines.Count - _capacity);
        if (excess > 0)
        {
            _buffer.RemoveRange(0, excess);
            DroppedCount += excess;
            TrimVisible();
        }

        var firstNewKept = Math.Max(0, excess - oldCount);
        for (var i = firstNewKept; i < lines.Count; i++)
        {
            if (Matches(lines[i])) VisibleLines.Add(lines[i]);
        }
    }

    public void SetFilter(string search, int levelIndex)
    {
        var normalized = Math.Clamp(levelIndex, LogFilters.AllLevels, LogFilters.DebugAndAbove);
        if (Search == search && LevelIndex == normalized) return;
        Search = search;
        LevelIndex = normalized;
        RebuildVisible();
    }

    public void RebuildVisible()
    {
        VisibleLines.Clear();
        for (var i = 0; i < _buffer.Count; i++)
        {
            if (Matches(_buffer[i])) VisibleLines.Add(_buffer[i]);
        }
    }

    /// <summary>Clears the buffer and visible lines after truncation or replacement; starts counts over.</summary>
    public void ResetContent()
    {
        _buffer.Clear();
        VisibleLines.Clear();
        DroppedCount = 0;
        TotalRead = 0;
    }

    private bool Matches(LogLine line) => LogFilters.Matches(line, Search, LevelIndex);

    private void TrimVisible()
    {
        if (_buffer.Count == 0)
        {
            VisibleLines.Clear();
            return;
        }

        var oldest = _buffer[0].Sequence;
        while (VisibleLines.Count > 0 && VisibleLines[0].Sequence < oldest)
            VisibleLines.RemoveAt(0);
    }
}
