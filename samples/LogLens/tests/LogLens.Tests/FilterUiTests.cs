using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace LogLens.Tests;

public sealed class FilterUiTests
{
    [AvaloniaFact]
    public void Search_and_level_rebuild_the_visible_list_without_dropping_the_buffer()
    {
        var path = Path.Combine(TestData.NewDirectory(), "filter.log");
        File.WriteAllText(path, "INFO alpha\nERROR beta\nWARN gamma\nDEBUG delta\n");
        var (window, view) = TestUi.OpenFreshApp();
        TestUi.OpenFile(window, view, path);

        TestUi.SetText(window, "搜索当前标签…", "alpha");
        TestUi.WaitUntil(window, () => view.VisibleCountForTests == 1);
        Assert.Equal("INFO alpha", Assert.Single(view.ActiveTabForTests!.VisibleLines).Text);
        Assert.Equal(4, view.ActiveTabForTests!.BufferedCount);

        TestUi.SetText(window, "搜索当前标签…", "");
        TestUi.WaitUntil(window, () => view.VisibleCountForTests == 4);
        var combo = TestUi.Find<ComboBox>(window);
        combo.SelectedIndex = 1;
        TestUi.WaitUntil(window, () => view.VisibleCountForTests == 1);
        Assert.Equal("ERROR beta", Assert.Single(view.ActiveTabForTests!.VisibleLines).Text);
        Assert.Equal(4, view.ActiveTabForTests!.BufferedCount);

        combo.SelectedIndex = 0;
        TestUi.WaitUntil(window, () => view.VisibleCountForTests == 4);
        window.Close();
    }
}
