using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Arazor.Tests.Fixtures;
using Xunit;

namespace Arazor.Tests;

public sealed class DynamicImageSourceTests
{
    [AvaloniaFact]
    public void Image_source_accepts_a_string_state_and_updates_without_recompiling_markup()
    {
        var directory = AppContext.BaseDirectory;
        while (directory != null && !File.Exists(Path.Combine(directory, "Arazor.slnx")))
            directory = Path.GetDirectoryName(directory);
        Assert.NotNull(directory);
        var firstPath = Path.Combine(directory!, "demo", "Arazor.Demo", "Assets", "logo.png");
        var secondPath = Path.Combine(directory!, "samples", "Lumen", "Screenshot.png");

        var view = new ImageStringSource();
        var window = new Window { Width = 80, Height = 80, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        Assert.NotNull(view.Picture);
        Assert.Null(view.Picture!.Source);

        view.Path = firstPath;
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        var first = view.Picture.Source;
        Assert.NotNull(first);
        Assert.IsAssignableFrom<IImage>(first);

        view.Path = secondPath;
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        Assert.NotNull(view.Picture.Source);
        Assert.NotSame(first, view.Picture.Source);

        view.Path = "";
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        Assert.Null(view.Picture.Source);
        window.Close();
    }
}
