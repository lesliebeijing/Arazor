using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Arazor.Runtime;
using Arazor.Tests.Fixtures;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// A string expression given to a property of a type that has a literal form (<c>Foreground="@(_failed ? "#EF4444" : "#22C55E")"</c>,
/// <c>Fixtures/StringForms.arazor</c>): what the generator reads the literal as, the run time reads the string as.
/// </summary>
public sealed class StringFormTests
{
    private static IEnumerable<ILogical> Descendants(ILogical root)
    {
        foreach (var child in root.LogicalChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static T Find<T>(Control root, string name) where T : Control
        => Descendants(root).OfType<T>().First(control => control.Name == name);

    private static void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
    }

    private static Avalonia.Media.Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    [AvaloniaFact]
    public void A_string_expression_is_read_as_the_literal_form_of_the_property_and_read_again_when_it_changes()
    {
        var view = new StringForms();
        var window = new Window { Width = 240, Height = 160, Content = view };
        window.Show();
        Settle();
        var status = Find<TextBlock>(view, "status");
        var frame = Find<Border>(view, "frame");

        Assert.Equal(Avalonia.Media.Color.Parse("#22C55E"), ColorOf(status.Foreground));
        Assert.Equal(new Thickness(8, 4), status.Padding);
        Assert.Equal("Inter", status.FontFamily.FamilyNames.PrimaryFamilyName);
        Assert.Equal(Avalonia.Media.Color.Parse("#FF0000"), ColorOf(frame.Background));
        Assert.Equal(new CornerRadius(4), frame.CornerRadius);
        Assert.Equal(new GridLength(2, GridUnitType.Star), view.ColumnHost!.Length);
        var green = status.Foreground;

        view.Failed = true;
        Settle();
        Assert.Equal(Avalonia.Media.Color.Parse("#EF4444"), ColorOf(status.Foreground));

        // One brush is made for a color and shared: coming back to a color is coming back to its brush.
        view.Failed = false;
        Settle();
        Assert.Same(green, status.Foreground);

        // A color by its name, as the generator accepts it in a literal.
        view.Tone = "AliceBlue";
        Settle();
        Assert.Equal(Avalonia.Media.Color.Parse("AliceBlue"), ColorOf(frame.Background));
        view.Tone = "Transparent";
        Settle();
        Assert.Equal(Avalonia.Media.Color.Parse("#00FFFFFF"), ColorOf(frame.Background));

        view.Pad = "1, 2, 3, 4";
        Settle();
        Assert.Equal(new Thickness(1, 2, 3, 4), status.Padding);

        view.Radius = "6, 2";
        Settle();
        Assert.Equal(new CornerRadius(6, 2), frame.CornerRadius);

        view.Font = "Menlo";
        Settle();
        Assert.Equal("Menlo", status.FontFamily.FamilyNames.PrimaryFamilyName);

        view.Column = "Auto"; // a parameter of a component is given the same reading
        Settle();
        Assert.Equal(GridLength.Auto, view.ColumnHost!.Length);
        window.Close();
    }

    [Fact]
    public void Every_color_the_framework_names_is_read_by_the_brush_reader()
    {
        // The generator accepts any of these names in a literal (it looks them up in Brushes and Colors): the run time reads them.
        foreach (var property in typeof(Brushes).GetProperties())
        {
            var brush = Assert.IsAssignableFrom<ISolidColorBrush>(Literals.Brush(property.Name));
            Assert.Equal(((ISolidColorBrush)property.GetValue(null)!).Color, brush.Color);
        }
        Assert.Equal(Avalonia.Media.Color.Parse("#808080"), ColorOf(Literals.Brush("Grey"))); // a name the reader has of its own
        Assert.Equal(Avalonia.Media.Color.Parse("#FF0000"), ColorOf(Literals.Brush("#F00")));
        // The digits are read as the generator reads a literal: #AARRGGBB, the alpha leading.
        Assert.Equal(Avalonia.Media.Color.FromArgb(0x80, 0x00, 0x00, 0xFF), ColorOf(Literals.Brush(" #800000FF ")));
        Assert.Equal(Avalonia.Media.Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), ColorOf(Literals.Brush("Transparent")));
        Assert.Same(Literals.Brush("#F00"), Literals.Brush("#FF0000")); // the same color is the same brush, however it is written
        Assert.Same(Literals.Brush("Red"), Literals.Brush("red"));
        Assert.Throws<FormatException>(() => Literals.Brush("not a color"));
        Assert.Throws<FormatException>(() => Literals.Brush("#12"));
    }

    [Fact]
    public void The_run_time_readers_say_what_they_cannot_read()
    {
        Assert.Equal(new Point(4, 8), Literals.Point(" 4, 8 "));
        Assert.Equal(new Size(3, 5), Literals.Size("3 5"));
        Assert.Equal(new Rect(1, 2, 3, 4), Literals.Rect("1,2,3,4"));
        Assert.Equal(new GridLength(1.5, GridUnitType.Star), Literals.GridLength("1.5*"));
        Assert.Equal(new GridLength(12), Literals.GridLength("12"));
        Assert.Throws<FormatException>(() => Literals.Point("4"));
        Assert.Throws<FormatException>(() => Literals.Size("a"));
        Assert.Throws<FormatException>(() => Literals.Rect("1,2,3"));
        Assert.Throws<FormatException>(() => Literals.GridLength("12px"));
        Assert.Throws<FormatException>(() => Literals.Color("nope"));
    }
}
