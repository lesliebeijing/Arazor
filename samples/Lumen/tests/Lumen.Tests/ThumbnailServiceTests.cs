using Avalonia;
using Avalonia.Headless.XUnit;
using Lumen.Services;
using Xunit;

namespace Lumen.Tests;

public sealed class ThumbnailServiceTests
{
    [AvaloniaFact]
    public async Task Thumbnails_are_decoded_at_160px_width_and_cache_hits_share_the_bitmap()
    {
        var path = TestImages.Png(TestData.NewDirectory(), "wide.png", 200, 100);
        using var service = new ThumbnailService(capacity: 4);

        var first = await service.AcquireAsync(path, CancellationToken.None);
        Assert.Equal(new PixelSize(160, 80), first.Bitmap.PixelSize);
        Assert.Equal(1, service.CachedCount);
        Assert.Equal(1, service.ActiveLeases);
        Assert.Equal(1, service.DecodedCount);
        var firstBitmap = first.Bitmap;
        first.Dispose();
        Assert.Equal(0, service.ActiveLeases);

        var second = await service.AcquireAsync(path, CancellationToken.None);
        Assert.Same(firstBitmap, second.Bitmap);
        Assert.Equal(1, service.DecodedCount);
        Assert.Equal(1, service.CacheHits);
        second.Dispose();
    }

    [AvaloniaFact]
    public async Task The_least_recent_unleased_thumbnail_is_evicted_above_capacity()
    {
        var directory = TestData.NewDirectory();
        var paths = Enumerable.Range(0, 3)
            .Select(index => TestImages.Png(directory, $"image-{index}.png", 40 + index * 4, 30))
            .ToArray();
        using var service = new ThumbnailService(capacity: 2);

        foreach (var path in paths)
        {
            var lease = await service.AcquireAsync(path, CancellationToken.None);
            lease.Dispose();
        }

        Assert.Equal(2, service.CachedCount);
        Assert.Equal(3, service.DecodedCount);
        var again = await service.AcquireAsync(paths[0], CancellationToken.None);
        Assert.Equal(4, service.DecodedCount);
        again.Dispose();
    }

    [AvaloniaFact]
    public async Task Active_leases_are_not_evicted_and_are_released_on_disposal()
    {
        var directory = TestData.NewDirectory();
        var paths = Enumerable.Range(0, 3)
            .Select(index => TestImages.Png(directory, $"active-{index}.png", 40, 30))
            .ToArray();
        using var service = new ThumbnailService(capacity: 1);

        var first = await service.AcquireAsync(paths[0], CancellationToken.None);
        var second = await service.AcquireAsync(paths[1], CancellationToken.None);
        var third = await service.AcquireAsync(paths[2], CancellationToken.None);
        Assert.Equal(3, service.CachedCount);
        Assert.Equal(3, service.ActiveLeases);

        first.Dispose();
        Assert.Equal(2, service.CachedCount);
        Assert.Equal(2, service.ActiveLeases);
        second.Dispose();
        Assert.Equal(1, service.CachedCount);
        Assert.Equal(1, service.ActiveLeases);
        third.Dispose();
        Assert.Equal(1, service.CachedCount);
        Assert.Equal(0, service.ActiveLeases);
    }

    [AvaloniaFact]
    public async Task A_pre_cancelled_acquire_throws_and_does_not_cache()
    {
        var path = TestImages.Png(TestData.NewDirectory(), "cancel.png", 40, 30);
        using var service = new ThumbnailService();
        using var source = new CancellationTokenSource();
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.AcquireAsync(path, source.Token));
        Assert.Equal(0, service.CachedCount);
        Assert.Equal(0, service.DecodedCount);
    }

    [AvaloniaFact]
    public async Task Disposing_the_service_releases_unleased_items_immediately_and_leased_items_later()
    {
        var directory = TestData.NewDirectory();
        var a = TestImages.Png(directory, "a.png", 40, 30);
        var b = TestImages.Png(directory, "b.png", 40, 30);
        var service = new ThumbnailService();
        var lease = await service.AcquireAsync(a, CancellationToken.None);
        var other = await service.AcquireAsync(b, CancellationToken.None);
        other.Dispose();
        Assert.Equal(2, service.CachedCount);

        service.Dispose();
        Assert.Equal(1, service.CachedCount);
        lease.Dispose();
        Assert.Equal(0, service.CachedCount);
        Assert.Equal(0, service.ActiveLeases);
    }

    [AvaloniaFact]
    public async Task Dispose_all_is_for_window_shutdown_and_clears_even_leased_thumbnails()
    {
        var path = TestImages.Png(TestData.NewDirectory(), "forced.png", 40, 30);
        var service = new ThumbnailService();
        var lease = await service.AcquireAsync(path, CancellationToken.None);
        Assert.Equal(1, service.CachedCount);
        Assert.Equal(1, service.ActiveLeases);

        service.DisposeAll();

        Assert.Equal(0, service.CachedCount);
        Assert.Equal(0, service.ActiveLeases);
        lease.Dispose();
        Assert.Equal(0, service.CachedCount);
    }
}
