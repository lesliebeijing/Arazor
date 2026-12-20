using Xunit;

namespace GitClient.Tests;

/// <summary>A real repository in a temporary directory; every assertion uses the installed git CLI and real files.</summary>
internal sealed class GitTestRepository : IDisposable
{
    private GitTestRepository(string root)
    {
        Root = root;
    }

    public string Root { get; }

    public static async Task<GitTestRepository> CreateAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "gitclient-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var repository = new GitTestRepository(root);
        await repository.RunAsync("init", "-b", "main");
        await repository.RunAsync("config", "user.name", "GitClient Tests");
        await repository.RunAsync("config", "user.email", "gitclient@example.test");
        repository.Write("readme.md", "hello\n");
        await repository.RunAsync("add", "readme.md");
        await repository.RunAsync("commit", "-m", "Initial commit");
        return repository;
    }

    public async Task<GitCommandResult> RunAsync(params string[] arguments)
    {
        var result = await GitService.RunAsync(Root, arguments);
        Assert.True(result.Succeeded, $"git {string.Join(' ', arguments)} failed: {result.Message}");
        return result;
    }

    public string PathOf(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    public void Write(string relative, string text)
    {
        var path = PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public string Read(string relative) => File.ReadAllText(PathOf(relative));

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
