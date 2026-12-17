using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Forge.Services;
using Xunit;

namespace Forge.Tests;

public sealed class ForgeM3Tests
{
    [AvaloniaFact]
    public async Task Forge_settings_pick_a_relative_startup_project_and_project_picker_can_change_it()
    {
        using var workspace = new TemporaryDirectory("ForgeM3Settings");
        File.WriteAllText(Path.Combine(workspace.Path, "one.csproj"), "<Project />");
        File.WriteAllText(Path.Combine(workspace.Path, "two.csproj"), "<Project />");
        File.WriteAllText(Path.Combine(workspace.Path, "forge.json"), """
            {
              "startupProject": "two.csproj",
              "debug": { "args": ["--run-arg"], "env": { "FOO": "bar" }, "stopAtEntry": true }
            }
            """);

        using var ui = await ForgeLspUi.OpenAsync(workspace.Path, enableLanguageServer: false);
        Assert.Equal(Path.Combine(workspace.Path, "two.csproj"), ui.View.StartupProjectPath);
        Assert.Equal("two.csproj", ui.View.StartupProjectName);
        Assert.Equal(new[] { "--run-arg" }, ui.View.Settings.Debug.Args);
        Assert.Equal("bar", ui.View.Settings.Debug.Env["FOO"]);
        Assert.True(ui.View.Settings.Debug.StopAtEntry);

        await ui.View.ChooseStartupProjectAsync();
        TestUi.Settle(ui.Window);
        Assert.True(ui.View.PaletteVisible);
        ui.View.PaletteBox!.Text = "one.csproj";
        TestUi.Settle(ui.Window);
        ui.View.PaletteList!.SelectedIndex = 0;
        TestUi.Key(ui.Window, PhysicalKey.Enter);
        TestUi.WaitUntil(() => ui.View.StartupProjectPath.EndsWith("one.csproj", StringComparison.Ordinal), 5000);
        Assert.Equal("one.csproj", ui.View.StartupProjectName);
    }

    [AvaloniaFact]
    public async Task Build_and_run_project_streams_output_and_uses_the_target_path()
    {
        var fixture = Path.Combine(LspProbeClient.RepoRoot(), "samples", "Forge", "Probes", "Fixtures", "Forge.DebugFixture");
        using var ui = await ForgeLspUi.OpenAsync(fixture, enableLanguageServer: false);
        var view = ui.View;
        Assert.Equal(Path.Combine(fixture, "Forge.DebugFixture.csproj"), view.StartupProjectPath);

        Assert.True(await view.BuildCurrentProjectAsync(), view.StatusMessage);
        TestUi.WaitUntil(() => view.OutputLines.Any(line => line.Contains("构建成功", StringComparison.Ordinal)), 5000);
        Assert.NotNull(view.BuildTargetPath);
        Assert.True(File.Exists(view.BuildTargetPath));
        Assert.Equal("output", view.BottomMode);
        Assert.True(view.ProblemsVisible);
        Assert.Equal("Build", view.OutputChannel);
        Assert.Contains(view.OutputLines, line => line.Contains("构建成功", StringComparison.Ordinal));

        await view.RunCurrentProjectAsync();
        TestUi.WaitUntil(() => view.OutputLines.Any(line => line.Contains("result=10", StringComparison.Ordinal)), 5000);
        Assert.Contains(view.OutputLines, line => line.Contains("forge-debug-fixture: result=10 after=11", StringComparison.Ordinal));
        Assert.Equal("Run", view.OutputChannel);
        Assert.False(view.RunInProgress);
        Assert.False(view.BuildInProgress);
    }

    [AvaloniaFact]
    public async Task Workspace_search_runs_from_the_palette_and_opens_the_match()
    {
        using var ui = ForgeUi.Open();
        var needleFile = Path.Combine(ui.WorkspacePath, "needle.txt");
        await File.WriteAllTextAsync(needleFile, "first line\nFind The Needle here\n");
        await ui.View.OpenWorkspaceAsync(ui.WorkspacePath);
        TestUi.Settle(ui.Window);

        ui.View.OpenWorkspaceSearch();
        TestUi.Settle(ui.Window);
        Assert.True(ui.View.PaletteVisible);
        Assert.True(ui.View.SearchOptionsVisible);
        ui.View.PaletteBox!.Text = "needle";
        TestUi.Settle(ui.Window);
        TestUi.WaitUntil(() => ui.View.PaletteItems.Any(item => item.Detail.Contains("needle.txt:2", StringComparison.Ordinal)), 8000);
        Assert.Contains("结果", ui.View.PaletteTitle, StringComparison.Ordinal);

        ui.View.PaletteList!.SelectedIndex = 0;
        TestUi.Key(ui.Window, PhysicalKey.Enter);
        TestUi.WaitUntil(() => ui.View.ActiveTab?.FilePath == needleFile);
        Assert.False(ui.View.PaletteVisible);
        Assert.True(ui.Editor.CaretOffset >= "first line\nFind The ".Length);
    }

    [Fact]
    public async Task Workspace_search_service_supports_case_whole_word_and_regex()
    {
        using var directory = new TemporaryDirectory("ForgeM3Search");
        var file = Path.Combine(directory.Path, "words.txt");
        await File.WriteAllTextAsync(file, "needle\nNeedle\nneed\nneedle\n");
        var files = new[] { file };

        var sensitive = await WorkspaceSearchService.SearchAsync(directory.Path, files, "needle", true, false, false, default);
        Assert.Equal(2, sensitive.Count);
        var insensitive = await WorkspaceSearchService.SearchAsync(directory.Path, files, "needle", false, false, false, default);
        Assert.Equal(3, insensitive.Count);
        var whole = await WorkspaceSearchService.SearchAsync(directory.Path, files, "need", true, true, false, default);
        Assert.Single(whole);
        Assert.All(whole, match => Assert.Equal("need", match.LineText));
        var regex = await WorkspaceSearchService.SearchAsync(directory.Path, files, "n(eed)le", true, false, true, default);
        Assert.Equal(2, regex.Count);
    }

    [AvaloniaFact]
    public async Task Build_cancellation_stops_the_build_process()
    {
        using var workspace = new TemporaryDirectory("ForgeM3BuildCancel");
        await File.WriteAllTextAsync(Path.Combine(workspace.Path, "Slow.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
              <Target Name="SlowBeforeBuild" BeforeTargets="Build">
                <Exec Command="sleep 5" />
              </Target>
            </Project>
            """);
        await File.WriteAllTextAsync(Path.Combine(workspace.Path, "Program.cs"), "Console.WriteLine(\"slow\");\n");
        using var ui = await ForgeLspUi.OpenAsync(workspace.Path, enableLanguageServer: false);
        var task = ui.View.BuildCurrentProjectAsync();
        TestUi.WaitUntil(() => ui.View.BuildInProgress, 5000);
        await ui.View.Commands.ExecuteAsync("build.cancel");
        Assert.False(await task.WaitAsync(TimeSpan.FromSeconds(20)), ui.View.StatusMessage);
        Assert.Contains("取消", ui.View.StatusMessage, StringComparison.Ordinal);
        Assert.False(ui.View.BuildInProgress);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory(string prefix)
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), prefix + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch (IOException) { }
        }
    }
}
