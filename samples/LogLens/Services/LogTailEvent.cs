using LogLens.Models;

namespace LogLens.Services;

public enum LogTailEventKind
{
    Lines,
    CaughtUp,
    Truncated,
    Missing,
    Reappeared,
    Error,
    Recovered,
}

public sealed record LogTailEvent(LogTailEventKind Kind, IReadOnlyList<LogLine> Lines, string? Message = null)
{
    public static LogTailEvent ForLines(IReadOnlyList<LogLine> lines)
        => new(LogTailEventKind.Lines, lines);

    public static LogTailEvent ForStatus(LogTailEventKind kind, string message)
        => new(kind, Array.Empty<LogLine>(), message);

    public static LogTailEvent ForError(string message)
        => new(LogTailEventKind.Error, Array.Empty<LogLine>(), message);
}
