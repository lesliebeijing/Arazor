namespace GitClient;

public sealed record GitCommandResult(int ExitCode, string Output, string Error)
{
    public bool Succeeded => ExitCode == 0;

    public string Message => string.IsNullOrWhiteSpace(Error) ? Output.Trim() : Error.Trim();
}

public sealed class GitException : Exception
{
    public GitException(string message) : base(message)
    {
    }
}

public sealed record GitFileStatus(string Path, char IndexCode, char WorktreeCode, string? OriginalPath = null);

public sealed record GitBranch(string Name, bool IsCurrent, string Upstream)
{
    public string Display => (IsCurrent ? "● " : "○ ") + Name;
}

public sealed record GitCommit(string Hash, string ShortHash, string Author, string Date, string Subject, string Refs)
{
    public string Summary => string.IsNullOrEmpty(Refs) ? Subject : Subject + "  ·  " + Refs;

    public string Metadata => Author + " · " + Date;
}

/// <summary>One row of the changes panel: the index side and the working-tree side are separate rows.</summary>
public sealed record GitChangeRow(GitFileStatus Status, bool IsStaged)
{
    public char Code => IsStaged ? Status.IndexCode : Status.WorktreeCode;

    public string Path => Status.Path;

    public string FileName => System.IO.Path.GetFileName(Path);

    public string Directory => System.IO.Path.GetDirectoryName(Path)?.Replace('\\', '/') ?? "";

    public string Kind => Code switch
    {
        'M' => "修改",
        'A' => "新增",
        'D' => "删除",
        'R' => "重命名",
        'C' => "复制",
        '?' => "未跟踪",
        'U' => "冲突",
        _ => "变更",
    };

    public string Badge => Kind + " · " + (IsStaged ? "已暂存" : "未暂存");

    public string ActionLabel => IsStaged ? "取消暂存" : "暂存";

    public string DisplayPath => string.IsNullOrEmpty(Directory) ? FileName : Directory + "/" + FileName;

    public string StateLine => (IsStaged ? "已暂存" : "未暂存") + (string.IsNullOrEmpty(Directory) ? "" : " · " + Directory);
}
