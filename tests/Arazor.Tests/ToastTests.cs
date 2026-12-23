using System;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Arazor.Controls;
using Arazor.Testing;
using Xunit;

namespace Arazor.Tests;

/// <summary>Toasts over a window: a message that is a live region, closes when asked, and is found by its text.</summary>
public sealed class ToastTests
{
    private static Window Show()
    {
        var button = new Button { Content = "go" };
        var window = new Window { Width = 400, Height = 300, Content = button };
        window.Show();
        TestUi.Settle(window);
        return window;
    }

    [AvaloniaFact]
    public void A_toast_is_over_the_window_by_its_text_with_its_kind_and_is_closed()
    {
        var window = Show();
        var owner = (Control)window.Content!;
        var session = Toast.Show(owner, "Saved", ToastKind.Success, TimeSpan.Zero);
        TestUi.Settle(window);
        Assert.True(session.IsOpen);
        var text = TestUi.Find<TextBlock>(window, item => item.Text == "Saved");
        var toast = Assert.IsType<Border>(text.Parent);
        Assert.Contains("toast", toast.Classes);
        Assert.Contains("toast-success", toast.Classes);
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(toast));
        Assert.Equal("Saved", AutomationProperties.GetName(toast));

        session.Close();
        TestUi.Settle(window);
        Assert.False(session.IsOpen);
        Assert.Null(TestUi.Maybe<TextBlock>(window, item => item.Text == "Saved"));
        window.Close();
    }

    [AvaloniaFact]
    public void Two_toasts_stack_and_an_error_is_assertive()
    {
        var window = Show();
        var owner = (Control)window.Content!;
        var first = Toast.Show(owner, "One", duration: TimeSpan.Zero);
        var second = Toast.Show(owner, "Two", ToastKind.Error, TimeSpan.Zero);
        TestUi.Settle(window);
        Assert.Equal(2, TestUi.FindAll<TextBlock>(window).Count(item => item.Classes.Contains("toast-message")));
        Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(second.Content));

        first.Close();
        Assert.True(second.IsOpen);
        TestUi.Settle(window);
        Assert.Null(TestUi.Maybe<TextBlock>(window, item => item.Text == "One"));
        Assert.NotNull(TestUi.Maybe<TextBlock>(window, item => item.Text == "Two"));
        second.Close();
        window.Close();
    }
}
