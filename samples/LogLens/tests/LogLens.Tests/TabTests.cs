using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace LogLens.Tests;

public sealed class TabTests
{
    [AvaloniaFact]
    public void Multiple_files_switch_and_inactive_tabs_keep_tailing()
    {
        var directory = TestData.NewDirectory();
        var firstPath = Path.Combine(directory, "first.log");
        var secondPath = Path.Combine(directory, "second.log");
        File.WriteAllText(firstPath, "INFO first\n");
        File.WriteAllText(secondPath, "INFO second\n");
        var (window, view) = TestUi.OpenFreshApp();
        TestUi.OpenFile(window, view, firstPath);
        var first = view.ActiveTabForTests!;
        TestUi.OpenFile(window, view, secondPath);
        var second = view.ActiveTabForTests!;

        Assert.Equal(2, view.TabsForTests.Count);
        Assert.Same(second, view.ActiveTabForTests);
        Assert.NotNull(TestUi.Tab(view, "first.log"));
        Assert.NotNull(TestUi.Tab(view, "second.log"));

        File.AppendAllText(firstPath, "INFO first-again\n");
        TestUi.WaitUntil(window, () => first.VisibleLines.Count == 2);
        Assert.Same(second, view.ActiveTabForTests);

        TestUi.Click(window, TestUi.Tab(view, "first.log"));
        TestUi.WaitUntil(window, () => ReferenceEquals(view.ActiveTabForTests, first));
        Assert.Equal(2, view.VisibleCountForTests);
        Assert.Equal("INFO first-again", first.VisibleLines[1].Text);
        window.Close();
    }

