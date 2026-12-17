namespace Forge.Services;

/// <summary>File-system events behind a short debounce; the UI decides what to reload or re-scan.</summary>
public sealed class WorkspaceWatcher : IDisposable
{
    private readonly FileSystemWatcher _watcher;
    private readonly object _gate = new();
    private readonly HashSet<string> _pending = new(StringComparer.Ordinal);
    private CancellationTokenSource? _delay;
    private bool _disposed;

    public WorkspaceWatcher(string rootPath)
    {
        _watcher = new FileSystemWatcher
        {
            Path = rootPath,
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName |
                           NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        _watcher.Created += (_, args) => Record(args.FullPath);
        _watcher.Changed += (_, args) => Record(args.FullPath);
        _watcher.Deleted += (_, args) => Record(args.FullPath);
        _watcher.Renamed += (_, args) =>
        {
            Record(args.OldFullPath);
            Record(args.FullPath);
        };
        _watcher.Error += (_, _) =>
        {
            // A missed event is harmless here; the next explicit workspace refresh rescans.
        };
        _watcher.EnableRaisingEvents = true;
    }

    public event Action<IReadOnlyList<string>>? Changed;

    private void Record(string path)
    {
        var full = Path.GetFullPath(path);
        lock (_gate)
        {
            if (_disposed) return;
            _pending.Add(full);
            _delay?.Cancel();
            _delay?.Dispose();
            _delay = new CancellationTokenSource();
            _ = FlushAfterDelayAsync(_delay.Token);
        }
    }

    private async Task FlushAfterDelayAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(220, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        string[] changed;
        lock (_gate)
        {
            if (_disposed) return;
            changed = _pending.ToArray();
            _pending.Clear();
        }

        if (changed.Length > 0) Changed?.Invoke(changed);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _delay?.Cancel();
            _delay?.Dispose();
            _delay = null;
        }
        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
    }
}
