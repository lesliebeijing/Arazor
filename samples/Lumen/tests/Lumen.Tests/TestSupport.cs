using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Lumen.Tests;

internal static class TestData
{
    public const string FolderEnvironmentVariable = "LUMEN_FOLDER";
    public const string ScreenshotEnvironmentVariable = "LUMEN_SCREENSHOT_PATH";

    public static string NewDirectory() => TestFiles.NewDirectory("LumenTests");

    public static void SetFolder(string path)
        => Environment.SetEnvironmentVariable(FolderEnvironmentVariable, path);

    public static void ClearFolder()
        => Environment.SetEnvironmentVariable(FolderEnvironmentVariable, null);
}
