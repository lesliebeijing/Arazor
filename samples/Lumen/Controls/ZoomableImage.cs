using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Lumen.Controls;

/// <summary>
/// Draws an image with fit-to-window, wheel zoom anchored at the pointer, and left-button panning.
/// Zoom is relative to fit: 1.0 means the picture fits inside the control.
/// </summary>
public sealed class ZoomableImage : Control
{
    public const double MinZoom = 0.05;
    public const double MaxZoom = 32.0;

    public static readonly StyledProperty<Bitmap?> SourceProperty =
        AvaloniaProperty.Register<ZoomableImage, Bitmap?>(nameof(Source));

    private static readonly IBrush BackgroundBrush = new SolidColorBrush(Color.Parse("#05080D"));
    private static readonly IBrush LabelBackground = new SolidColorBrush(Color.Parse("#B3000000"));
    private static readonly IBrush LabelForeground = new SolidColorBrush(Color.Parse("#F1F5F9"));
    private static readonly Typeface LabelTypeface = new("Inter");

    private double _zoom = 1.0;
    private Vector _offset;
    private bool _dragging;
    private Point _dragStart;
    private Vector _dragStartOffset;
    private IPointer? _dragPointer;

    public ZoomableImage()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public Bitmap? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>Zoom relative to fit; 1.0 is the covered image size.</summary>
    public double Zoom => _zoom;

    /// <summary>Translation in DIPs away from the centered image position.</summary>
    public Vector Offset => _offset;

    /// <summary>Screen DIPs per image pixel at the current zoom.</summary>
    public double CurrentScale
    {
        get
        {
            if (Source is not { } image || Bounds.Width <= 0 || Bounds.Height <= 0) return 0;
            var fit = FitScale();
            return fit * _zoom;
        }
    }

    public double ZoomPercent => CurrentScale * 100;

    static ZoomableImage()
    {
        AffectsRender<ZoomableImage>(SourceProperty);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SourceProperty) return;
        _dragging = false;
        _dragPointer = null;
        _zoom = 1.0;
        _offset = default;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
        => new(
            double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? 0 : availableSize.Height);

    public void FitToWindow()
    {
        _zoom = 1.0;
        _offset = default;
        InvalidateVisual();
    }

    public void ZoomIn() => ZoomTo(_zoom * 1.25, Center());

    public void ZoomOut() => ZoomTo(_zoom / 1.25, Center());

    public void ZoomToActual()
    {
        if (Source is null) return;
        var fit = FitScale();
        if (fit <= 0) return;
        ZoomTo(1.0 / fit, Center());
    }

    /// <summary>Sets zoom relative to fit while keeping a viewport anchor over the same image point.</summary>
    public void ZoomTo(double zoom, Point anchor)
    {
        if (Source is not { } image || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var fit = FitScale();
        if (fit <= 0) return;
        var nextZoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        var oldScale = fit * _zoom;
        var newScale = fit * nextZoom;
        if (oldScale <= 0) return;

        var pixel = image.PixelSize;
        var oldWidth = pixel.Width * oldScale;
        var oldHeight = pixel.Height * oldScale;
        var oldLeft = (Bounds.Width - oldWidth) / 2 + _offset.X;
        var oldTop = (Bounds.Height - oldHeight) / 2 + _offset.Y;
        var imageX = (anchor.X - oldLeft) / oldScale;
        var imageY = (anchor.Y - oldTop) / oldScale;

        var newWidth = pixel.Width * newScale;
        var newHeight = pixel.Height * newScale;
        _zoom = nextZoom;
        _offset = new Vector(
            anchor.X - imageX * newScale - (Bounds.Width - newWidth) / 2,
            anchor.Y - imageY * newScale - (Bounds.Height - newHeight) / 2);
        ClampOffset();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(BackgroundBrush, new Rect(Bounds.Size));
        if (Source is not { } image || Bounds.Width <= 0 || Bounds.Height <= 0) return;

        ClampOffset();
        var pixel = image.PixelSize;
        if (pixel.Width <= 0 || pixel.Height <= 0) return;
        var scale = CurrentScale;
        if (scale <= 0) return;
        var width = pixel.Width * scale;
        var height = pixel.Height * scale;
        var target = new Rect(
            (Bounds.Width - width) / 2 + _offset.X,
            (Bounds.Height - height) / 2 + _offset.Y,
            width,
            height);
        context.DrawImage(image, new Rect(0, 0, pixel.Width, pixel.Height), target);
        DrawZoomLabel(context, scale);
    }

    private void DrawZoomLabel(DrawingContext context, double scale)
    {
        var text = new FormattedText(
            $"{Math.Round(scale * 100):0}%",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            LabelTypeface,
            12,
            LabelForeground);
        var left = 12.0;
        var top = Math.Max(10, Bounds.Height - text.Height - 14);
        context.FillRectangle(
            LabelBackground,
            new Rect(left - 6, top - 3, text.Width + 12, text.Height + 6));
        context.DrawText(text, new Point(left, top));
    }

    private double FitScale()
    {
        if (Source is not { } image) return 0;
        var pixel = image.PixelSize;
        if (pixel.Width <= 0 || pixel.Height <= 0) return 0;
        return Math.Min(Bounds.Width / pixel.Width, Bounds.Height / pixel.Height);
    }

    private Point Center() => new(Bounds.Width / 2, Bounds.Height / 2);

    private void ClampOffset()
    {
        if (Source is not { } image) return;
        var scale = CurrentScale;
        if (scale <= 0)
        {
            _offset = default;
            return;
        }
        var pixel = image.PixelSize;
        var overflowX = Math.Max(0, (pixel.Width * scale - Bounds.Width) / 2);
        var overflowY = Math.Max(0, (pixel.Height * scale - Bounds.Height) / 2);
        _offset = new Vector(
            Math.Clamp(_offset.X, -overflowX, overflowX),
            Math.Clamp(_offset.Y, -overflowY, overflowY));
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Source is null || e.Delta.Y == 0) return;
        var factor = Math.Pow(1.2, e.Delta.Y);
        ZoomTo(_zoom * factor, e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Source is null) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        _dragging = true;
        _dragStart = e.GetPosition(this);
        _dragStartOffset = _offset;
        _dragPointer = e.Pointer;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging || !ReferenceEquals(_dragPointer, e.Pointer)) return;
        var delta = e.GetPosition(this) - _dragStart;
        _offset = _dragStartOffset + delta;
        ClampOffset();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragPointer == null) return;
        e.Pointer.Capture(null);
        _dragPointer = null;
        _dragging = false;
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragPointer = null;
        _dragging = false;
    }
}
