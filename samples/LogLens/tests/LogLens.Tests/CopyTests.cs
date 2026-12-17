using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Xunit;

namespace LogLens.Tests;

public sealed class CopyTests
{
    [AvaloniaFact]
    public async Task Copy_selected_line_puts_the_original_text_on_the_clipboard()
    {
        var path = Path.Combine(TestData.NewDirectory(), "copy.log");
        File.WriteAllText(path, "INFO first\nERROR second\n");
        var (window, view) = TestUi.OpenFreshApp();
        TestUi.OpenFile(window, view, path);
        var list = TestUi.Find<ListBox>(window);
        list.SelectedIndex = 1;
        TestUi.Settle(window);

        TestUi.Click(window, TestUi.Button(window, "复制选中"));
        TestUi.WaitUntil(window, () => view.NoticeForTests.Length > 0);

        var clipboard = TopLevel.GetTopLevel(window)?.Clipboard;
        Assert.NotNull(clipboard);
        Assert.Equal("ERROR second", await clipboard!.TryGetTextAsync());
        window.Close();
    }
}
