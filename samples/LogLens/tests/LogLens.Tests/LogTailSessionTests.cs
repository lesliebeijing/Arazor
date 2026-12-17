using System.Threading.Channels;
using LogLens.Models;
using LogLens.Services;
using Xunit;

namespace LogLens.Tests;

public sealed class LogTailSessionTests
{
    [Fact]
    public async Task Reads_existing_lines_then_appended_lines_after_catching_up()
    {
        var testToken = TestContext.Current.CancellationToken;
        var path = Path.Combine(TestData.NewDirectory(), "app.log");
        await File.WriteAllTextAsync(path, "INFO line0\nERROR line1\n", testToken);
        await using var probe = new TailProbe(path, testToken);

        var lines = new List<LogLine>();
        var kinds = new List<LogTailEventKind>();
        await ReadUntilAsync(probe.Reader, testToken, lines, kinds,
            events => events.Contains(LogTailEventKind.CaughtUp));

        Assert.Equal(new[] { "INFO line0", "ERROR line1" }, lines.Select(line => line.Text).ToArray());
        Assert.Equal(new[] { LogLevel.Info, LogLevel.Error }, lines.Select(line => line.Level).ToArray());
        Assert.Equal(new long[] { 0, 1 }, lines.Select(line => line.Sequence).ToArray());
        Assert.Contains(LogTailEventKind.CaughtUp, kinds);

        await File.AppendAllTextAsync(path, "WARN line2\n", testToken);
        await ReadUntilAsync(probe.Reader, testToken, lines, kinds, _ => lines.Count >= 3);

        Assert.Equal("WARN line2", lines[2].Text);
        Assert.Equal(LogLevel.Warn, lines[2].Level);
        Assert.Equal(2, lines[2].Sequence);
    }

    [Fact]
    public async Task An_unfinished_last_line_appears_only_after_its_newline()
    {
        var testToken = TestContext.Current.CancellationToken;
        var path = Path.Combine(TestData.NewDirectory(), "partial.log");
        await File.WriteAllTextAsync(path, "first\n", testToken);
        await using var probe = new TailProbe(path, testToken);
        var lines = new List<LogLine>();
        var kinds = new List<LogTailEventKind>();
        await ReadUntilAsync(probe.Reader, testToken, lines, kinds,
            events => events.Contains(LogTailEventKind.CaughtUp));

        await File.AppendAllTextAsync(path, "part", testToken);
        await AssertNoEventAsync(probe.Reader, testToken);

        await File.AppendAllTextAsync(path, "ial\n", testToken);
        await ReadUntilAsync(probe.Reader, testToken, lines, kinds, _ => lines.Count >= 2);
        Assert.Equal("partial", lines[1].Text);
    }

    [Fact]
    public async Task Pausing_stops_new_reads_and_resuming_catches_up()
    {
        var testToken = TestContext.Current.CancellationToken;
        var path = Path.Combine(TestData.NewDirectory(), "pause.log");
        await File.WriteAllTextAsync(path, "one\n", testToken);
        await using var probe = new TailProbe(path, testToken);
        var lines = new List<LogLine>();
        var kinds = new List<LogTailEventKind>();
        await ReadUntilAsync(probe.Reader, testToken, lines, kinds,
            events => events.Contains(LogTailEventKind.CaughtUp));

        probe.Pause.Paused = true;
        await Task.Delay(50, testToken);
        await File.AppendAllTextAsync(path, "two\n", testToken);
        await AssertNoEventAsync(probe.Reader, testToken);

        probe.Pause.Paused = false;
        await ReadUntilAsync(probe.Reader, testToken, lines, kinds, _ => lines.Count >= 2);
        Assert.Equal("two", lines[1].Text);
    }

    [Fact]
    public async Task Truncation_clears_the_reader_and_reads_the_new_content()
    {
        var testToken = TestContext.Current.CancellationToken;
        var path = Path.Combine(TestData.NewDirectory(), "truncate.log");
        await File.WriteAllTextAsync(path, "old0\nold1\n", testToken);
        await using var probe = new TailProbe(path, testToken);
        var lines = new List<LogLine>();
        var kinds = new List<LogTailEventKind>();
        await ReadUntilAsync(probe.Reader, testToken, lines, kinds,
            events => events.Contains(LogTailEventKind.CaughtUp));

        await File.WriteAllTextAsync(path, "new\n", testToken);
        var events = new List<LogTailEventKind>();
        var newLines = new List<LogLine>();
        await ReadUntilAsync(probe.Reader, testToken, newLines, events, _ => newLines.Any(line => line.Text == "new"));

        Assert.Contains(LogTailEventKind.Truncated, events);
        Assert.DoesNotContain(newLines, line => line.Text.StartsWith("old", StringComparison.Ordinal));
        Assert.Equal("new", newLines[^1].Text);
    }

