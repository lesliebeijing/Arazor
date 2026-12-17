using LogLens.Models;

namespace LogLens.Services;

/// <summary>Finds the earliest whole-word level token in the first 160 characters of a line.</summary>
public static class LogLevelParser
{
    public const int PrefixLength = 160;

    private static readonly (string Token, LogLevel Level)[] Tokens =
    {
        ("FATAL", LogLevel.Fatal),
        ("ERROR", LogLevel.Error),
        ("WARNING", LogLevel.Warn),
        ("WARN", LogLevel.Warn),
        ("INFO", LogLevel.Info),
        ("DEBUG", LogLevel.Debug),
        ("TRACE", LogLevel.Trace),
    };

    public static LogLevel ParseLevel(string? text)
    {
        if (string.IsNullOrEmpty(text)) return LogLevel.Unknown;

        var prefix = text.AsSpan(0, Math.Min(text.Length, PrefixLength));
        for (var i = 0; i < prefix.Length; i++)
        {
            if (i > 0 && IsWordCharacter(prefix[i - 1])) continue;
            foreach (var (token, level) in Tokens)
            {
                if (i + token.Length > prefix.Length) continue;
                if (!prefix.Slice(i, token.Length).Equals(token.AsSpan(), StringComparison.OrdinalIgnoreCase))
                    continue;
                if (i + token.Length < prefix.Length && IsWordCharacter(prefix[i + token.Length]))
                    continue;
                return level;
            }
        }

        return LogLevel.Unknown;
    }

    private static bool IsWordCharacter(char value) => char.IsLetterOrDigit(value) || value == '_';
}
