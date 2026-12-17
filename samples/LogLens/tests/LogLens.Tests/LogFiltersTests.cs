using LogLens.Models;
using LogLens.Services;
using Xunit;

namespace LogLens.Tests;

public sealed class LogFiltersTests
{
    [Fact]
    public void Search_is_a_case_insensitive_substring_of_the_line()
    {
        var line = new LogLine(0, "Error happened", LogLevel.Error);

        Assert.True(LogFilters.Matches(line, "ERROR", LogFilters.AllLevels));
        Assert.True(LogFilters.Matches(line, "happened", LogFilters.AllLevels));
        Assert.False(LogFilters.Matches(line, "story", LogFilters.AllLevels));
        Assert.False(LogFilters.Matches(line, "missing", LogFilters.AllLevels));
    }

    [Theory]
    [InlineData("Info message", LogLevel.Info, false)]
    [InlineData("Error message", LogLevel.Error, true)]
    [InlineData("Warning message", LogLevel.Warn, false)]
    public void Search_and_level_are_combined(string text, LogLevel level, bool expectedAtErrorLevel)
    {
        var line = new LogLine(0, text, level);

        Assert.Equal(expectedAtErrorLevel, LogFilters.Matches(line, "message", LogFilters.Error));
        Assert.False(LogFilters.Matches(line, "missing", LogFilters.AllLevels));
        Assert.True(LogFilters.Matches(line, "", LogFilters.AllLevels));
    }

    [Fact]
    public void Level_indices_follow_the_documented_thresholds()
    {
        Assert.True(LogFilters.MatchesLevel(LogLevel.Unknown, LogFilters.AllLevels));
        Assert.False(LogFilters.MatchesLevel(LogLevel.Unknown, LogFilters.Error));
        Assert.False(LogFilters.MatchesLevel(LogLevel.Trace, LogFilters.DebugAndAbove));

        Assert.True(LogFilters.MatchesLevel(LogLevel.Debug, LogFilters.DebugAndAbove));
        Assert.False(LogFilters.MatchesLevel(LogLevel.Debug, LogFilters.InfoAndAbove));
        Assert.True(LogFilters.MatchesLevel(LogLevel.Info, LogFilters.InfoAndAbove));
        Assert.False(LogFilters.MatchesLevel(LogLevel.Info, LogFilters.WarnAndAbove));
        Assert.True(LogFilters.MatchesLevel(LogLevel.Warn, LogFilters.WarnAndAbove));
        Assert.False(LogFilters.MatchesLevel(LogLevel.Warn, LogFilters.Error));
        Assert.True(LogFilters.MatchesLevel(LogLevel.Error, LogFilters.Error));
        Assert.True(LogFilters.MatchesLevel(LogLevel.Fatal, LogFilters.Error));
    }
}
