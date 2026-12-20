using System.Diagnostics;
using System.Text;

namespace GitClient;

/// <summary>
/// A deliberately small wrapper over the installed git CLI. A real client can swap this layer for libgit2;
/// the UI only sees plain records and the operations below.
/// </summary>
public static class GitService
{
    public static async Task<GitCommandResult> ResolveRepositoryAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return new GitCommandResult(-1, "", "仓库路径为空。");
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
            if (File.Exists(fullPath)) fullPath = Path.GetDirectoryName(fullPath)!;
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException)
        {
            return new GitCommandResult(-1, "", "路径无效：" + ex.Message);
        }
        if (!Directory.Exists(fullPath)) return new GitCommandResult(-1, "", "目录不存在：" + path);

        var result = await RunAsync(fullPath, ["rev-parse", "--show-toplevel"]);
        return result.Succeeded
            ? new GitCommandResult(0, Path.GetFullPath(result.Output.Trim()), "")
            : result;
    }

    public static async Task<GitCommandResult> RunAsync(
        string repository, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
    {
        try
        {
            var start = new ProcessStartInfo("git")
            {
                WorkingDirectory = repository,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                CreateNoWindow = true,
            };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            start.Environment["GIT_TERMINAL_PROMPT"] = "0";
            start.Environment["GIT_PAGER"] = "cat";
            start.Environment["PAGER"] = "cat";
            start.Environment["GIT_EDITOR"] = "true";

            using var process = Process.Start(start);
            if (process == null) return new GitCommandResult(-1, "", "无法启动 git。");
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            try
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                throw;
            }
            return new GitCommandResult(process.ExitCode,
                await output.ConfigureAwait(false), await error.ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return new GitCommandResult(-1, "", "无法运行 git：" + ex.Message);
        }
    }

    public static async Task<string> GetCurrentBranchAsync(string repository, CancellationToken cancellationToken = default)
    {
        var symbolic = await RunAsync(repository, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken).ConfigureAwait(false);
        if (symbolic.Succeeded) return symbolic.Output.Trim();
        var detached = await RunAsync(repository, ["rev-parse", "--short", "HEAD"], cancellationToken).ConfigureAwait(false);
        return detached.Succeeded ? "detached@" + detached.Output.Trim() : "";
    }

    public static async Task<IReadOnlyList<GitFileStatus>> GetStatusAsync(string repository, CancellationToken cancellationToken = default)
    {
        var output = await RequiredAsync(repository, ["status", "--porcelain=v1", "-z", "--untracked-files=all"], cancellationToken).ConfigureAwait(false);
        return ParseStatus(output);
    }

    public static IReadOnlyList<GitFileStatus> ParseStatus(string output)
    {
        var tokens = output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var result = new List<GitFileStatus>();
        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if (token.Length < 4) continue;
            var x = token[0];
            var y = token[1];
            var path = token.Substring(3);
            string? original = null;
            if ((x is 'R' or 'C' || y is 'R' or 'C') && i + 1 < tokens.Length) original = tokens[++i];
            result.Add(new GitFileStatus(path, x, y, original));
        }
        return result;
    }

    public static IReadOnlyList<GitChangeRow> ToRows(IReadOnlyList<GitFileStatus> status)
    {
        var rows = new List<GitChangeRow>();
        foreach (var file in status.OrderBy(item => item.Path, StringComparer.OrdinalIgnoreCase))
        {
            if (file.IndexCode != ' ' && file.IndexCode != '?') rows.Add(new GitChangeRow(file, true));
            if (file.WorktreeCode != ' ' || file.IndexCode == '?') rows.Add(new GitChangeRow(file, false));
        }
        return rows.OrderBy(row => row.IsStaged ? 0 : 1).ThenBy(row => row.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static async Task<IReadOnlyList<GitBranch>> GetBranchesAsync(string repository, CancellationToken cancellationToken = default)
    {
        var output = await RequiredAsync(repository,
            ["branch", "--format=%(HEAD)%09%(refname:short)%09%(upstream:short)"], cancellationToken).ConfigureAwait(false);
        var branches = new List<GitBranch>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.TrimEnd('\r').Split('\t');
            if (parts.Length < 2) continue;
            branches.Add(new GitBranch(parts[1], parts[0] == "*", parts.Length > 2 ? parts[2] : ""));
        }
        return branches;
    }

    public static async Task<IReadOnlyList<GitCommit>> GetCommitsAsync(string repository, CancellationToken cancellationToken = default)
    {
        var log = await RunAsync(repository,
            ["log", "-n", "100", "--date=short", "--format=%H%x1f%h%x1f%an%x1f%ad%x1f%s%x1f%D"], cancellationToken).ConfigureAwait(false);
        if (!log.Succeeded) return Array.Empty<GitCommit>();
        var commits = new List<GitCommit>();
        foreach (var line in log.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.TrimEnd('\r').Split('\u001f');
            if (parts.Length < 5) continue;
            commits.Add(new GitCommit(parts[0], parts[1], parts[2], parts[3], parts[4], parts.Length > 5 ? parts[5] : ""));
        }
        return commits;
    }

    public static async Task<string> GetDiffAsync(string repository, string path, bool staged, CancellationToken cancellationToken = default)
    {
        var arguments = new List<string> { "diff", "--no-color", "--no-ext-diff", "--unified=3" };
        if (staged) arguments.Add("--cached");
        arguments.Add("--");
        arguments.Add(path);
        var diff = await RequiredAsync(repository, arguments, cancellationToken).ConfigureAwait(false);
        if (diff.Length == 0 && !staged) diff = UntrackedDiff(repository, path);
        return Limit(diff);
    }

    public static async Task<string> GetCommitDetailAsync(string repository, string hash, CancellationToken cancellationToken = default)
    {
        var output = await RequiredAsync(repository,
            ["show", "--stat", "--patch", "--no-color", "--no-ext-diff", "--format=fuller", "--unified=3", hash], cancellationToken).ConfigureAwait(false);
        return Limit(output);
    }

    public static Task StageAsync(string repository, string path, CancellationToken cancellationToken = default)
        => RequiredAsync(repository, ["add", "--", path], cancellationToken);

    public static Task UnstageAsync(string repository, string path, CancellationToken cancellationToken = default)
        => RequiredAsync(repository, ["restore", "--staged", "--", path], cancellationToken);

    public static Task StageAllAsync(string repository, CancellationToken cancellationToken = default)
        => RequiredAsync(repository, ["add", "-A"], cancellationToken);

    public static Task CommitAsync(string repository, string message, CancellationToken cancellationToken = default)
        => RequiredAsync(repository, ["commit", "-m", message], cancellationToken);

    public static Task SwitchBranchAsync(string repository, string branch, CancellationToken cancellationToken = default)
        => RequiredAsync(repository, ["switch", "--", branch], cancellationToken);

    public static Task PullAsync(string repository, CancellationToken cancellationToken = default)
        => RequiredAsync(repository, ["pull", "--ff-only"], cancellationToken);

    public static Task PushAsync(string repository, CancellationToken cancellationToken = default)
        => RequiredAsync(repository, ["push"], cancellationToken);

    private static string UntrackedDiff(string repository, string path)
    {
        var fullPath = Path.Combine(repository, path);
        if (!File.Exists(fullPath)) return "";
        try
        {
            if (new FileInfo(fullPath).Length > 1_000_000) return "（未跟踪文件过大，暂不预览）";
            var bytes = File.ReadAllBytes(fullPath);
            if (bytes.AsSpan().IndexOf((byte)0) >= 0) return "（二进制文件，暂不预览）";
            var text = Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            var lines = text.Split('\n');
            if (lines.Length > 0 && lines[^1].Length == 0) lines = lines[..^1];
            var builder = new StringBuilder();
            builder.Append("--- /dev/null\n+++ b/").Append(path).Append('\n');
            builder.Append("@@ -0,0 +1,").Append(lines.Length).Append(" @@\n");
            foreach (var line in lines) builder.Append('+').Append(line).Append('\n');
            return builder.ToString();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "（无法读取文件：" + ex.Message + "）";
        }
    }

    private static string Limit(string text)
        => text.Length <= 160_000 ? text : text[..160_000] + "\n…（差异过长，已截断）\n";

    private static async Task<string> RequiredAsync(string repository, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var result = await RunAsync(repository, arguments, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded) throw new GitException(string.IsNullOrWhiteSpace(result.Message) ? "git 命令失败。" : result.Message);
        return result.Output;
    }
}
