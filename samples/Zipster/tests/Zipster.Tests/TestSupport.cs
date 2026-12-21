using Xunit;

// One window at a time: the tests open the application.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Zipster.Tests;

internal static class FixturePaths
{
    public static string Rar4 => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Rar4.rar");

    public static string Rar5 => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Rar5.rar");

    public static string SevenZip => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Zipster.7z");
}
