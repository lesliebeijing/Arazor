namespace Forge.Debugging;

public sealed class DebugBreakpoint
{
    public string FilePath { get; init; } = "";

    public int Line { get; init; }

    public bool Verified { get; set; }

    public string Message { get; set; } = "";

    public int Id { get; set; }

    public string LocationText => string.IsNullOrEmpty(FilePath)
        ? $"line {Line}"
        : $"{Path.GetFileName(FilePath)}:{Line}{(Verified ? "" : "  · 未绑定")}";
}

public sealed class DebugThread
{
    public int Id { get; init; }

    public string Name { get; init; } = "";

    public string Display => $"{Name}  #{Id}";
}

public sealed class DebugStackFrame
{
    public int Id { get; init; }

    public string Name { get; init; } = "";

    public string? FilePath { get; init; }

    public int Line { get; init; }

    public int Column { get; init; }

    public string Display => FilePath == null
        ? Name
        : $"{Path.GetFileName(FilePath)}:{Line}  {Name}";
}

public sealed class DebugVariable
{
    public string Name { get; init; } = "";

    public string Value { get; init; } = "";

    public string Type { get; init; } = "";

    public int VariablesReference { get; init; }

    public string? EvaluateName { get; init; }

    public string Display => $"{Name} = {Value}";
}

public sealed class DebugStoppedInfo
{
    public string Reason { get; init; } = "";

    public int ThreadId { get; init; }

    public string? Description { get; init; }
}

public sealed class DebugOutputEvent
{
    public string Category { get; init; } = "";

    public string Text { get; init; } = "";
}

public sealed class DebugEvaluation
{
    public string Result { get; init; } = "";

    public string Type { get; init; } = "";

    public int VariablesReference { get; init; }
}

public sealed class DebugLaunchOptions
{
    public string Program { get; init; } = "";

    public string Cwd { get; init; } = "";

    public IReadOnlyList<string> Args { get; init; } = Array.Empty<string>();

    public IReadOnlyDictionary<string, string> Env { get; init; } = new Dictionary<string, string>();

    public bool StopAtEntry { get; init; }

    public IReadOnlyDictionary<string, IReadOnlyList<int>> Breakpoints { get; init; } =
        new Dictionary<string, IReadOnlyList<int>>();
}
