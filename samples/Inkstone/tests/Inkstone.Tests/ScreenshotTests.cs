using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Inkstone.Components;
using Xunit;

namespace Inkstone.Tests;

public sealed class ScreenshotTests
{
    [AvaloniaFact]
    public void Saves_the_sample_screenshot_when_requested()
    {
        var output = Environment.GetEnvironmentVariable(TestData.ScreenshotEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(output)) return;

        var directory = TestData.NewDirectory();
        var logo = Path.Combine(FindRepositoryRoot(), "demo", "Arazor.Demo", "Assets", "logo.png");
        File.Copy(logo, Path.Combine(directory, "logo.png"));
        var note = Path.Combine(directory, "inkstone-demo.md");
        File.WriteAllText(note, """
            # 霜降之后

            > 好的工具，是把想法留在纸上的那一下触感。

            这是一个用 **Arazor** 写的本地 Markdown 笔记。它只关心一件事：*写下，然后立刻看见*。

            ![Arazor 标志](logo.png)

            ## 今晚的清单

            - 把窗口调成暖纸色
            - 让代码块像一条安静的河
            - 给图片留一点空白

            1. 打开一篇 `.md`
            2. 修改左边
            3. 看右边

            > 引用也会用一条铜色的线标出来。

            ```csharp
            var note = MarkdownParser.Parse(source);
            PreviewBlocks = note;
            ```

            [了解更多](https://example.com)，或者继续写。

            ---
            """);

        var (window, view) = TestUi.OpenFileApp(note);
        TestUi.WaitUntil(window, () => view.PreviewBlocksForTests.Count > 0);
        TestUi.WaitUntil(window, () => TestUi.FindAll<MarkdownImageBlock>(window).Any(block => block.BitmapForTests != null), 5000);
        TestUi.PumpFor(window, 180);

        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        frame.Save(output, PngBitmapEncoderOptions.Default);
        Assert.True(File.Exists(output));
        window.Close();
    }

    private static string FindRepositoryRoot()
    {
        var directory = AppContext.BaseDirectory;
        while (directory != null && !File.Exists(Path.Combine(directory, "Arazor.slnx")))
            directory = Path.GetDirectoryName(directory);
        return directory ?? throw new FileNotFoundException("Arazor.slnx");
    }
}
