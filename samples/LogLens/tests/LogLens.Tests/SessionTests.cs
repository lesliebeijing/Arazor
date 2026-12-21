using LogLens.Services;
using LogLens.Stores;
using Xunit;

namespace LogLens.Tests;

/// <summary>
/// The session is a store: it opens, filters and tails a file with no window at all, and lets go of its readers when
/// it is let go of.
/// </summary>
public sealed class SessionTests
{
    [Fact]
    public async Task A_file_is_read_filtered_and_tailed_with_no_window_and_the_reader_stops_with_the_session()
    {
        var path = Path.Combine(TestData.NewDirectory(), "app.log");
        File.WriteAllText(path, "INFO one\nERROR two\n");
        var session = new LogSession();
        LogTab tab;
        try
        {
            session.OpenFile(path);

            tab = Assert.Single(session.Tabs);
            Assert.Same(tab, session.ActiveTab);
            Assert.Equal(path, tab.FilePath);
            await WaitUntil(() => tab.InitialLoadComplete);
            Assert.Equal(2, session.ShownCount);
            Assert.Equal(2, session.BufferCount);
            Assert.Equal("正在跟随", session.Status);

            // What is appended is shown.
            File.AppendAllText(path, "WARN three\n");
            await WaitUntil(() => session.ShownCount == 3);

            // The filter typed is the tab's own.
            session.Search = "two";
            Assert.Equal(1, session.ShownCount);
            Assert.Equal("two", tab.Search);
            Assert.Single(tab.VisibleLines);
        }
        finally
        {
            session.Dispose();
        }

        await WaitUntil(() => tab!.TailTask != null && tab.TailTask.IsCompleted && tab.ConsumerTask != null && tab.ConsumerTask.IsCompleted);
        Assert.True(tab.Closed);
    }

    [Fact]
    public void A_path_that_is_not_a_file_says_so_and_opens_nothing()
    {
        var session = new LogSession();

        session.OpenFile("");
        Assert.Contains("路径无效", session.Notice);
        session.OpenFile(Path.Combine(TestData.NewDirectory(), "missing.log"));
        Assert.Contains("找不到文件", session.Notice);
        Assert.Empty(session.Tabs);
        Assert.Null(session.ActiveTab);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + 5000;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline) throw new Xunit.Sdk.XunitException("Timed out waiting for the session.");
            await Task.Delay(5);
        }
    }
}
