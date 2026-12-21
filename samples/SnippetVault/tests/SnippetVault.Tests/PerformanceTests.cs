using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using SnippetVault.Models;
using SnippetVault.Services;
using Xunit;

namespace SnippetVault.Tests;

public sealed class PerformanceTests
{
    [AvaloniaFact]
    public void Large_library_uses_virtualized_template_rows()
    {
        var dataPath = Path.Combine(TestData.NewDirectory(), "snippets.json");
        var store = new SnippetStore(dataPath);
        store.Write(dataPath, Enumerable.Range(1, 2000).Select(i => new Snippet
        {
            Title = "Snippet " + i,
            Language = i % 3 == 0 ? "C#" : i % 3 == 1 ? "SQL" : "JS",
            Tags = new[] { "tag" + (i % 10) },
            Content = "body " + i,
            IsFavorite = i % 7 == 0,
        }));
        TestData.UsePath(dataPath);

        var window = new MainWindow();
        var view = Assert.IsType<MainView>(window.Content);
        window.Show();
        TestUi.Settle(window);

        Assert.Equal(2000, view.Snippets.Count);
        Assert.Equal(2000, view.VisibleSnippets.Count);

        var rows = TestUi.FindAll<Border>(window).Count(border => border.Classes.Contains("snippet"));
        Assert.InRange(rows, 1, 50); // virtualized: only the rows in view have a control

        TestUi.SetText(window, "搜索标题、语言、标签或正文", "Snippet 1999");
        Assert.Single(view.VisibleSnippets);
        Assert.Equal("Snippet 1999", view.VisibleSnippets[0].Title);
        Assert.Single(TestUi.FindAll<Border>(window), border => border.Classes.Contains("snippet"));
    }
}
