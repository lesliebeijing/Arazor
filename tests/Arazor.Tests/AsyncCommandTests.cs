using System;
using System.Threading;
using System.Threading.Tasks;
using Arazor.Controls;
using Arazor.Runtime;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// The command of a button that does asynchronous work: one run at a time, cancellable, its failure kept and given
/// to the application.
/// </summary>
public sealed class AsyncCommandTests
{
    [Fact]
    public async Task It_runs_once_at_a_time_and_follows_the_running_work()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runs = 0;
        var command = new AsyncCommand(async () => { runs++; await gate.Task; });
        Assert.True(command.CanExecute(null));

        var first = command.ExecuteAsync();
        Assert.True(command.IsRunning);
        Assert.False(command.CanExecute(null));
        await command.ExecuteAsync(); // ignored: the work is still running
        Assert.Equal(1, runs);

        gate.SetResult();
        await first;
        Assert.False(command.IsRunning);
        Assert.True(command.CanExecute(null));
        Assert.Null(command.Error);
    }

    [Fact]
    public async Task It_can_be_cancelled_and_the_cancelled_token_is_what_the_cancellation_is()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var command = new AsyncCommand(async token =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
        });
        var run = command.ExecuteAsync();
        await started.Task;
        Assert.True(command.IsRunning);

        command.Cancel();
        await run.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(command.IsRunning);
        Assert.Null(command.Error);
        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public async Task A_failure_is_kept_and_an_invocation_through_Execute_gives_it_to_Rx_OnError()
    {
        var previous = Rx.OnError;
        Exception? reported = null;
        Rx.OnError = error => reported = error;
        try
        {
            var command = new AsyncCommand(() => throw new InvalidOperationException("no"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => command.ExecuteAsync());
            Assert.IsType<InvalidOperationException>(command.Error);
            Assert.False(command.IsRunning);

            command.Execute(null);
            await Task.Delay(100, TestContext.Current.CancellationToken);
            Assert.IsType<InvalidOperationException>(reported);
        }
        finally
        {
            Rx.OnError = previous;
        }
    }

    [Fact]
    public async Task A_condition_says_when_it_may_run_and_its_reason_is_asked_again_on_Refresh()
    {
        var allowed = false;
        var command = new AsyncCommand(() => Task.CompletedTask, () => allowed);
        var asked = 0;
        command.CanExecuteChanged += (_, _) => asked++;
        Assert.False(command.CanExecute(null));
        await command.ExecuteAsync();
        Assert.Equal(0, asked); // not run, and nothing changed

        allowed = true;
        command.Refresh();
        Assert.Equal(1, asked);
        await command.ExecuteAsync();
        Assert.Equal(3, asked); // started and done
        Assert.Null(command.Error);
    }

    [Fact]
    public async Task IsRunning_reads_are_tracked_by_an_effect()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var command = new AsyncCommand(async () => await gate.Task);
        using var scope = new ReactiveScope();
        var seen = new Signal<bool>(false);
        scope.Effect(() => seen.Value = command.IsRunning);
        Assert.False(seen.Value);

        var run = command.ExecuteAsync();
        Assert.True(seen.Value);
        gate.SetResult();
        await run;
        Assert.False(seen.Value);
    }
}
