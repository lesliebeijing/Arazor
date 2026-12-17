using Avalonia.Media;
using AvaloniaEdit.Document;
using Arazor.Runtime;

namespace Forge.Models;

/// <summary>One open document: the AvaloniaEdit document is the single source of text.</summary>
public sealed class EditorTab
{
    private static readonly IBrush ActiveBackground = new SolidColorBrush(Color.Parse("#1B2836"));
    private static readonly IBrush InactiveBackground = new SolidColorBrush(Color.Parse("#101820"));
    private static readonly IBrush ActiveForeground = new SolidColorBrush(Color.Parse("#F3F7FB"));
    private static readonly IBrush InactiveForeground = new SolidColorBrush(Color.Parse("#94A3B8"));

    public EditorTab(string filePath, string text, DateTime lastWriteTimeUtc)
    {
        FilePath = Path.GetFullPath(filePath);
        FileName = Path.GetFileName(FilePath);
        LastWriteTimeUtc = lastWriteTimeUtc;
        SavedText = text;
        Document = new TextDocument(text);
        Document.TextChanged += (_, _) => IsDirty.Value = true;
    }

    public string FilePath { get; }

    public string FileName { get; }

    public TextDocument Document { get; }

    public Signal<bool> IsDirty { get; } = new(false);

    public Signal<bool> IsActive { get; } = new(false);

    public Signal<bool> HasExternalChange { get; } = new(false);

    /// <summary>LSP document version; bumped for each change sent to the server.</summary>
    public int Version { get; set; } = 1;

    public DateTime LastWriteTimeUtc { get; set; }

    public string SavedText { get; set; }

    public IBrush TabBackground => IsActive.Value ? ActiveBackground : InactiveBackground;

    public IBrush TabForeground => IsActive.Value ? ActiveForeground : InactiveForeground;

    public string TabLabel => IsDirty.Value ? FileName + "  ●" : FileName;

    public void MarkSaved(string text, DateTime lastWriteTimeUtc)
    {
        SavedText = text;
        LastWriteTimeUtc = lastWriteTimeUtc;
        IsDirty.Value = false;
        HasExternalChange.Value = false;
    }

    public void MarkExternalChange() => HasExternalChange.Value = true;
}
