namespace LogLens.Models;

public enum LogLevel
{
    Unknown,
    Trace,
    Debug,
    Info,
    Warn,
    Error,
    Fatal,
}

/// <summary>One complete log line. The sequence is increasing inside one tab.</summary>
public sealed record LogLine(long Sequence, string Text, LogLevel Level);
