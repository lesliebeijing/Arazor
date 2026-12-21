using SnippetVault.Services;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace SnippetVault.Tests;

internal static class TestData
{
    public static void UseFreshFile()
        => UsePath(Path.Combine(NewDirectory(), "snippets.json"));

    public static string NewDirectory() => TestFiles.NewDirectory("SnippetVaultTests");

    public static void UsePath(string path)
        => Environment.SetEnvironmentVariable(SnippetStore.DataPathEnvironmentVariable, path);
}
