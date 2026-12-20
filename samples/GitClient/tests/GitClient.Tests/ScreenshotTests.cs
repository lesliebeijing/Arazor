using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Xunit;

namespace GitClient.Tests;

public sealed class ScreenshotTests
{
    [AvaloniaFact]
    public async Task Saves_the_sample_screenshot_when_requested()
    {
        var output = Environment.GetEnvironmentVariable("GITCLIENT_SCREENSHOT_PATH");
        if (string.IsNullOrWhiteSpace(output)) return;

        using var repo = await GitTestRepository.CreateAsync();
        repo.Write("readme.md", "hello from the Arazor Git client\n");
        repo.Write("Models/GitCommit.cs", "namespace Demo;\n\npublic sealed record GitCommit(string Subject);\n");
        repo.Write("notes.txt", "draft notes\n");
        await repo.RunAsync("add", "Models/GitCommit.cs");
        var (window, view) = TestUi.Open();
        try
        {
            await view.OpenRepositoryAsync(repo.Root);
            TestUi.Settle(window);
            view.CommitMessage = "Update README and add a commit model";
            var readme = view.Changes.Single(change => change.Path == "readme.md" && !change.IsStaged);
            await view.SelectChangeAsync(readme);
            TestUi.Settle(window);

            var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(output, PngBitmapEncoderOptions.Default);
            Assert.True(File.Exists(output));
        }
        finally
        {
            window.Close();
        }
    }
}
