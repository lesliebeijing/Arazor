using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Inkstone.Tests;

internal static class TestData
{
    public const string FileEnvironmentVariable = "INKSTONE_FILE";
    public const string ScreenshotEnvironmentVariable = "INKSTONE_SCREENSHOT_PATH";

    public static string NewDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "InkstoneTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    public static string NewMarkdownFile(string text = "", string name = "note.md")
    {
        var path = Path.Combine(NewDirectory(), name);
        File.WriteAllText(path, text);
        return path;
    }

    public static void SetFile(string path) => Environment.SetEnvironmentVariable(FileEnvironmentVariable, path);

    public static void ClearFile() => Environment.SetEnvironmentVariable(FileEnvironmentVariable, null);

    public static string LogoPath() => Path.Combine(RepositoryRoot(), "demo", "Arazor.Demo", "Assets", "logo.png");

    public static string RepositoryRootForTests() => RepositoryRoot();

    private static string RepositoryRoot()
    {
        var directory = AppContext.BaseDirectory;
        while (directory != null && !File.Exists(Path.Combine(directory, "Arazor.slnx")))
            directory = Path.GetDirectoryName(directory);
        return directory ?? throw new FileNotFoundException("Arazor.slnx");
    }
}
