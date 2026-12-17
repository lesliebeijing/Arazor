namespace Lumen.Models;

/// <summary>An immutable record for one supported image file.</summary>
public sealed class ImageEntry
{
    public ImageEntry(string path)
    {
        Path = path;
        FileName = System.IO.Path.GetFileName(path);
        Extension = System.IO.Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        try
        {
            SizeBytes = new FileInfo(path).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            SizeBytes = 0;
        }
    }

    public string Path { get; }

    public string FileName { get; }

    public string Extension { get; }

    public long SizeBytes { get; }

    public string SizeText => SizeBytes switch
    {
        < 1024 => $"{SizeBytes} B",
        < 1024 * 1024 => $"{SizeBytes / 1024.0:0.#} KB",
        < 1024 * 1024 * 1024 => $"{SizeBytes / (1024.0 * 1024.0):0.#} MB",
        _ => $"{SizeBytes / (1024.0 * 1024.0 * 1024.0):0.##} GB",
    };
}
