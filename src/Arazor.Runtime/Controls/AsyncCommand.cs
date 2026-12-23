using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Arazor.Runtime;

namespace Arazor.Controls;

/// <summary>
/// A command for a button that does asynchronous work: while it runs it cannot be started again
/// (<see cref="IsRunning"/>, and <see cref="CanExecute"/> is false), it can be cancelled, and what it throws is kept
/// in <see cref="Error"/> and given to <see cref="Rx.OnError"/> by the command's <see cref="Execute"/>.
/// Bind it as any command: <c>Command="@_save"</c>, and read <c>_save.IsRunning</c> for a spinner.
/// </summary>
public sealed class AsyncCommand : ICommand, IDisposable
{
    private readonly Func<CancellationToken, Task> _run;
    private readonly Func<bool>? _can;
    private readonly Signal<bool> _running = new(false, "AsyncCommand.IsRunning");
    private CancellationTokenSource? _cancelling;

    /// <summary>A command whose work takes no cancellation token: <paramref name="canExecute"/> says when it may run.</summary>
    public AsyncCommand(Func<Task> run, Func<bool>? canExecute = null)
        : this(run == null ? throw new ArgumentNullException(nameof(run)) : new Func<CancellationToken, Task>(_ => run()), canExecute)
    {
    }

    /// <summary>The command's work, told to stop with the token when <see cref="Cancel"/> is called.</summary>
    public AsyncCommand(Func<CancellationToken, Task> run, Func<bool>? canExecute = null)
    {
        _run = run ?? throw new ArgumentNullException(nameof(run));
        _can = canExecute;
    }

    /// <summary>True while the work is running. A read an effect follows, so a bound spinner can follow it.</summary>
    public bool IsRunning => _running.Value;

    /// <summary>What the last run threw, cleared when a new run starts; null after it succeeds or is cancelled.</summary>
    public Exception? Error { get; private set; }

    /// <summary>Raised when <see cref="CanExecute"/>, <see cref="IsRunning"/> may have changed: for the button holding the command.</summary>
    public event EventHandler? CanExecuteChanged;

    /// <summary>False while the work runs, and false where <c>canExecute</c> says so.</summary>
    public bool CanExecute(object? parameter) => !IsRunning && (_can?.Invoke() ?? true);

    /// <summary>
    /// Runs the work once; does nothing while it is already running or <see cref="CanExecute"/> is false.
    /// An exception is kept in <see cref="Error"/> and rethrown here; <see cref="Execute"/> hands it to <see cref="Rx.OnError"/>.
    /// </summary>
    public async Task ExecuteAsync()
    {
        if (!CanExecute(null)) return;
        var cancel = new CancellationTokenSource();
        _cancelling = cancel;
        Error = null;
        _running.Value = true;
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            await _run(cancel.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            // Cancelled by Cancel(): not a failure, and Error stays null.
        }
        catch (Exception ex)
        {
            Error = ex;
            throw;
        }
        finally
        {
            _cancelling = null;
            _running.Value = false;
            cancel.Dispose();
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The command of a button: <see cref="ExecuteAsync"/>; what it throws goes to <see cref="Rx.OnError"/>.</summary>
    public async void Execute(object? parameter)
    {
        try
        {
            await ExecuteAsync();
        }
        catch (Exception ex)
        {
            if (Rx.OnError is { } handler) handler(ex);
            else throw;
        }
    }

    /// <summary>Asks the running work to stop with its token.</summary>
    public void Cancel() => _cancelling?.Cancel();

    /// <summary>Tells whoever holds the command to ask <see cref="CanExecute"/> again, after its own condition changed.</summary>
    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Asks the running work to stop (see <see cref="Cancel"/>).</summary>
    public void Dispose() => Cancel();
}
