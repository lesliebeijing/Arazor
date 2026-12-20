using Avalonia.Headless.XUnit;
using Xunit;

namespace GitClient.Tests;

public sealed class GitClientUiTests
{
    [AvaloniaFact]
    public async Task Opening_a_repository_shows_changes_and_selecting_a_change_loads_its_diff()
    {
        using var repo = await GitTestRepository.CreateAsync();
        repo.Write("readme.md", "hello changed\n");
        repo.Write("notes.txt", "untracked\n");
        var (window, view) = TestUi.Open();
        try
        {
            await view.OpenRepositoryAsync(repo.Root);
            TestUi.Settle(window);

            Assert.True(view.HasRepository);
            var resolved = await GitService.ResolveRepositoryAsync(repo.Root);
            Assert.True(resolved.Succeeded);
            Assert.Equal(resolved.Output, view.RepositoryPath);
            Assert.Equal("main", view.CurrentBranch);
            Assert.Contains(view.Branches, branch => branch.Name == "main" && branch.IsCurrent);
            Assert.Equal("Initial commit", Assert.Single(view.Commits).Subject);
            Assert.Equal(2, view.Changes.Count);
            var readme = view.Changes.Single(change => change.Path == "readme.md" && !change.IsStaged);

            await view.SelectChangeAsync(readme);
            TestUi.Settle(window);
            Assert.Equal(readme, view.SelectedChange);
            Assert.Contains("-hello", view.DiffText, StringComparison.Ordinal);
            Assert.Contains("+hello changed", view.DiffText, StringComparison.Ordinal);
            Assert.Contains("readme.md", view.DiffTitle, StringComparison.Ordinal);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Staging_committing_and_selecting_the_new_commit_update_the_ui()
    {
        using var repo = await GitTestRepository.CreateAsync();
        repo.Write("readme.md", "hello again\n");
        repo.Write("notes.txt", "untracked\n");
        var (window, view) = TestUi.Open();
        try
        {
            await view.OpenRepositoryAsync(repo.Root);
            TestUi.Settle(window);
            var readme = view.Changes.Single(change => change.Path == "readme.md" && !change.IsStaged);
            await view.ToggleStageAsync(readme);
            TestUi.Settle(window);

            Assert.Equal(1, view.StagedCount);
            Assert.Contains(view.Changes, change => change.Path == "readme.md" && change.IsStaged);
            Assert.Contains(view.Changes, change => change.Path == "notes.txt" && !change.IsStaged);
            Assert.False(view.CanCommit);

            view.CommitMessage = "UI commit";
            Assert.True(view.CanCommit);
            await view.CommitAsync();
            TestUi.Settle(window);

            Assert.Equal("", view.CommitMessage);
            Assert.Equal(0, view.StagedCount);
            Assert.Equal("UI commit", view.Commits[0].Subject);
            Assert.DoesNotContain(view.Changes, change => change.Path == "readme.md");

            await view.SelectCommitAsync(view.Commits[0]);
            TestUi.Settle(window);
            Assert.Contains("UI commit", view.DiffText, StringComparison.Ordinal);
            Assert.Contains(view.Commits[0].ShortHash, view.DiffTitle, StringComparison.Ordinal);
        }
        finally
        {
            window.Close();
        }
    }
}
