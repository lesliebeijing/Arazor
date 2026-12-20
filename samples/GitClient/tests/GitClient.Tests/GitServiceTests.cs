using Xunit;

namespace GitClient.Tests;

public sealed class GitServiceTests
{
    [Fact]
    public async Task Status_branches_log_and_diffs_read_a_real_repository()
    {
        using var repo = await GitTestRepository.CreateAsync();
        repo.Write("readme.md", "hello from GitClient\n");
        repo.Write("notes.txt", "new file in the working tree\n");
        repo.Write("staged.txt", "this file is staged\n");
        await repo.RunAsync("add", "staged.txt");

        var rows = GitService.ToRows(await GitService.GetStatusAsync(repo.Root));
        Assert.Contains(rows, row => row.Path == "readme.md" && !row.IsStaged && row.Kind == "修改");
        Assert.Contains(rows, row => row.Path == "notes.txt" && !row.IsStaged && row.Kind == "未跟踪");
        Assert.Contains(rows, row => row.Path == "staged.txt" && row.IsStaged && row.Kind == "新增");
        Assert.DoesNotContain(rows, row => row.Path == "readme.md" && row.IsStaged);

        var branches = await GitService.GetBranchesAsync(repo.Root);
        Assert.Contains(branches, branch => branch.Name == "main" && branch.IsCurrent);
        Assert.Equal("main", await GitService.GetCurrentBranchAsync(repo.Root));
        var commits = await GitService.GetCommitsAsync(repo.Root);
        Assert.Equal("Initial commit", Assert.Single(commits).Subject);

        var workingDiff = await GitService.GetDiffAsync(repo.Root, "readme.md", staged: false);
        Assert.Contains("-hello", workingDiff, StringComparison.Ordinal);
        Assert.Contains("+hello from GitClient", workingDiff, StringComparison.Ordinal);
        var untrackedDiff = await GitService.GetDiffAsync(repo.Root, "notes.txt", staged: false);
        Assert.Contains("+++ b/notes.txt", untrackedDiff, StringComparison.Ordinal);
        Assert.Contains("+new file in the working tree", untrackedDiff, StringComparison.Ordinal);
        var stagedDiff = await GitService.GetDiffAsync(repo.Root, "staged.txt", staged: true);
        Assert.Contains("+this file is staged", stagedDiff, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Staging_unstaging_and_committing_change_the_repository()
    {
        using var repo = await GitTestRepository.CreateAsync();
        repo.Write("readme.md", "hello again\n");
        repo.Write("notes.txt", "untracked\n");

        await GitService.StageAsync(repo.Root, "readme.md");
        var staged = GitService.ToRows(await GitService.GetStatusAsync(repo.Root));
        Assert.Contains(staged, row => row.Path == "readme.md" && row.IsStaged);
        Assert.Contains(staged, row => row.Path == "notes.txt" && !row.IsStaged);

        await GitService.UnstageAsync(repo.Root, "readme.md");
        var unstaged = GitService.ToRows(await GitService.GetStatusAsync(repo.Root));
        Assert.Contains(unstaged, row => row.Path == "readme.md" && !row.IsStaged);

        await GitService.StageAllAsync(repo.Root);
        await GitService.CommitAsync(repo.Root, "Second commit");
        var commits = await GitService.GetCommitsAsync(repo.Root);
        Assert.Equal("Second commit", commits[0].Subject);
        Assert.Empty(GitService.ToRows(await GitService.GetStatusAsync(repo.Root)));
        Assert.DoesNotContain("Initial commit", commits[0].Subject, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Branches_can_be_listed_and_checked_out()
    {
        using var repo = await GitTestRepository.CreateAsync();
        await repo.RunAsync("switch", "-c", "feature");
        await repo.WriteAndCommitAsync("feature.txt", "feature\n", "Feature commit");
        await repo.RunAsync("switch", "main");

        var branches = await GitService.GetBranchesAsync(repo.Root);
        Assert.Equal(2, branches.Count);
        Assert.Contains(branches, branch => branch.Name == "main" && branch.IsCurrent);
        Assert.Contains(branches, branch => branch.Name == "feature" && !branch.IsCurrent);

        await GitService.SwitchBranchAsync(repo.Root, "feature");
        Assert.Equal("feature", await GitService.GetCurrentBranchAsync(repo.Root));
        Assert.Contains("Feature commit", (await GitService.GetCommitsAsync(repo.Root))[0].Subject, StringComparison.Ordinal);
        Assert.True(File.Exists(repo.PathOf("feature.txt")));
    }

    [Fact]
    public void Porcelain_status_parser_handles_renames_and_quoted_paths()
    {
        var parsed = GitService.ParseStatus("R  new name.txt\0old name.txt\0 M plain.cs\0?? new.txt\0");
        Assert.Equal(3, parsed.Count);
        Assert.Equal("new name.txt", parsed[0].Path);
        Assert.Equal("old name.txt", parsed[0].OriginalPath);
        Assert.Equal('R', parsed[0].IndexCode);
        Assert.Equal(' ', parsed[1].IndexCode);
        Assert.Equal('M', parsed[1].WorktreeCode);
        Assert.Equal("plain.cs", parsed[1].Path);
        Assert.Equal('?', parsed[2].IndexCode);
    }
}

internal static class GitTestRepositoryExtensions
{
    public static async Task WriteAndCommitAsync(this GitTestRepository repo, string relative, string text, string message)
    {
        repo.Write(relative, text);
        await repo.RunAsync("add", relative);
        await repo.RunAsync("commit", "-m", message);
    }
}
