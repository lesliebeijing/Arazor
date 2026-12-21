using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Arazor.Testing;
using Arazor.Tests.Fixtures;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// A page walked at random against a model of what it should show (<c>Fixtures/RandomList.arazor</c>): typing, adding,
/// ticking and removing rows in any order, each walk by its seed so that whatever is found is had again.
/// </summary>
public sealed class RandomListTests
{
    private static readonly string[] Words = ["a", "bb", " 中文", "", " ", "c d", "done already"];

    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void A_page_walked_at_random_shows_what_its_model_says(int seed)
    {
        var random = new Random(seed);
        var model = new List<(string Text, bool Done)>();
        var draft = "";
        var view = new RandomList();
        var window = new Window { Width = 360, Height = 480, Content = view };
        window.Show();
        TestUi.Settle(window);
        var box = TestUi.ByName<TextBox>(view, "draft");
        var add = TestUi.ByName<Button>(view, "add");
        var count = TestUi.ByName<TextBlock>(view, "count");

        void Check(string step)
        {
            TestUi.Settle(window);
            var rows = TestUi.FindAll<Button>(view).Where(button => button.Name == "row").ToArray();
            var shown = rows.Select(row => row.Content?.ToString()).ToArray();
            var meant = model.Select(row => (row.Done ? "x " : "o ") + row.Text).ToArray();
            Assert.True(shown.SequenceEqual(meant), seed + " " + step + ": rows are [" + string.Join("|", shown) + "], meant [" + string.Join("|", meant) + "]");
            Assert.True(rows.Select(row => row.Classes.Contains("done")).SequenceEqual(model.Select(row => row.Done)), seed + " " + step + ": the classes of the rows");
            Assert.Equal(model.Count + " item(s)", count.Text);
            Assert.Equal(draft, box.Text);
            Assert.Equal(draft.Trim().Length > 0, add.IsEnabled);
            Assert.Equal(model.Count, TestUi.FindAll<Button>(view).Count(button => button.Name == "remove"));
        }

        Check("opened");
        for (var step = 0; step < 120; step++)
        {
            switch (random.Next(model.Count == 0 ? 3 : 5))
            {
                case 0:
                case 1:
                    draft = Words[random.Next(Words.Length)];
                    TestUi.SetText(window, "draft", draft);
                    break;
                case 2:
                    // What the page does with a click: an add where the draft says something, nothing where it does not.
                    TestUi.Click(window, add);
                    if (draft.Trim().Length > 0)
                    {
                        model.Add((draft, false));
                        draft = "";
                    }
                    break;
                case 3:
                    // The rows in the order the page shows them in, which is the model's.
                    var ticked = random.Next(model.Count);
                    TestUi.Click(window, TestUi.FindAll<Button>(view).Where(button => button.Name == "row").ToArray()[ticked]);
                    model[ticked] = (model[ticked].Text, !model[ticked].Done);
                    break;
                default:
                    var removed = random.Next(model.Count);
                    TestUi.Click(window, TestUi.FindAll<Button>(view).Where(button => button.Name == "remove").ToArray()[removed]);
                    model.RemoveAt(removed);
                    break;
            }
            Check("step " + step);
        }
        window.Close();
    }
}
