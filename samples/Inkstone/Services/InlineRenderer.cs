using Avalonia.Controls.Documents;
using Avalonia.Media;
using Inkstone.Models;

namespace Inkstone.Services;

/// <summary>
/// Runtime Markdown inlines are data-dependent, so they are built in C# from the parsed tree rather than with
/// Arazor's compile-time inline markup. The Arazor inline syntax is used for the static empty-state text.
/// </summary>
public static class InlineRenderer
{
    private static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#8A3F2B"));
    private static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#8A7A65"));
    private static readonly IBrush CodeBackground = new SolidColorBrush(Color.Parse("#F0E5D3"));
    private static readonly FontFamily CodeFont = new("Menlo");

    public static void Render(InlineCollection target, IReadOnlyList<MdInline> inlines)
    {
        target.Clear();
        Append(target, inlines);
    }

    private static void Append(InlineCollection target, IReadOnlyList<MdInline> inlines)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case MdText text:
                    target.Add(new Run { Text = text.Text });
                    break;
                case MdStrong strong:
                {
                    var span = new Span { FontWeight = FontWeight.SemiBold };
                    Append(span.Inlines, strong.Inlines);
                    target.Add(span);
                    break;
                }
                case MdEmphasis emphasis:
                {
                    var span = new Span { FontStyle = FontStyle.Italic };
                    Append(span.Inlines, emphasis.Inlines);
                    target.Add(span);
                    break;
                }
                case MdCodeSpan code:
                    target.Add(new Run
                    {
                        Text = code.Code,
                        FontFamily = CodeFont,
                        Background = CodeBackground,
                        Foreground = Accent,
                    });
                    break;
                case MdLink link:
                {
                    var span = new Span
                    {
                        Foreground = Accent,
                        TextDecorations = TextDecorations.Underline,
                    };
                    Append(span.Inlines, link.Inlines);
                    target.Add(span);
                    break;
                }
                case MdImageInline image:
                    target.Add(new Run
                    {
                        Text = string.IsNullOrEmpty(image.Alt) ? "[图片]" : $"[图片：{image.Alt}]",
                        Foreground = Muted,
                        FontStyle = FontStyle.Italic,
                    });
                    break;
                case MdHardBreak:
                    target.Add(new LineBreak());
                    break;
            }
        }
    }
}
