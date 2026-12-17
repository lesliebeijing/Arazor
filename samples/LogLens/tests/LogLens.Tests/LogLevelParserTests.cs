using LogLens.Models;
using LogLens.Services;
using Xunit;

namespace LogLens.Tests;

public sealed class LogLevelParserTests
{
    [Theory]
    [InlineData("2026-12-17 11:40:01 INFO started", LogLevel.Info)]
    [InlineData("2026-12-17 11:40:01 error boom", LogLevel.Error)]
    [InlineData("WARN slow request", LogLevel.Warn)]
    [InlineData("WARNING slow request", LogLevel.Warn)]
    [InlineData("DEBUG value=1", LogLevel.Debug)]
    [InlineData("[TRACE] detail", LogLevel.Trace)]
    [InlineData("FATAL: cannot continue", LogLevel.Fatal)]
    [InlineData("hello world", LogLevel.Unknown)]
    [InlineData("MYINFO message", LogLevel.Unknown)]
    [InlineData("123INFO message", LogLevel.Unknown)]
    [InlineData("INFO: user ERROR message", LogLevel.Info)]
    [InlineData("error_count=1", LogLevel.Unknown)]
    public void Finds_the_earliest_whole_word_level_token(string text, LogLevel expected)
        => Assert.Equal(expected, LogLevelParser.ParseLevel(text));

    [Fact]
    public void Tokens_beyond_the_prefix_are_ignored()
    {
        var text = new string(' ', LogLevelParser.PrefixLength) + "ERROR late";

        Assert.Equal(LogLevel.Unknown, LogLevelParser.ParseLevel(text));
    }

    [Fact]
    public void Empty_text_has_no_level()
    {
        Assert.Equal(LogLevel.Unknown, LogLevelParser.ParseLevel(null));
        Assert.Equal(LogLevel.Unknown, LogLevelParser.ParseLevel(""));
    }
}
