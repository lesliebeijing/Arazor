using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using LogLens.Services;
using Xunit;

namespace LogLens.Tests;

public sealed class SettingsTests
{
    [Fact]
    public void Missing_settings_load_defaults()
    {
        var store = new LogLensSettingsStore(Path.Combine(TestData.NewDirectory(), "settings.json"));

        var settings = store.Load();

        Assert.True(settings.Follow);
        Assert.Empty(settings.RecentFiles);
    }

    [Fact]
    public void Save_normalizes_the_recent_list_and_load_round_trips()
    {
        var directory = TestData.NewDirectory();
        var path = Path.Combine(directory, "settings.json");
        var store = new LogLensSettingsStore(path);
        var settings = new LogLensSettings
        {
            Follow = false,
            RecentFiles = Enumerable.Range(0, 12).Select(i => $"/tmp/log-{i}.log").ToList(),
        };

        store.Save(settings);

        var loaded = new LogLensSettingsStore(path).Load();
        Assert.False(loaded.Follow);
        Assert.Equal(10, loaded.RecentFiles.Count);
        Assert.Equal("/tmp/log-0.log", loaded.RecentFiles[0]);
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(1, document.RootElement.GetProperty("version").GetInt32());
    }

    [Fact]
    public void Bad_settings_are_ignored()
    {
        var directory = TestData.NewDirectory();
        var path = Path.Combine(directory, "settings.json");
        File.WriteAllText(path, "{ broken");
        Assert.True(new LogLensSettingsStore(path).Load().Follow);

        File.WriteAllText(path, "{\"version\":2,\"follow\":false}");
        Assert.True(new LogLensSettingsStore(path).Load().Follow);
    }

    [AvaloniaFact]
    public void The_recent_path_and_follow_preference_survive_a_reopen()
    {
        TestData.UseFreshSettings();
        var path = Path.Combine(TestData.NewDirectory(), "remembered.log");
        File.WriteAllText(path, "INFO one\n");
        var (window, view) = TestUi.OpenApp();
        TestUi.OpenFile(window, view, path);
        var follow = TestUi.CheckBox(window, "跟随");
        Assert.True(follow.IsChecked);

        TestUi.Click(window, follow);
        Assert.False(follow.IsChecked);
        window.Close();

        var (reopened, secondView) = TestUi.OpenApp();
        Assert.False(TestUi.CheckBox(reopened, "跟随").IsChecked);
        TestUi.Click(reopened, TestUi.Button(reopened, "打开文件"));
        var pathBox = TestUi.Find<TextBox>(reopened, box => box.PlaceholderText == "例如：/var/log/app.log");
        Assert.Equal(path, pathBox.Text);
        Assert.NotNull(secondView);
        TestUi.Key(reopened, Avalonia.Input.PhysicalKey.Escape);
        reopened.Close();
    }
}
