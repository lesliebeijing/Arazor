namespace Forge.Lsp;

public readonly record struct LspPosition(int Line, int Character);

public readonly record struct LspRange(LspPosition Start, LspPosition End);

public sealed class LspDiagnostic
{
    public string FilePath { get; init; } = "";

    public LspRange Range { get; init; }

    public int Severity { get; init; }

    public string Message { get; init; } = "";

    public string? Code { get; init; }

    public string? Source { get; init; }

    public string SeverityLabel => Severity switch
    {
        1 => "错误",
        2 => "警告",
        3 => "信息",
        _ => "提示",
    };

    public string LocationLabel => $"{Path.GetFileName(FilePath)}:{Range.Start.Line + 1}";
}

public sealed class LspLocation
{
    public string Uri { get; init; } = "";

    public string? FilePath { get; init; }

    public LspRange Range { get; init; }
}

public sealed class LspHover
{
    public string Text { get; init; } = "";

    public LspRange? Range { get; init; }
}

public sealed class LspCompletionItem
{
    public string Label { get; init; } = "";

    public string Detail { get; init; } = "";

    public string Documentation { get; init; } = "";

    public string? InsertText { get; init; }

    public int InsertTextFormat { get; init; }

    public LspRange? TextEditRange { get; init; }

    public string? TextEditNewText { get; init; }

    public string FilterText { get; init; } = "";

    public string? SortText { get; init; }

    public string DisplayDetail => string.IsNullOrWhiteSpace(Detail) ? Documentation : Detail;
}

public sealed class LspDocumentHighlight
{
    public LspRange Range { get; init; }

    public int Kind { get; init; }
}

public sealed class LspTextChange
{
    public string FilePath { get; init; } = "";

    public LspRange Range { get; init; }

    public string NewText { get; init; } = "";
}

public sealed class LspWorkspaceEdit
{
    public List<LspTextChange> TextChanges { get; } = new();

    public bool HasFileOperations { get; set; }
}

public sealed class LspPrepareRename
{
    public LspRange Range { get; init; }

    public string Placeholder { get; init; } = "";
}
