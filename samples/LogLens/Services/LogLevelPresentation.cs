using Avalonia.Media;
using LogLens.Models;

namespace LogLens.Services;

/// <summary>The colour bar shown at the left of a log line.</summary>
public static class LogLevelPresentation
{
    private static readonly IBrush Fatal = new SolidColorBrush(Color.Parse("#EF4444"));
    private static readonly IBrush Error = new SolidColorBrush(Color.Parse("#F87171"));
    private static readonly IBrush Warn = new SolidColorBrush(Color.Parse("#F59E0B"));
    private static readonly IBrush Info = new SolidColorBrush(Color.Parse("#38BDF8"));
    private static readonly IBrush Debug = new SolidColorBrush(Color.Parse("#64748B"));
    private static readonly IBrush Trace = new SolidColorBrush(Color.Parse("#475569"));
    private static readonly IBrush Unknown = new SolidColorBrush(Color.Parse("#334155"));

    public static IBrush Brush(LogLevel level) => level switch
    {
        LogLevel.Fatal => Fatal,
        LogLevel.Error => Error,
        LogLevel.Warn => Warn,
        LogLevel.Info => Info,
        LogLevel.Debug => Debug,
        LogLevel.Trace => Trace,
        _ => Unknown,
    };
}
