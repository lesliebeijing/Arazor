using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using SnippetVault.Services;
using Xunit;

namespace SnippetVault.Tests;

public sealed class PersistenceTests
{
    [AvaloniaFact]
    public void Saved_snippets_are_loaded_by_a_new_window()
    {
        var (window, view) = VaultUi.OpenFreshApp();

        VaultUi.CreateSnippet(window, "Persisted", "C#", "tag", "persisted body");
        var favorite = TestUi.Find<CheckBox>(window, checkBox => checkBox.Content is string label && label == "收藏这个片段");
        TestUi.Click(window, favorite);
        TestUi.Click(window, TestUi.Button(window, "保存"));
        Assert.Single(view.Snippets);

        var dataPath = Environment.GetEnvironmentVariable(SnippetStore.DataPathEnvironmentVariable);
        Assert.NotNull(dataPath);
        Assert.True(File.Exists(dataPath));

        window.Close();
        TestUi.Settle(window);

        var next = new MainWindow();
        var loaded = Assert.IsType<MainView>(next.Content);
        next.Show();
        TestUi.Settle(next);

        var snippet = Assert.Single(loaded.Snippets);
        Assert.Equal("Persisted", snippet.Title);
        Assert.Equal("C#", snippet.Language);
        Assert.Equal(new[] { "tag" }, snippet.Tags);
        Assert.Equal("persisted body", snippet.Content);
        Assert.True(snippet.IsFavorite);
        Assert.DoesNotContain(TestUi.FindAll<TextBox>(next), box => box.PlaceholderText == "给片段起个名字");
    }

    [AvaloniaFact]
    public void Corrupt_data_file_is_reported_and_backed_up()
    {
        var directory = TestData.NewDirectory();
        var dataPath = Path.Combine(directory, "snippets.json");
        File.WriteAllText(dataPath, "{ this is not json");
        TestData.UsePath(dataPath);

        var window = new MainWindow();
        var view = Assert.IsType<MainView>(window.Content);
        window.Show();
        TestUi.Settle(window);

        Assert.Empty(view.Snippets);
        Assert.NotEmpty(Directory.GetFiles(directory, "snippets.corrupt-*.json"));
        Assert.Contains(TestUi.FindAll<TextBlock>(window), text => text.Text?.Contains("数据文件损坏") == true);
    }

    [AvaloniaFact]
    public void Save_failure_is_reported_and_keeps_the_editor_state()
    {
        var directory = TestData.NewDirectory();
        TestData.UsePath(directory);

        var window = new MainWindow();
        var view = Assert.IsType<MainView>(window.Content);
        window.Show();
        TestUi.Settle(window);

        VaultUi.CreateSnippet(window, "Not written", "C#", "x", "body");

        Assert.Single(view.Snippets);
        Assert.Contains(TestUi.FindAll<TextBlock>(window), text => text.Text == "保存失败");
        Assert.Equal("Not written", TestUi.Find<TextBox>(window, box => box.PlaceholderText == "给片段起个名字").Text);
        Assert.Equal("body", TestUi.Find<TextBox>(window, box => box.PlaceholderText == "在这里写代码片段...").Text);
    }
}