    [Fact]
    public async Task A_missing_file_is_reported_and_reappears_from_the_beginning()
    {
        var testToken = TestContext.Current.CancellationToken;
        var path = Path.Combine(TestData.NewDirectory(), "missing.log");
        await File.WriteAllTextAsync(path, "one\n", testToken);
        await using var probe = new TailProbe(path, testToken);
        var lines = new List<LogLine>();
        var kinds = new List<LogTailEventKind>();
        await ReadUntilAsync(probe.Reader, testToken, lines, kinds,
            events => events.Contains(LogTailEventKind.CaughtUp));

        File.Delete(path);
        await ReadUntilAsync(probe.Reader, testToken, lines, kinds, events => events.Contains(LogTailEventKind.Missing));
        await File.WriteAllTextAsync(path, "back\n", testToken);
        var newLines = new List<LogLine>();
        await ReadUntilAsync(probe.Reader, testToken, newLines, kinds, _ => newLines.Any(line => line.Text == "back"));

        Assert.Contains(LogTailEventKind.Reappeared, kinds);
        Assert.Equal("back", newLines[^1].Text);
    }

    [Fact]
    public async Task Cancelling_the_run_completes_the_task_and_the_channel()
    {
        var testToken = TestContext.Current.CancellationToken;
        var path = Path.Combine(TestData.NewDirectory(), "cancel.log");
        await File.WriteAllTextAsync(path, "one\n", testToken);
        await using var probe = new TailProbe(path, testToken);

        await probe.DisposeAsync();

        Assert.True(probe.Task.IsCompleted);
    }

    private static async Task ReadUntilAsync(
        ChannelReader<LogTailEvent> reader,
        CancellationToken cancellationToken,
        List<LogLine> lines,
        List<LogTailEventKind> kinds,
        Func<List<LogTailEventKind>, bool> done)
    {
        while (!done(kinds))
        {
            var item = await NextAsync(reader, cancellationToken);
            kinds.Add(item.Kind);
            if (item.Kind == LogTailEventKind.Lines) lines.AddRange(item.Lines);
        }
    }

    private static async Task<LogTailEvent> NextAsync(
        ChannelReader<LogTailEvent> reader, CancellationToken cancellationToken, int timeoutMs = 3000)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timeoutMs);
        try
        {
            return await reader.ReadAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new Xunit.Sdk.XunitException("Timed out waiting for a tail event.");
        }
    }

    private static async Task AssertNoEventAsync(ChannelReader<LogTailEvent> reader, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(120);
        try
        {
            if (await reader.WaitToReadAsync(timeout.Token))
                throw new Xunit.Sdk.XunitException("Unexpected tail event.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }
    }

    private sealed class PauseState
    {
        private int _paused;

        public bool Paused
        {
            get => Volatile.Read(ref _paused) == 1;
            set => Volatile.Write(ref _paused, value ? 1 : 0);
        }
    }

    private sealed class TailProbe : IAsyncDisposable
    {
        private readonly Channel<LogTailEvent> _channel;
        private readonly CancellationTokenSource _cancellation;
        private bool _disposed;

        public TailProbe(string path, CancellationToken testToken)
        {
            Pause = new PauseState();
            _channel = Channel.CreateBounded<LogTailEvent>(new BoundedChannelOptions(8)
            {
                SingleReader = true,
                SingleWriter = true,
                FullMode = BoundedChannelFullMode.Wait,
            });
            _cancellation = CancellationTokenSource.CreateLinkedTokenSource(testToken);
            var session = new LogTailSession(path, () => Pause.Paused, TimeSpan.FromMilliseconds(20));
            Task = Task.Run(() => session.RunAsync(_channel.Writer, _cancellation.Token));
        }

        public PauseState Pause { get; }

        public ChannelReader<LogTailEvent> Reader => _channel.Reader;

        public Task Task { get; }

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;
            _cancellation.Cancel();
            try
            {
                await Task.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
            catch (TimeoutException)
            {
            }
            _cancellation.Dispose();
        }
    }
}
