using LogLens.Models;
using LogLens.Services;
using Xunit;

namespace LogLens.Tests;

public sealed class LogTabTests
{
    [Fact]
    public void The_buffer_keeps_only_the_newest_lines_and_counts_what_was_dropped()
    {
        var tab = new LogTab("app.log", capacity: 3);

        tab.AppendLines(Lines(0, 5));

        Assert.Equal(3, tab.BufferedCount);
        Assert.Equal(2, tab.DroppedCount);
        Assert.Equal(5, tab.TotalRead);
        Assert.Equal(new long[] { 2, 3, 4 }, tab.BufferedLines.Select(line => line.Sequence).ToArray());
        Assert.Equal(new long[] { 2, 3, 4 }, tab.VisibleLines.Select(line => line.Sequence).ToArray());
    }

    [Fact]
    public void Filtering_rebuilds_the_visible_list_without_dropping_buffered_lines()
    {
        var tab = new LogTab("app.log", capacity: 10);
        tab.AppendLines(new[]
        {
            new LogLine(0, "info", LogLevel.Info),
            new LogLine(1, "ERROR one", LogLevel.Error),
            new LogLine(2, "debug", LogLevel.Debug),
            new LogLine(3, "WARN two", LogLevel.Warn),
        });

        tab.SetFilter("", LogFilters.Error);
        Assert.Equal(new long[] { 1 }, tab.VisibleLines.Select(line => line.Sequence).ToArray());
        Assert.Equal(4, tab.BufferedCount);

        tab.SetFilter("warn", LogFilters.AllLevels);
        Assert.Equal(new long[] { 3 }, tab.VisibleLines.Select(line => line.Sequence).ToArray());

        tab.SetFilter("", LogFilters.AllLevels);
        Assert.Equal(4, tab.VisibleLines.Count);
    }

    [Fact]
    public void Trimming_the_buffer_also_removes_old_matching_visible_lines()
    {
        var tab = new LogTab("app.log", capacity: 3);
        tab.AppendLines(new[]
        {
            new LogLine(0, "ERROR old", LogLevel.Error),
            new LogLine(1, "info", LogLevel.Info),
            new LogLine(2, "info", LogLevel.Info),
        });
        tab.SetFilter("", LogFilters.Error);
        Assert.Single(tab.VisibleLines);

        tab.AppendLines(new[]
        {
            new LogLine(3, "ERROR new", LogLevel.Error),
            new LogLine(4, "info", LogLevel.Info),
        });

        Assert.Equal(new long[] { 2, 3, 4 }, tab.BufferedLines.Select(line => line.Sequence).ToArray());
        Assert.Equal(new long[] { 3 }, tab.VisibleLines.Select(line => line.Sequence).ToArray());
        Assert.Equal(2, tab.DroppedCount);
    }

    [Fact]
    public void ResetContent_clears_the_buffer_visible_list_and_counts()
    {
        var tab = new LogTab("app.log", capacity: 2);
        tab.AppendLines(Lines(0, 4));

        tab.ResetContent();

        Assert.Empty(tab.BufferedLines);
        Assert.Empty(tab.VisibleLines);
        Assert.Equal(0, tab.DroppedCount);
        Assert.Equal(0, tab.TotalRead);
    }

    private static LogLine[] Lines(long first, int count)
        => Enumerable.Range(0, count)
            .Select(i => new LogLine(first + i, $"line {first + i}", LogLevel.Info))
            .ToArray();
}
