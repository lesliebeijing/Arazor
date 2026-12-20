using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Xunit;

namespace Zipster.Tests;

public sealed class ScreenshotTests
{
    private const string Readme = """
        # Zipster

        A WinRAR-style archive manager built with Arazor.

        ## What it does

        - Browse ZIP, TAR, TAR.GZ, GZ, 7Z and RAR archives
        - Preview text entries before extracting
        - Extract a selection or everything with Zip Slip protection
        - Create ZIP, TAR and TAR.GZ archives with a compression preset
        - Delete ZIP entries and verify CRC32 checksums

        ## Try it

            dotnet run --project samples/Zipster/Zipster.csproj

        Double-click a folder to walk through the archive without
        extracting anything: the address bar follows your path.
        """;

    [AvaloniaFact]
    public async Task Saves_the_sample_screenshot_when_requested()
    {
        var output = Environment.GetEnvironmentVariable("ZIPSTER_SCREENSHOT_PATH");
        if (string.IsNullOrWhiteSpace(output)) return;

        using var temp = new TempDirectory("zipster-shot-");
        temp.Write("files/README.md", Readme);
        temp.Write("files/CHANGELOG.md", "# Changelog\n\n## 1.0.0\n\n- First public drop of Zipster.\n- Added 7Z and RAR reading.\n");
        temp.Write("files/LICENSE", "MIT License\n\nCopyright (c) 2026 Zipster sample\n");
        temp.Write("files/src/MainWindow.cs", "using Avalonia.Controls;\n\nnamespace Zipster;\n\npublic sealed class MainWindow : Window\n{\n}\n");
        temp.Write("files/src/MainView.arazor", "@using Zipster.Components\n\n<Panel>\n    <MainContent />\n</Panel>\n");
        temp.Write("files/docs/guide.md", "# User guide\n\n1. Open an archive.\n2. Pick an entry to preview it.\n3. Extract it with the toolbar.\n");
        temp.Write("files/docs/format-matrix.md", "# Formats\n\n| Format | Read | Write |\n|---|---|---|\n| ZIP | yes | yes |\n| RAR | yes | no |\n| 7Z | yes | no |\n");
        temp.Write("files/docs/shortcuts.txt", "Ctrl/Cmd+O  open archive\nCtrl/Cmd+Shift+O  open folder\nBackspace  go up\n");
        Directory.CreateDirectory(temp.PathOf("files/assets"));
        temp.WriteBytes("files/assets/logo.png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0]);

        var sources = new[] { "README.md", "CHANGELOG.md", "LICENSE", "src", "docs", "assets" }
            .Select(name => temp.PathOf("files/" + name))
            .ToList();
        var archive = temp.PathOf("Zipster-release.zip");
        await ArchiveService.CreateAsync(archive, ArchiveKind.Zip, CompressionPreset.Normal, sources);

        var (window, view) = TestUi.Open();
        try
        {
            await view.OpenArchiveAsync(archive);
            TestUi.Settle(window);

            var readme = view.Rows.Single(row => row.Name == "README.md");
            await view.SelectRowAsync(readme);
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
