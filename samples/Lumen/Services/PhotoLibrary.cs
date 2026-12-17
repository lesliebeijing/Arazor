using Arazor.Runtime;
using Lumen.Models;

namespace Lumen.Services;

/// <summary>An open folder plus its thumbnail cache. Immutable entries, disposable cache.</summary>
public sealed class PhotoLibrary : IDisposable
{
    public PhotoLibrary(string folderPath, IEnumerable<ImageEntry> entries, ThumbnailService? thumbnails = null)
    {
        FolderPath = folderPath;
        Entries = new ReactiveList<ImageEntry>(entries);
        Thumbnails = thumbnails ?? new ThumbnailService();
    }

    public string FolderPath { get; }

    public ReactiveList<ImageEntry> Entries { get; }

    public ThumbnailService Thumbnails { get; }

    public void Dispose() => Thumbnails.Dispose();
}
