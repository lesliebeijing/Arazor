using Avalonia;
using Avalonia.Controls;
using Xunit;

namespace FlowDeck.Tests;

/// <summary>
/// The windows of this application in a test, and its board: the cards, the columns, the tabs. Finding a control,
/// clicking it, dragging it, waiting for it: <c>TestUi</c>, shared with the tests of every Arazor application
/// (Arazor.Testing).
/// </summary>
internal static class DeckUi
{
    public static (Window Window, MainView View) OpenFreshApp()
    {
        TestData.UseFreshFile();
        return OpenApp();
    }

    public static (Window Window, MainView View) OpenApp()
    {
        var window = new MainWindow();
        window.Show();
        TestUi.Settle(window);
        var view = Assert.IsType<MainView>(window.Content);
        TestUi.WaitUntil(window, () => !view.IsLoadingForTests);
        TestUi.Settle(window);
        return (window, view);
    }

    public static void WaitForSaved(Window window, MainView view)
        => TestUi.WaitUntil(window, () => !view.HasPendingSaveForTests);

    /// <summary>Drags a card to a point of the window, through the middle: what the application needs to see to move it.</summary>
    public static void DragCardTo(Window window, Control card, Point target)
    {
        var start = TestUi.Center(window, card);
        TestUi.MouseDown(window, start);
        TestUi.MouseMove(window, new Point((start.X + target.X) / 2, (start.Y + target.Y) / 2));
        TestUi.MouseMove(window, target);
        TestUi.MouseUp(window, target);
    }

    /// <summary>The card of a column that shows a title, by the first text in it.</summary>
    public static Border Card(Visual root, string title)
        => TestUi.Find<Border>(root, border => border.Classes.Contains("card")
            && TestUi.Descendants(border).OfType<TextBlock>().Any(text => text.Text == title));

    public static Border Column(Visual root, string title)
        => TestUi.Find<Border>(root, border => border.Classes.Contains("board-column")
            && TestUi.Descendants(border).OfType<TextBlock>().Any(text => text.Text == title));

    public static Button BoardTab(Visual root, string title)
        => TestUi.Find<Button>(root, button => button.Classes.Contains("board-tab")
            && button.Content is string text && text == title);
}
