using SnippetVault.Services;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace SnippetVault.Tests;

internal static class TestData
{
    public static void UseFreshFile()
        => UsePath(Path.Combine(NewDirectory(), "snippets.json"));

    public static string NewDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SnippetVaultTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    public static void UsePath(string path)
        => Environment.SetEnvironmentVariable(SnippetStore.DataPathEnvironmentVariable, path);
}
