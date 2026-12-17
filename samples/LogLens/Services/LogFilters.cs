using LogLens.Models;

namespace LogLens.Services;

public static class LogFilters
{
    public const int AllLevels = 0;
    public const int Error = 1;
    public const int WarnAndAbove = 2;
    public const int InfoAndAbove = 3;
    public const int DebugAndAbove = 4;

    public static string[] LevelChoices { get; } =
    {
        "全部等级",
        "错误",
        "警告及以上",
        "信息及以上",
        "调试及以上",
    };

    public static bool Matches(LogLine line, string? search, int levelIndex)
    {
        if (!string.IsNullOrEmpty(search) &&
            !line.Text.Contains(search, StringComparison.OrdinalIgnoreCase))
            return false;
        return MatchesLevel(line.Level, levelIndex);
    }

    public static bool MatchesLevel(LogLevel level, int levelIndex)
    {
        if (levelIndex <= AllLevels) return true;
        if (level == LogLevel.Unknown) return false;

        var minimum = Math.Clamp(levelIndex, Error, DebugAndAbove) switch
        {
            Error => LogLevel.Error,
            WarnAndAbove => LogLevel.Warn,
            InfoAndAbove => LogLevel.Info,
            _ => LogLevel.Debug,
        };
        return level >= minimum;
    }
}