    [AvaloniaFact]
    public void Reopening_a_path_switches_to_its_existing_tab()
    {
        var path = Path.Combine(TestData.NewDirectory(), "duplicate.log");
        File.WriteAllText(path, "INFO one\n");
        var (window, view) = TestUi.OpenFreshApp();
        TestUi.OpenFile(window, view, path);
        TestUi.OpenFile(window, view, path);

        Assert.Single(view.TabsForTests);
        Assert.Contains("已切换", view.NoticeForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void Search_and_pause_are_kept_per_tab()
    {
        var directory = TestData.NewDirectory();
        var firstPath = Path.Combine(directory, "one.log");
        var secondPath = Path.Combine(directory, "two.log");
        File.WriteAllText(firstPath, "INFO alpha\n");
        File.WriteAllText(secondPath, "INFO beta\n");
        var (window, view) = TestUi.OpenFreshApp();
        TestUi.OpenFile(window, view, firstPath);
        TestUi.OpenFile(window, view, secondPath);

        TestUi.SetText(window, "搜索当前标签…", "beta");
        TestUi.WaitUntil(window, () => view.VisibleCountForTests == 1);
        TestUi.Click(window, TestUi.Tab(view, "one.log"));
        TestUi.WaitUntil(window, () => view.ActiveTabForTests!.Title == "one.log");
        Assert.Equal("", TestUi.SearchText(window));
        TestUi.SetText(window, "搜索当前标签…", "alpha");
        TestUi.WaitUntil(window, () => view.VisibleCountForTests == 1);

        TestUi.Click(window, TestUi.Button(window, "暂停"));
        TestUi.Click(window, TestUi.Tab(view, "two.log"));
        TestUi.WaitUntil(window, () => view.ActiveTabForTests!.Title == "two.log");
        Assert.NotNull(TestUi.Button(window, "暂停"));
        TestUi.Click(window, TestUi.Tab(view, "one.log"));
        TestUi.WaitUntil(window, () => view.ActiveTabForTests!.Title == "one.log");
        Assert.NotNull(TestUi.Button(window, "继续"));
        Assert.Equal("alpha", TestUi.SearchText(window));
        window.Close();
    }

    [AvaloniaFact]
    public void Closing_tabs_selects_a_neighbour_cancels_their_tasks_and_can_empty_the_view()
    {
        var directory = TestData.NewDirectory();
        var firstPath = Path.Combine(directory, "first.log");
        var secondPath = Path.Combine(directory, "second.log");
        File.WriteAllText(firstPath, "first\n");
        File.WriteAllText(secondPath, "second\n");
        var (window, view) = TestUi.OpenFreshApp();
        TestUi.OpenFile(window, view, firstPath);
        var first = view.ActiveTabForTests!;
        TestUi.OpenFile(window, view, secondPath);
        var second = view.ActiveTabForTests!;
        TestUi.Click(window, TestUi.Tab(view, "first.log"));
        TestUi.WaitUntil(window, () => ReferenceEquals(view.ActiveTabForTests, first));

        TestUi.Click(window, TestUi.TabClose(view, "second.log"));
        TestUi.WaitUntil(window, () => view.TabsForTests.Count == 1);
        Assert.Same(first, view.ActiveTabForTests);
        TestUi.WaitUntil(window, () => second.TailTask!.IsCompleted && second.ConsumerTask!.IsCompleted);

        TestUi.Click(window, TestUi.Button(window, "关闭标签"));
        TestUi.WaitUntil(window, () => view.TabsForTests.Count == 0);
        Assert.Null(view.ActiveTabForTests);
        TestUi.WaitUntil(window, () => first.TailTask!.IsCompleted && first.ConsumerTask!.IsCompleted);
        Assert.Contains(TestUi.FindAll<TextBlock>(view), text => text.Text == "还没有打开日志文件");
        window.Close();
    }

    [AvaloniaFact]
    public void Closing_the_active_tab_selects_a_neighbour()
    {
        var directory = TestData.NewDirectory();
        var firstPath = Path.Combine(directory, "first.log");
        var secondPath = Path.Combine(directory, "second.log");
        File.WriteAllText(firstPath, "first\n");
        File.WriteAllText(secondPath, "second\n");
        var (window, view) = TestUi.OpenFreshApp();
        TestUi.OpenFile(window, view, firstPath);
        var first = view.ActiveTabForTests!;
        TestUi.OpenFile(window, view, secondPath);
        Assert.Equal(2, view.TabsForTests.Count);

        TestUi.Click(window, TestUi.TabClose(view, "second.log"));
        TestUi.WaitUntil(window, () => view.TabsForTests.Count == 1);

        Assert.Same(first, view.ActiveTabForTests);
        Assert.NotNull(TestUi.Tab(view, "first.log"));
        window.Close();
    }

    [AvaloniaFact]
    public void Closing_the_window_stops_every_open_tab()
    {
        var directory = TestData.NewDirectory();
        var firstPath = Path.Combine(directory, "first.log");
        var secondPath = Path.Combine(directory, "second.log");
        File.WriteAllText(firstPath, "first\n");
        File.WriteAllText(secondPath, "second\n");
        var (window, view) = TestUi.OpenFreshApp();
        TestUi.OpenFile(window, view, firstPath);
        TestUi.OpenFile(window, view, secondPath);
        var tabs = view.TabsForTests.ToArray();

        window.Close();

        TestUi.WaitUntil(window, () => tabs.All(tab =>
            tab.TailTask != null && tab.TailTask.IsCompleted &&
            tab.ConsumerTask != null && tab.ConsumerTask.IsCompleted));
        Assert.All(tabs, tab => Assert.True(tab.Closed));
    }

    [AvaloniaFact]
    public void Pausing_one_tab_does_not_pause_another()
    {
        var directory = TestData.NewDirectory();
        var pausedPath = Path.Combine(directory, "paused.log");
        var runningPath = Path.Combine(directory, "running.log");
        File.WriteAllText(pausedPath, "paused one\n");
        File.WriteAllText(runningPath, "running one\n");
        var (window, view) = TestUi.OpenFreshApp();
        TestUi.OpenFile(window, view, pausedPath);
        var paused = view.ActiveTabForTests!;
        TestUi.OpenFile(window, view, runningPath);
        var running = view.ActiveTabForTests!;
        TestUi.Click(window, TestUi.Tab(view, "paused.log"));
        TestUi.WaitUntil(window, () => ReferenceEquals(view.ActiveTabForTests, paused));

        TestUi.Click(window, TestUi.Button(window, "暂停"));
        TestUi.PumpFor(window, 150);
        File.AppendAllText(pausedPath, "paused two\n");
        File.AppendAllText(runningPath, "running two\n");
        TestUi.WaitUntil(window, () => running.VisibleLines.Count == 2);
        TestUi.PumpFor(window, 250);
        Assert.Single(paused.VisibleLines);

        TestUi.Click(window, TestUi.Button(window, "继续"));
        TestUi.WaitUntil(window, () => paused.VisibleLines.Count == 2);
        window.Close();
    }
}
