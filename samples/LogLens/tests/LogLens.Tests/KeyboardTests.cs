using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Xunit;

namespace LogLens.Tests;

public sealed class KeyboardTests
{
    [AvaloniaFact]
    public void Command_F_focuses_the_search_box()
    {
        var path = Path.Combine(TestData.NewDirectory(), "keyboard.log");
        File.WriteAllText(path, "INFO one\n");
        var (window, view) = LensUi.OpenFreshApp();
        LensUi.OpenFile(window, view, path);
        view.LogList!.Focus();
        TestUi.Settle(window);

        TestUi.Key(window, PhysicalKey.F, RawInputModifiers.Control);

        Assert.Same(view.SearchBox, window.FocusManager?.GetFocusedElement());
        window.Close();
    }

    [AvaloniaFact]
    public async Task Command_C_copies_the_selected_line()
    {
        var path = Path.Combine(TestData.NewDirectory(), "keyboard-copy.log");
        File.WriteAllText(path, "INFO first\nERROR second\n");
        var (window, view) = LensUi.OpenFreshApp();
        LensUi.OpenFile(window, view, path);
        var list = TestUi.Find<ListBox>(window);
        list.SelectedIndex = 1;
        list.Focus();
        TestUi.Settle(window);

        TestUi.Key(window, PhysicalKey.C, RawInputModifiers.Control);
        TestUi.WaitUntil(window, () => view.NoticeForTests == "已复制选中行。");

        var clipboard = TopLevel.GetTopLevel(window)?.Clipboard;
        Assert.NotNull(clipboard);
        Assert.Equal("ERROR second", await clipboard!.TryGetTextAsync());
        window.Close();
    }

    [AvaloniaFact]
    public void Command_C_does_not_take_over_when_a_text_box_has_focus()
    {
        var path = Path.Combine(TestData.NewDirectory(), "keyboard-text.log");
        File.WriteAllText(path, "INFO first\nERROR second\n");
        var (window, view) = LensUi.OpenFreshApp();
        LensUi.OpenFile(window, view, path);
        TestUi.Find<ListBox>(window).SelectedIndex = 1;
        view.SearchBox!.Focus();
        TestUi.Settle(window);

        TestUi.Key(window, PhysicalKey.C, RawInputModifiers.Control);

        Assert.Equal("", view.NoticeForTests);
        window.Close();
    }
}
