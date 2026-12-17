using Avalonia.Media.Imaging;
using Arazor.Runtime;

namespace Lumen.Services;

/// <summary>
/// Decodes small thumbnails off the UI thread and lends them out through reference-counted, LRU-evicted cache entries.
/// A cached bitmap is never disposable while a visible row still leases it.
/// </summary>
public sealed class ThumbnailService : IDisposable
{
    public const int DefaultCapacity = 192;
    public const int DefaultThumbnailWidth = 160;
    public const int DefaultDecodeSlots = 3;

    private readonly object _gate = new();
    private readonly Dictionary<string, CacheItem> _cache = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _decodeSlots;
    private readonly int _capacity;
    private readonly int _thumbnailWidth;
    private long _tick;
    private bool _disposed;

    public ThumbnailService(
        int capacity = DefaultCapacity,
        int thumbnailWidth = DefaultThumbnailWidth,
        int decodeSlots = DefaultDecodeSlots)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (thumbnailWidth < 1) throw new ArgumentOutOfRangeException(nameof(thumbnailWidth));
        if (decodeSlots < 1) throw new ArgumentOutOfRangeException(nameof(decodeSlots));
        _capacity = capacity;
        _thumbnailWidth = thumbnailWidth;
        _decodeSlots = new SemaphoreSlim(decodeSlots, decodeSlots);
    }

    public int CachedCount
    {
        get { lock (_gate) return _cache.Count; }
    }

    public int Capacity => _capacity;

    /// <summary>Thread-safe observable cache size for the status bar.</summary>
    public Signal<int> CacheCount { get; } = new(0);

    public int ActiveLeases
    {
        get { lock (_gate) return _cache.Values.Sum(item => item.Leases); }
    }

    public long DecodedCount { get; private set; }

    public long CacheHits { get; private set; }

    public async Task<ThumbnailLease> AcquireAsync(string path, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_disposed) throw new OperationCanceledException("The thumbnail service was disposed.", cancellationToken);
            if (_cache.TryGetValue(path, out var cached))
            {
                cached.Leases++;
                cached.LastUsed = ++_tick;
                CacheHits++;
                return new ThumbnailLease(this, path, cached.Bitmap);
            }
        }

        var bitmap = await DecodeAsync(path, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                bitmap.Dispose();
                throw new OperationCanceledException("The thumbnail load was cancelled.", cancellationToken);
            }
            if (_cache.TryGetValue(path, out var existing))
            {
                existing.Leases++;
                existing.LastUsed = ++_tick;
                CacheHits++;
                bitmap.Dispose();
                return new ThumbnailLease(this, path, existing.Bitmap);
            }

            var item = new CacheItem(bitmap)
            {
                Leases = 1,
                LastUsed = ++_tick,
            };
            _cache[path] = item;
            DecodedCount++;
            TrimLocked(forceAll: false);
            CacheCount.Value = _cache.Count;
            return new ThumbnailLease(this, path, bitmap);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            TrimLocked(forceAll: true);
            CacheCount.Value = 0;
        }
    }

    /// <summary>Used when the owning window is closing and the visual tree will not be given a chance to release its leases.</summary>
    public void DisposeAll()
    {
        lock (_gate)
        {
            if (_disposed && _cache.Count == 0) return;
            _disposed = true;
            foreach (var item in _cache.Values) item.Bitmap.Dispose();
            _cache.Clear();
            CacheCount.Value = 0;
        }
    }

    internal void Release(string path)
    {
        lock (_gate)
        {
            if (_cache.TryGetValue(path, out var item) && item.Leases > 0) item.Leases--;
            TrimLocked(forceAll: _disposed);
            CacheCount.Value = _cache.Count;
        }
    }

    private async Task<Bitmap> DecodeAsync(string path, CancellationToken cancellationToken)
    {
        await _decodeSlots.WaitAsync(cancellationToken).ConfigureAwait(false);
        Bitmap? bitmap = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            bitmap = await Task.Run(
                () =>
                {
                    using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    return Bitmap.DecodeToWidth(stream, _thumbnailWidth);
                },
                cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
            {
                bitmap.Dispose();
                throw new OperationCanceledException("The thumbnail load was cancelled.", cancellationToken);
            }
            return bitmap;
        }
        catch
        {
            if (bitmap != null && !cancellationToken.IsCancellationRequested) bitmap.Dispose();
            throw;
        }
        finally
        {
            _decodeSlots.Release();
        }
    }

    private void TrimLocked(bool forceAll)
    {
        while (_cache.Count > (forceAll ? 0 : _capacity))
        {
            string? victim = null;
            var oldest = long.MaxValue;
            foreach (var pair in _cache)
            {
                if (pair.Value.Leases != 0 || pair.Value.LastUsed >= oldest) continue;
                oldest = pair.Value.LastUsed;
                victim = pair.Key;
            }
            if (victim == null) return;
            if (_cache.Remove(victim, out var item)) item.Bitmap.Dispose();
            CacheCount.Value = _cache.Count;
        }
    }

    private sealed class CacheItem(Bitmap bitmap)
    {
        public Bitmap Bitmap { get; } = bitmap;
        public int Leases { get; set; }
        public long LastUsed { get; set; }
    }
}

/// <summary>A visible row's loan of a cached thumbnail. Dispose exactly once to avoid leaking a cache reference.</summary>
public sealed class ThumbnailLease : IDisposable
{
    private ThumbnailService? _owner;
    private readonly string _path;

    internal ThumbnailLease(ThumbnailService owner, string path, Bitmap bitmap)
    {
        _owner = owner;
        _path = path;
        Bitmap = bitmap;
    }

    public Bitmap Bitmap { get; }

    public void Dispose()
    {
        var owner = Interlocked.Exchange(ref _owner, null);
        owner?.Release(_path);
    }
}
