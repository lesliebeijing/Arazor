using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Arazor.Testing;
using Arazor.Tests.Fixtures.Bound;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// End to end: a binding whose two sides are not the same type. Numbers and dates go through text in a format and
/// back through the culture, a number that does not fit a cast goes by it, an <c>object</c> is tested for what the
/// target holds, and a converter says how a type of its own is written and read.
/// </summary>
public sealed class BindConversionTests
{
    private static Window Show(Control content)
    {
        var window = new Window { Width = 500, Height = 800, Content = content };
        window.Show();
        TestUi.Settle(window);
        return window;
    }

    /// <summary>Runs a test in a culture: what is shown and what is typed are read by it.</summary>
    private static void In(string culture, Action run)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(culture);
        try { run(); }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [AvaloniaFact]
    public void Numbers_show_in_their_format_and_are_read_by_the_culture()
    {
        In("de-DE", () =>
        {
            var host = new BindConversions();
            var window = Show(host);
            var count = TestUi.ByName<TextBox>(host, "count");
            var ratio = TestUi.ByName<TextBox>(host, "ratio");

            // The format shapes what is shown, the culture says what the marks mean: 1.234 is one thousand two hundred and thirty-four.
            Assert.Equal("1.234", count.Text);
            Assert.Equal("1,5", ratio.Text);

            // Typed, the number is read as it goes; a number that is not one yet ("123.") writes nothing.
            host.SetCount(12);
            TestUi.Settle(window);
            Assert.Equal("12", count.Text);
            count.Focus();
            count.CaretIndex = count.Text!.Length;
            TestUi.Type(window, count, "3");
            Assert.Equal("123", count.Text);
            Assert.Equal(123, host.Count);
            TestUi.Type(window, count, ".");
            Assert.Equal("123.", count.Text);
            Assert.Equal(123, host.Count);

            // While the box has the focus what was typed stays as typed: the format is not written under the cursor.
            Assert.Equal("123.", count.Text);


            // Leaving it shows the target again, in its format.
            ratio.Focus();
            TestUi.Settle(window);
            Assert.Equal("123", count.Text);

            // Half a number from a number that is not it: the target keeps what it had, not the 12 the parser would make.
            host.SetCount(7);
            TestUi.Settle(window);
            count.Focus();
            count.Text = "12.";
            TestUi.Settle(window);
            Assert.Equal(7, host.Count);

            // A number is read by the culture: a comma is the decimal mark here.
            ratio.Text = "2,25";
            TestUi.Settle(window);
            Assert.Equal(2.25, host.Ratio);
            Assert.Equal("2,25", ratio.Text);

            // What is given from outside is shown with the format (the box left its focus above).
            ratio.Focus();
            TestUi.Settle(window);
            host.SetCount(1234);
            TestUi.Settle(window);
            Assert.Equal("1.234", count.Text);
            window.Close();
        });
    }

    [AvaloniaFact]
    public void A_date_is_written_and_read_in_its_format_and_a_date_that_does_not_read_writes_nothing()
    {
        In("de-DE", () =>
        {
            var host = new BindConversions();
            var window = Show(host);
            var when = TestUi.ByName<TextBox>(host, "when");

            Assert.Equal("2026-12-23", when.Text);
            when.Text = "2027-01-02";
            TestUi.Settle(window);
            Assert.Equal(new DateTime(2027, 1, 2), host.When);

            // Not the format the binding says: read with it, and it is not that date; nothing is written.
            when.Text = "02.01.2027";
            TestUi.Settle(window);
            Assert.Equal(new DateTime(2027, 1, 2), host.When);

            // A date the format reads, written again in the format.
            host.SetWhen(new DateTime(2028, 3, 4));
            TestUi.Settle(window);
            Assert.Equal("2028-03-04", when.Text);
            window.Close();
        });
    }

