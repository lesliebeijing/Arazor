using Avalonia.Controls;
using Avalonia.Input;
using Lumen.Components;

namespace Lumen;

public sealed class ImageDetailWindow : Window
{
    public ImageDetailWindow(string imagePath)
    {
        Title = $"Lumen — {Path.GetFileName(imagePath)}";
        Width = 1000;
        Height = 720;
        MinWidth = 640;
        MinHeight = 480;

        View = new ImageDetailView { ImagePath = imagePath };
        Content = View;
        Closed += (_, _) => View.StopForClose();
        KeyDown += (_, e) => View.HandleWindowKey(e);
    }

    public ImageDetailView View { get; }
}
