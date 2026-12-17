using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Xunit;

namespace Forge.Tests;

public sealed class ScreenshotTests
{
    [AvaloniaFact]
    public async Task Saves_the_forge_screenshot_when_requested()
    {
        var output = Environment.GetEnvironmentVariable("FORGE_SCREENSHOT_PATH");
        if (string.IsNullOrWhiteSpace(output)) return;

        using var ui = ForgeUi.Open();
        ui.Window.Width = 1360;
        ui.Window.Height = 860;
        await ui.View.OpenWorkspaceAsync(ui.WorkspacePath);
        TestUi.Settle(ui.Window);
        ui.View.TreeList!.SelectedItem = ui.View.FileRows.First(row => row.Node.Name == "sub");
        TestUi.Settle(ui.Window);
        await ui.View.OpenFileAsync(Path.Combine(ui.WorkspacePath, "sub", "Component.arazor"));
        TestUi.Settle(ui.Window);
        ui.Editor.Document.Text = """
            <Border Padding="18">
                <StackPanel Spacing="10">
                    <TextBlock Text="@Greeting" FontSize="22" />
                    <Button Content="Say hello" @onClick="SayHello" />
                </StackPanel>
            </Border>

            @code {
                [State] public string Greeting { get; set; } = "Hello, Arazor";

                private void SayHello() => Greeting = "Hello from Forge";
            }
            """;
        TestUi.Settle(ui.Window);

        var frame = ui.Window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        frame.Save(output, PngBitmapEncoderOptions.Default);
        Assert.True(File.Exists(output));
    }
}
