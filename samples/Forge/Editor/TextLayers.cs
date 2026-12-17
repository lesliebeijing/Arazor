using Avalonia;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Rendering;
using Forge.Lsp;

namespace Forge.Editor;

/// <summary>Wavy underlines for the current document's LSP diagnostics.</summary>
public sealed class DiagnosticRenderer : IBackgroundRenderer
{
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#FF5D6C"));
    private static readonly IBrush WarningBrush = new SolidColorBrush(Color.Parse("#E8A33D"));
    private static readonly IBrush InfoBrush = new SolidColorBrush(Color.Parse("#7CC4FF"));
    private readonly List<LspDiagnostic> _diagnostics = new();

    public KnownLayer Layer => KnownLayer.Selection;

    public void Set(IEnumerable<LspDiagnostic> diagnostics)
    {
        _diagnostics.Clear();
        _diagnostics.AddRange(diagnostics);
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_diagnostics.Count == 0 || textView.Document is not { } document) return;
        foreach (var diagnostic in _diagnostics)
        {
            var startLine = diagnostic.Range.Start.Line + 1;
            if (startLine < 1 || startLine > document.LineCount) continue;
            var line = document.GetLineByNumber(startLine);
            var startColumn = Math.Clamp(diagnostic.Range.Start.Character, 0, line.Length);
            var endColumn = diagnostic.Range.End.Line == diagnostic.Range.Start.Line
                ? Math.Clamp(diagnostic.Range.End.Character, 0, line.Length)
                : line.Length;
            if (endColumn <= startColumn) endColumn = Math.Min(line.Length, startColumn + 1);
            var start = textView.GetVisualPosition(new TextViewPosition(diagnostic.Range.Start.Line + 1, startColumn + 1), VisualYPosition.LineBottom);
            var end = textView.GetVisualPosition(new TextViewPosition(diagnostic.Range.Start.Line + 1, endColumn + 1), VisualYPosition.LineBottom);
            var brush = diagnostic.Severity switch { 1 => ErrorBrush, 2 => WarningBrush, _ => InfoBrush };
            var pen = new Pen(brush, 1.25);
            var x = start.X;
            var target = Math.Max(start.X + 4, end.X);
            var up = true;
            while (x < target)
            {
                var next = Math.Min(x + 3, target);
                drawingContext.DrawLine(pen,
                    new Point(x, start.Y - (up ? 0 : 1.5)),
                    new Point(next, start.Y - (up ? 1.5 : 0)));
                x = next;
                up = !up;
            }
        }
    }
}

/// <summary>A restrained background for all document occurrences of the symbol at the caret.</summary>
public sealed class DocumentHighlightRenderer : IBackgroundRenderer
{
    private static readonly IBrush HighlightBrush = new SolidColorBrush(Color.Parse("#337CC4FF"));
    private readonly List<LspDocumentHighlight> _highlights = new();

    public KnownLayer Layer => KnownLayer.Selection;

    public void Set(IEnumerable<LspDocumentHighlight> highlights)
    {
        _highlights.Clear();
        _highlights.AddRange(highlights);
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_highlights.Count == 0 || textView.Document is not { } document) return;
        foreach (var highlight in _highlights)
        {
            var startLine = highlight.Range.Start.Line + 1;
            var endLine = highlight.Range.End.Line + 1;
            if (startLine < 1 || startLine > document.LineCount || endLine < 1 || endLine > document.LineCount) continue;
            var startDocumentLine = document.GetLineByNumber(startLine);
            var endDocumentLine = document.GetLineByNumber(endLine);
            var startColumn = Math.Clamp(highlight.Range.Start.Character, 0, startDocumentLine.Length);
            var endColumn = Math.Clamp(highlight.Range.End.Character, 0, endDocumentLine.Length);
            var start = textView.GetVisualPosition(new TextViewPosition(startLine, startColumn + 1), VisualYPosition.LineTop);
            var end = textView.GetVisualPosition(new TextViewPosition(endLine, endColumn + 1), VisualYPosition.LineBottom);
            var x = Math.Min(start.X, end.X);
            var width = Math.Max(2, Math.Abs(end.X - start.X));
            var top = Math.Min(start.Y, end.Y);
            var height = Math.Max(2, Math.Abs(end.Y - start.Y));
            drawingContext.FillRectangle(HighlightBrush, new Rect(x, top, width, height));
        }
    }
}
