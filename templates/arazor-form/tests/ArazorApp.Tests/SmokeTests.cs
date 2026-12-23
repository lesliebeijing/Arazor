using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace ArazorApp.Tests;

/// <summary>The form, on the headless platform: a contact is listed, validation speaks, and a valid one is added.</summary>
public sealed class SmokeTests
{
    [AvaloniaFact]
    public void A_contact_is_validated_then_added()
    {
        var window = new MainWindow();
        window.Show();
        TestUi.Settle(window);

        Assert.Contains(TestUi.FindAll<TextBlock>(window), block => block.Text == "Ada Lovelace");

        // An empty form says what is missing before anything is saved.
        TestUi.Click(window, TestUi.Button(window, "保存"));
        Assert.Contains(TestUi.FindAll<TextBlock>(window), block => block.Text == "请填写名字");

        TestUi.SetText(window, "名字", "Grace Hopper");
        TestUi.SetText(window, "name@example.com", "grace@example.com");
        TestUi.Click(window, TestUi.Button(window, "保存"));
        TestUi.WaitUntil(window, () => TestUi.FindAll<TextBlock>(window).Any(block => block.Text == "Grace Hopper"), 5000);
        window.Close();
    }
}
