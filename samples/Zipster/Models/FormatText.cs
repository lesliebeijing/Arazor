using System.Globalization;

namespace Zipster;

public static class FormatText
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    public static string Size(long bytes)
    {
        if (bytes < 0) return "—";
        if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";

        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return value.ToString("0.#", CultureInfo.InvariantCulture) + " " + Units[unit];
    }

    public static string Percent(long compressed, long original)
    {
        if (original <= 0 || compressed < 0) return "—";
        var percent = compressed * 100.0 / original;
        return percent.ToString("0", CultureInfo.InvariantCulture) + "%";
    }

    public static string Date(DateTimeOffset value)
    {
        if (value == default) return "—";
        return value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    public static string Count(int count, string unit) => count.ToString(CultureInfo.InvariantCulture) + " " + unit;
}
