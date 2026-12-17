using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace LogLens.Tests;

internal static class TestData
{
    public const string SettingsEnvironmentVariable = "LOGLENS_SETTINGS";

    public static void UseFreshSettings()
        => Environment.SetEnvironmentVariable(
            SettingsEnvironmentVariable, Path.Combine(NewDirectory(), "settings.json"));

    public static string NewDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "LogLensTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}
