using FlowDeck.Services;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace FlowDeck.Tests;

internal static class TestData
{
    public static void UseFreshFile()
        => Environment.SetEnvironmentVariable(
            FlowDeckStore.DataPathEnvironmentVariable, Path.Combine(NewDirectory(), "workspace.json"));

    public static string UseNewFile()
    {
        var path = Path.Combine(NewDirectory(), "workspace.json");
        Environment.SetEnvironmentVariable(FlowDeckStore.DataPathEnvironmentVariable, path);
        return path;
    }

    public static string NewDirectory() => TestFiles.NewDirectory("FlowDeckTests");
}
