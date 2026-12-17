using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.Editing;

namespace Forge.Editor;

/// <summary>Left-margin breakpoint dots; a click reports its 1-based source line.</summary>
public sealed class BreakpointMargin : AbstractMargin
{
    private static readonly IBrush BreakpointBrush = new SolidColorBrush(Color.Parse("#FF5D6C"));
    private readonly HashSet<int> _lines = new();

    public event Action<int>? LineClicked;

    public void SetLines(IEnumerable<int> lines)
    {
        _lines.Clear();
        foreach (var line in lines) _lines.Add(line);
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => new(18, 0);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (TextView is null || Document is null) return;
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        foreach (var line in _lines)
        {
            if (line < 1 || line > Document.LineCount) continue;
            var visual = TextView.GetVisualLine(line);
            if (visual is null) continue;
            var top = visual.VisualTop - TextView.ScrollOffset.Y;
            context.DrawEllipse(BreakpointBrush, null, new Point(Bounds.Width / 2, top + visual.Height / 2), 4, 4);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (TextView is null || Document is null) return;
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) return;
        var line = TextView.GetDocumentLineByVisualTop(point.Position.Y)?.LineNumber ?? 0;
        if (line <= 0) return;
        LineClicked?.Invoke(line);
        e.Handled = true;
    }
}
