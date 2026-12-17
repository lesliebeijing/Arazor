using Avalonia.Media.Imaging;

namespace Lumen.Services;

public static class ImageLoader
{
    public static Bitmap LoadFull(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return new Bitmap(stream);
    }
}
