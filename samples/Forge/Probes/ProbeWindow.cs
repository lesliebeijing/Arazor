using Avalonia.Controls;

namespace Forge.Probes;

public sealed class ProbeWindow : Window
{
    public ProbeWindow()
    {
        Title = "Forge M0 — AvaloniaEdit probe";
        Width = 1100;
        Height = 760;
        Content = new ProbeView();
    }
}
