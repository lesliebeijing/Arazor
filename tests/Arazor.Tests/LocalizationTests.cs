using System;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Arazor.Runtime;
using Arazor.Testing;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// The application's culture: a <see cref="Localization.Text"/> read is followed by the effects that made it, and
/// <see cref="Localization.SetCulture(CultureInfo)"/> changes what they show without rebuilding any control.
/// </summary>
public sealed class LocalizationTests
{
    [Fact]
    public void Text_follows_the_culture_and_is_read_again_when_it_changes()
    {
        var before = CultureInfo.CurrentCulture;
        var beforeUi = CultureInfo.CurrentUICulture;
        var beforeLookup = Localization.Lookup;
        try
        {
            Localization.Lookup = (key, culture) => key != "hello" ? null : culture.Name == "fr-FR" ? "Bonjour" : "Hello";
            using var scope = new ReactiveScope();
            var text = new Signal<string>("");
            scope.Effect(() => text.Value = Localization.Text("hello"));
            Assert.Equal("Hello", text.Value);

            Localization.SetCulture("fr-FR");
            Assert.Equal("Bonjour", text.Value);
            Assert.Equal("fr-FR", CultureInfo.CurrentCulture.Name);
            Assert.Equal("fr-FR", CultureInfo.CurrentUICulture.Name);

            Localization.SetCulture(CultureInfo.InvariantCulture);
            Assert.Equal("Hello", text.Value);

            // A key with no text from the lookup is its fallback, or the key itself.
            Assert.Equal("missing", Localization.Text("missing"));
            Assert.Equal("备用", Localization.Text("missing", "备用"));
        }
        finally
        {
            Localization.Lookup = beforeLookup;
            Localization.SetCulture(before);
            CultureInfo.CurrentUICulture = beforeUi;
        }
    }

    [Fact]
    public void Format_reads_numbers_by_the_culture_shown()
    {
        var before = CultureInfo.CurrentCulture;
        var beforeUi = CultureInfo.CurrentUICulture;
        var beforeLookup = Localization.Lookup;
        try
        {
            Localization.Lookup = (key, _) => key == "price" ? "{0:N1}" : null;
            Localization.SetCulture("de-DE");
            Assert.Equal("1,5", Localization.Format("price", 1.5));

            Localization.SetCulture("en-US");
            Assert.Equal("1.5", Localization.Format("price", 1.5));
        }
        finally
        {
            Localization.Lookup = beforeLookup;
            Localization.SetCulture(before);
            CultureInfo.CurrentUICulture = beforeUi;
        }
    }

    [AvaloniaFact]
    public void A_control_is_found_by_the_accessible_name_it_was_given()
    {
        var button = new Button();
        Avalonia.Automation.AutomationProperties.SetName(button, "Save");
        var other = new Button();
        Avalonia.Automation.AutomationProperties.SetName(other, "Save");
        var panel = new StackPanel();
        panel.Children.Add(button);
        panel.Children.Add(other);
        Assert.Equal(2, TestUi.FindAllByAccessibleName<Button>(panel, "Save").Length);
        Assert.Same(button, TestUi.ByAccessibleName<Button>(panel, "Save"));
    }
}
