using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Arazor.LanguageServer.Projects;
using Xunit;

namespace Arazor.Tests;

/// <summary>The loader that asks MSBuild, on the repository's own demo project (it needs dotnet, as a user would have it).</summary>
public sealed class ProjectLoaderTests
{
    /// <summary>The folder of the solution: up from where the tests run until it is found.</summary>
    private static string Repo()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Arazor.slnx"))) return directory.FullName;
        }
        throw new FileNotFoundException("Arazor.slnx", AppContext.BaseDirectory);
    }

    private static string DemoProject => Path.Combine(Repo(), "demo", "Arazor.Demo", "Arazor.Demo.csproj");

    [Fact]
    public async Task A_project_is_loaded_as_its_build_sees_it()
    {
        var loaded = await new MsBuildProjectLoader().LoadAsync(DemoProject, TestContext.Current.CancellationToken);

        Assert.Null(loaded.Error);
        var project = loaded.Project!;
        Assert.Equal(DemoProject, project.Path);
        // Packages, and the runtime through its own project (built before the tests ran).
        Assert.Contains(project.References, path => Path.GetFileName(path) == "Avalonia.Controls.dll");
        Assert.Contains(project.References, path => Path.GetFileName(path) == "Arazor.Runtime.dll");
        // What the SDK generates is part of the compilation, implicit usings included.
        Assert.Contains(project.Sources, path => Path.GetFileName(path).EndsWith(".GlobalUsings.g.cs", StringComparison.Ordinal));
        Assert.Contains(project.Sources, path => Path.GetFileName(path) == "Program.cs");
        Assert.Equal(13, project.MarkupFiles.Count); // eleven components, the style sheet and the store
        Assert.Contains(project.MarkupFiles, path => Path.GetFileName(path) == "VirtualList.arazor");
        Assert.Contains(project.MarkupFiles, path => Path.GetFileName(path) == "AppStyles.arazor");
        Assert.Equal("Arazor.Demo", project.Options.RootNamespace);
        Assert.Contains("NET10_0", project.Options.Defines);
        // The generators that run in the build, Arazor's among them; what the SDK tells them is an .editorconfig in obj.
        Assert.Contains(project.Analyzers, path => Path.GetFileName(path) == "Arazor.Generator.dll");
        Assert.Contains(project.Analyzers, path => Path.GetFileName(path) == "Avalonia.Generators.dll");
        Assert.Contains(project.EditorConfigFiles, path => Path.GetFileName(path).EndsWith("MSBuildEditorConfig.editorconfig", StringComparison.Ordinal));
        Assert.Contains(project.AdditionalFiles, path => Path.GetFileName(path) == "VirtualList.arazor");
        // And what the build has the compiler do with warnings (as the SDK lists them, twice over).
        Assert.Equal(["1701", "1702", "1701", "1702", "8002"], project.Options.NoWarn);
        Assert.Equal(["NU1605", "SYSLIB0011"], project.Options.WarningsAsErrors);
        Assert.Equal(10, project.Options.WarningLevel);
    }

    [Fact]
    public async Task Nothing_is_wrong_with_the_arazor_files_of_the_demo_project()
    {
        var loaded = await new MsBuildProjectLoader().LoadAsync(DemoProject, TestContext.Current.CancellationToken);
        var snapshot = new SnapshotBuilder().Build(loaded.Project!, new Dictionary<string, string>(), TestContext.Current.CancellationToken, everything: true);

        Assert.True(snapshot.ArazorReferenced);
        Assert.Equal(13, snapshot.Files.Count);
        Assert.All(snapshot.Compilation.Outputs, output => Assert.Empty(output.Diagnostics));
        // The C# compiler was asked about every one of them, with the project's own generators run as the build runs
        // them: it had nothing to say either.
        Assert.Null(snapshot.CSharp.NotAsked);
        Assert.Equal(13, snapshot.CSharp.Diagnostics.Count);
        Assert.All(snapshot.Compilation.Outputs, output => Assert.Empty(snapshot.CSharpOf(output.File.Path)));
    }

    [Fact]
    public void The_nearest_project_above_a_file_is_its_project()
    {
        var loader = new MsBuildProjectLoader();

        Assert.Equal(DemoProject, loader.FindProject(Path.Combine(Repo(), "demo", "Arazor.Demo", "Components", "VirtualList.arazor")));
        Assert.Null(loader.FindProject(Path.Combine(Path.GetTempPath(), "arazor-tests-" + Guid.NewGuid().ToString("N"), "Loose.arazor")));
    }

    [Fact]
    public async Task A_project_that_does_not_load_says_what_the_build_said()
    {
        var directory = Path.Combine(Path.GetTempPath(), "arazor-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var project = Path.Combine(directory, "Broken.csproj");
            await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <Nope>\n", TestContext.Current.CancellationToken);

            var loaded = await new MsBuildProjectLoader().LoadAsync(project, TestContext.Current.CancellationToken);

            Assert.Null(loaded.Project);
            Assert.NotNull(loaded.Error);
            Assert.Contains("MSB4025", loaded.Error, StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                Directory.Delete(directory, true);
            }
            catch (IOException)
            {
                // A folder left behind in the temp directory costs nothing.
            }
        }
    }

    [Fact]
    public async Task A_dotnet_that_is_not_there_is_an_error_and_not_a_crash()
    {
        var loader = new MsBuildProjectLoader(Path.Combine(Path.GetTempPath(), "arazor-tests", "no-such-dotnet"));

        var loaded = await loader.LoadAsync(DemoProject, TestContext.Current.CancellationToken);

        Assert.Null(loaded.Project);
        Assert.Contains("arazor.dotnetPath", loaded.Error, StringComparison.Ordinal);
    }
}
