using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Lumen.Tests;

internal static class TestData
{
    public const string FolderEnvironmentVariable = "LUMEN_FOLDER";
    public const string ScreenshotEnvironmentVariable = "LUMEN_SCREENSHOT_PATH";

    public static string NewDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "LumenTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    public static void SetFolder(string path)
        => Environment.SetEnvironmentVariable(FolderEnvironmentVariable, path);

    public static void ClearFolder()
        => Environment.SetEnvironmentVariable(FolderEnvironmentVariable, null);
}
