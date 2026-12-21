using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Xunit;

namespace LogLens.Tests;

public sealed class ScreenshotTests
{
    [AvaloniaFact]
    public void Saves_the_sample_screenshot_when_requested()
    {
        var output = Environment.GetEnvironmentVariable("LOGLENS_SCREENSHOT_PATH");
        if (string.IsNullOrWhiteSpace(output)) return;

        var directory = Path.Combine(Path.GetTempPath(), "LogLensDemo");
        Directory.CreateDirectory(directory);
        var workerPath = Path.Combine(directory, "worker.log");
        var appPath = Path.Combine(directory, "app.log");
        File.WriteAllText(workerPath, "2026-12-17 11:39:54 INFO  worker ready\n2026-12-17 11:39:59 INFO  polled 3 jobs\n");
        File.WriteAllText(appPath, string.Join("\n", new[]
        {
            "2026-12-17 11:40:01.204 INFO  server listening on :8080",
            "2026-12-17 11:40:02.118 DEBUG loaded 14 routes",
            "2026-12-17 11:40:03.667 INFO  GET /api/items 200 18ms",
            "2026-12-17 11:40:04.903 WARN  slow request GET /api/search 1208ms",
            "2026-12-17 11:40:05.233 ERROR database connection lost",
            "    at LogLens.Demo.Db.Execute(...)",
            "2026-12-17 11:40:06.001 INFO  retrying database connection",
            "2026-12-17 11:40:06.512 INFO  database connection restored",
        }) + "\n");

        var (window, view) = LensUi.OpenFreshApp();
        LensUi.OpenFile(window, view, workerPath);
        LensUi.OpenFile(window, view, appPath);
        TestUi.Settle(window);

        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(output, PngBitmapEncoderOptions.Default);
        Assert.True(File.Exists(output));
        window.Close();
    }
}
