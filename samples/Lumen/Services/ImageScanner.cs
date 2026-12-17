using Lumen.Models;

namespace Lumen.Services;

public static class ImageScanner
{
    private static readonly string[] Extensions =
    {
        ".png", ".jpg", ".jpeg", ".webp", ".bmp",
    };

    public static IReadOnlyList<ImageEntry> Scan(string folder, CancellationToken cancellationToken = default)
    {
        var entries = new List<ImageEntry>();
        foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsSupported(path)) continue;
            entries.Add(new ImageEntry(path));
        }
        entries.Sort((left, right) => string.Compare(left.FileName, right.FileName, StringComparison.OrdinalIgnoreCase));
        return entries;
    }

    public static bool IsSupported(string path)
    {
        var extension = Path.GetExtension(path);
        return Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
    }
}
