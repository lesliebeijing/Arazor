using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using LogLens.Components;
using Xunit;

namespace LogLens.Tests;

public sealed class TailUiTests
{
    [AvaloniaFact]
    public void Opening_a_file_shows_existing_lines_and_appends_new_ones()
    {
        var path = Path.Combine(TestData.NewDirectory(), "app.log");
        File.WriteAllText(path, "INFO one\nERROR two\n");
        var (window, view) = TestUi.OpenFreshApp();

        TestUi.OpenFile(window, view, path);

        Assert.True(view.IsLoadCompleteForTests);
        Assert.Equal(2, view.VisibleCountForTests);
        Assert.NotNull(TestUi.Find<TextBlock>(window, text => text.Classes.Contains("logline") && text.Text == "INFO one"));
        Assert.Equal("正在跟随", view.StatusForTests);

        File.AppendAllText(path, "WARN three\n");
        TestUi.WaitUntil(window, () => view.VisibleCountForTests == 3);
        Assert.Equal("WARN three", view.ActiveTabForTests!.VisibleLines[2].Text);
        Assert.Equal(LogLens.Models.LogLevel.Warn, view.ActiveTabForTests!.VisibleLines[2].Level);
        window.Close();
    }

    [AvaloniaFact]
    public void Pause_stops_new_lines_until_it_is_resumed()
    {
        var path = Path.Combine(TestData.NewDirectory(), "pause.log");
        File.WriteAllText(path, "one\n");
        var (window, view) = TestUi.OpenFreshApp();
        TestUi.OpenFile(window, view, path);
        Assert.Equal(1, view.VisibleCountForTests);

        TestUi.Click(window, TestUi.Button(window, "暂停"));
        TestUi.PumpFor(window, 150);
        File.AppendAllText(path, "two\n");
        TestUi.PumpFor(window, 300);
        Assert.Equal(1, view.VisibleCountForTests);

        TestUi.Click(window, TestUi.Button(window, "继续"));
        TestUi.WaitUntil(window, () => view.VisibleCountForTests == 2);
        Assert.Equal("two", view.ActiveTabForTests!.VisibleLines[1].Text);
        window.Close();
    }

    [AvaloniaFact]
    public void Truncation_and_a_missing_file_are_reflected_in_the_tab()
    {
        var path = Path.Combine(TestData.NewDirectory(), "rotate.log");
        File.WriteAllText(path, "old0\nold1\n");
        var (window, view) = TestUi.OpenFreshApp();
        TestUi.OpenFile(window, view, path);

        File.WriteAllText(path, "new\n");
        TestUi.WaitUntil(window, () => view.ActiveTabForTests!.VisibleLines.Any(line => line.Text == "new"));
        Assert.Equal("new", Assert.Single(view.ActiveTabForTests!.VisibleLines).Text);
        Assert.Equal(1, view.ActiveTabForTests!.BufferedCount);

        File.Delete(path);
        TestUi.WaitUntil(window, () => view.ActiveTabForTests!.Status.Contains("不存在"));
        File.WriteAllText(path, "back\n");
        TestUi.WaitUntil(window, () => view.ActiveTabForTests!.VisibleLines.Any(line => line.Text == "back"));
        Assert.Equal("back", Assert.Single(view.ActiveTabForTests!.VisibleLines).Text);
        window.Close();
    }

    [AvaloniaFact]
    public void The_path_prompt_validates_input_and_a_missing_file_does_not_open_a_tab()
    {
        var (window, view) = TestUi.OpenFreshApp();
        TestUi.Click(window, TestUi.Button(window, "打开文件"));
        var prompt = TestUi.Find<TextPromptDialog>(window);
        TestUi.Click(window, TestUi.Button(prompt, "打开"));
        Assert.Contains(TestUi.FindAll<TextBlock>(prompt), text => text.Text == "路径不能为空。");
        Assert.NotNull(TestUi.Find<TextPromptDialog>(window));

        var missing = Path.Combine(TestData.NewDirectory(), "missing.log");
        TestUi.SetText(window, "例如：/var/log/app.log", missing);
        TestUi.Click(window, TestUi.Button(prompt, "打开"));

        Assert.Null(view.ActiveTabForTests);
        Assert.Contains("找不到文件", view.NoticeForTests);
        TestUi.Click(window, TestUi.Button(window, "打开文件"));
        Assert.NotNull(TestUi.Find<TextPromptDialog>(window));
        TestUi.Key(window, PhysicalKey.Escape);
        Assert.Empty(TestUi.FindAll<TextPromptDialog>(window));
        window.Close();
    }

    [AvaloniaFact]
    public void Closing_the_window_stops_the_reader_and_the_ui_consumer()
    {
        var path = Path.Combine(TestData.NewDirectory(), "close.log");
        File.WriteAllText(path, "one\n");
        var (window, view) = TestUi.OpenFreshApp();
        TestUi.OpenFile(window, view, path);
        var tab = view.ActiveTabForTests!;

        window.Close();

        TestUi.WaitUntil(window, () =>
            tab.TailTask != null && tab.TailTask.IsCompleted &&
            tab.ConsumerTask != null && tab.ConsumerTask.IsCompleted);
        Assert.True(tab.TailTask!.IsCompleted);
        Assert.True(tab.ConsumerTask!.IsCompleted);
    }
}