    [AvaloniaFact]
    public void An_empty_text_clears_a_nullable_target_and_the_null_shows_as_empty()
    {
        In("de-DE", () =>
        {
            var host = new BindConversions();
            var window = Show(host);
            var maybe = TestUi.ByName<TextBox>(host, "maybe");
            var maybeDay = TestUi.ByName<TextBox>(host, "maybeDay");

            Assert.True(string.IsNullOrEmpty(maybe.Text));
            Assert.True(string.IsNullOrEmpty(maybeDay.Text));

            maybe.Text = "42";
            TestUi.Settle(window);
            Assert.Equal(42, host.Maybe);
            maybe.Text = "";
            TestUi.Settle(window);
            Assert.Null(host.Maybe);

            maybeDay.Text = "2026-12-24";
            TestUi.Settle(window);
            Assert.Equal(new DateTime(2026, 12, 24), host.MaybeDay);
            maybeDay.Text = "   ";
            TestUi.Settle(window);
            Assert.Null(host.MaybeDay);

            // Given from outside: a value is shown in the format, and no value gives no text, not an exception.
            host.SetMaybeDay(new DateTime(2027, 5, 6));
            TestUi.Settle(window);
            Assert.Equal("2027-05-06", maybeDay.Text);
            host.SetMaybeDay(null);
            TestUi.Settle(window);
            Assert.True(string.IsNullOrEmpty(maybeDay.Text));
            window.Close();
        });
    }

    [AvaloniaFact]
    public void A_number_that_does_not_fit_the_target_goes_through_a_cast()
    {
        var host = new BindConversions();
        var window = Show(host);
        var level = TestUi.ByName<Slider>(host, "level");

        Assert.Equal(3, level.Value);
        level.Value = 7.6;
        Assert.Equal(7, host.Level);
        host.SetLevel(5);
        TestUi.Settle(window);
        Assert.Equal(5, level.Value);
        window.Close();
    }

    [AvaloniaFact]
    public void What_an_object_holds_of_the_targets_type_is_written_and_none_of_it_clears_a_nullable_target()
    {
        var host = new BindConversions();
        var window = Show(host);
        var pick = TestUi.ByName<ListBox>(host, "pick");

        pick.SelectedIndex = 1;
        TestUi.Settle(window);
        Assert.Same(host.Entries[1], host.Picked);

        host.SetPicked(host.Entries[0]);
        TestUi.Settle(window);
        Assert.Equal(0, pick.SelectedIndex);

        // No selection: the object holds nothing of the target's type, and the target is cleared.
        pick.SelectedIndex = -1;
        TestUi.Settle(window);
        Assert.Null(host.Picked);
        window.Close();
    }

    [AvaloniaFact]
    public void A_converter_writes_the_target_and_reads_it_back_and_text_it_cannot_read_writes_nothing()
    {
        In("de-DE", () =>
        {
            var host = new BindConversions();
            var window = Show(host);
            var money = TestUi.ByName<TextBox>(host, "money");

            Assert.Equal("12,50", money.Text);
            money.Text = "3,75";
            TestUi.Settle(window);
            Assert.Equal(new Money(3.75m), host.Money);

            // The converter throws FormatException for text it cannot read: the target stays as it was.
            money.Text = "abc";
            TestUi.Settle(window);
            Assert.Equal(new Money(3.75m), host.Money);
            Assert.Equal("abc", money.Text);

            host.SetMoney(new Money(100m));
            TestUi.Settle(window);
            Assert.Equal("100,00", money.Text);
            window.Close();
        });
    }

    [AvaloniaFact]
    public void A_component_whose_parameter_is_text_takes_the_targets_format_and_reads_what_it_hands_back()
    {
        In("de-DE", () =>
        {
            var host = new BindConversions();
            var window = Show(host);
            var component = TestUi.ByName<NameBox>(host, "viaComponent");
            var box = TestUi.ByName<TextBox>(component, "box");

            Assert.Equal("1.234", box.Text);
            host.SetCount(12);
            TestUi.Settle(window);
            Assert.Equal("12", box.Text);

            box.Focus();
            box.CaretIndex = box.Text!.Length;
            TestUi.Type(window, box, "3");
            Assert.Equal(123, host.Count);

            // Handed back as text that is no number: the target keeps its value.
            TestUi.Type(window, box, ".");
            Assert.Equal(123, host.Count);
            Assert.Equal("123.", box.Text);

            host.SetCount(42);
            TestUi.Settle(window);
            Assert.Equal("42", box.Text);
            window.Close();
        });
    }
}
