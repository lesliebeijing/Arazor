using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using Xunit;

namespace Forge.Tests;

public sealed class DecorationProbeTests
{
    private readonly ITestOutputHelper _output;

    public DecorationProbeTests(ITestOutputHelper output) => _output = output;

    [AvaloniaFact]
    public void AvaloniaEdit_accepts_a_breakpoint_margin_and_line_decoration()
    {
        var view = new Forge.Probes.ProbeView();
        var window = new Window { Width = 900, Height = 600, Content = view };
        window.Show();
        TestUi.Settle(window);
        var editor = TestUi.Find<TextEditor>(view);
        editor.ApplyTemplate();
        TestUi.Settle(window);
        editor.Text = "line 1\nline 2\nline 3\nline 4\nline 5";
        TestUi.Settle(window);

        var margin = new BreakpointMargin();
        margin.Breakpoints.Add(3);
        editor.TextArea.LeftMargins.Insert(0, margin);
        editor.TextArea.TextView.BackgroundRenderers.Add(new CurrentLineProbeRenderer(3));
        editor.TextArea.TextView.HighlightedLine = 3;
        TestUi.Settle(window);
        window.UpdateLayout();
        TestUi.Settle(window);
        Assert.Contains(margin, editor.TextArea.LeftMargins);
        Assert.Equal(3, editor.TextArea.TextView.HighlightedLine);
        Assert.NotEmpty(editor.TextArea.TextView.BackgroundRenderers);
        Assert.NotNull(margin.TextView);

        var top = editor.TextArea.TextView.GetVisualTopByDocumentLine(3);
        _output.WriteLine($"margin bounds={margin.Bounds}; parent={margin.Parent}; top level={TopLevel.GetTopLevel(margin)}; " +
                          $"editor bounds={editor.Bounds}; textview bounds={editor.TextArea.TextView.Bounds}; top={top}");
        var point = margin.TranslatePoint(new Point(4, top + 8), window);
        Assert.NotNull(point);
        window.MouseDown(point!.Value, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        _output.WriteLine($"margin pointer pressed={margin.PressCount}; y={margin.LastPointerY}; last clicked={margin.LastClickedLine}; point={point}");
        Assert.Equal(3, margin.LastClickedLine);

        // The editor still edits after the extension was installed.
        editor.Document.Insert(0, "prefix\n");
        Assert.StartsWith("prefix\n", editor.Text);
        window.Close();
    }

    private sealed class BreakpointMargin : AbstractMargin
    {
        public HashSet<int> Breakpoints { get; } = new();
        public int LastClickedLine { get; private set; }
        public int PressCount { get; private set; }
        public double LastPointerY { get; private set; }

        protected override Size MeasureOverride(Size availableSize) => new(18, 0);

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            if (TextView is null || Document is null) return;
            context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
            var brush = new SolidColorBrush(Color.Parse("#E8A33D"));
            foreach (var lineNo in Breakpoints)
            {
                if (lineNo < 1 || lineNo > Document.LineCount) continue;
                var visualLine = TextView.GetVisualLine(lineNo);
                if (visualLine is null) continue;
                var top = visualLine.VisualTop - TextView.ScrollOffset.Y;
                context.DrawEllipse(brush, null, new Point(Bounds.Width / 2, top + visualLine.Height / 2), 4, 4);
            }
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (TextView is null || Document is null) return;
            var point = e.GetCurrentPoint(this);
            if (!point.Properties.IsLeftButtonPressed) return;
            PressCount++;
            LastPointerY = point.Position.Y;
            var line = TextView.GetDocumentLineByVisualTop(point.Position.Y)?.LineNumber ?? 0;
            if (line <= 0) return;
            LastClickedLine = line;
            if (!Breakpoints.Add(line)) Breakpoints.Remove(line);
            InvalidateVisual();
            e.Handled = true;
        }
    }

    private sealed class CurrentLineProbeRenderer(int line) : IBackgroundRenderer
    {
        public KnownLayer Layer => KnownLayer.Background;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            var visualLine = textView.GetVisualLine(line);
            if (visualLine is null) return;
            var brush = new SolidColorBrush(Color.Parse("#22E8A33D"));
            drawingContext.FillRectangle(brush,
                new Rect(0, visualLine.VisualTop - textView.ScrollOffset.Y, textView.Bounds.Width, visualLine.Height));
        }
    }
}
