using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Branch.Tests;

internal static class TestData
{
    public const string DocumentEnvironmentVariable = "BRANCH_DOCUMENT";

    public static void UseFreshDocument()
        => SetDocument(Path.Combine(NewDirectory(), "outline.branch.json"));

    public static void SetDocument(string path)
        => Environment.SetEnvironmentVariable(DocumentEnvironmentVariable, path);

    public static string NewDirectory() => TestFiles.NewDirectory("BranchTests");
}
