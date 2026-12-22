namespace Arazor.LanguageClient;

/// <summary>A place in a document as the protocol counts it: a line from 0, and a character in it from 0, in UTF-16 units as an editor counts them.</summary>
public readonly record struct LspPosition(int Line, int Character);

/// <summary>From where to where in a document, the end not in it.</summary>
public readonly record struct LspRange(LspPosition Start, LspPosition End);

/// <summary>What goes in place of a part of a document.</summary>
public sealed record LspTextEdit(LspRange Range, string NewText);

/// <summary>
/// What is wrong with a document, as the server publishes it. <paramref name="Severity"/> is 1 for an error, 2 for a warning,
/// 3 for information, 4 for a hint; <paramref name="Code"/> is the diagnostic's id ("ARZ0006", "CS0103").
/// </summary>
public sealed record LspDiagnostic(string FilePath, LspRange Range, int Severity, string Message, string? Code, string? Source);

/// <summary>Where something is: the document, as its address and — for a file — its path, and where in it.</summary>
public sealed record LspLocation(string Uri, string? FilePath, LspRange Range);

/// <summary>What the cursor is on: the text of it (markdown), and the range it is said of.</summary>
public sealed record LspHover(string Text, LspRange? Range);

/// <summary>
/// One way to call what is called, with its parameters named as in <see cref="Label"/>, and what the documentation says of it
/// and of each parameter.
/// </summary>
public sealed record LspSignature(string Label, string Documentation, IReadOnlyList<LspParameter> Parameters);

/// <summary>A parameter of a signature: how it is named in the label, and what the documentation says of it.</summary>
public sealed record LspParameter(string Label, string Documentation);

/// <summary>The ways of calling what the cursor is in the arguments of, and which of them and which parameter the cursor is in.</summary>
public sealed record LspSignatureHelp(IReadOnlyList<LspSignature> Signatures, int ActiveSignature, int ActiveParameter);

/// <summary>
/// One thing in the outline of a document: what it is named, a line about it, what it is (<see cref="Kind"/>: the protocol's
/// numbers, 5 a class, 6 a method, 7 a property, 8 a field, …), where it is, where its name is, and what is in it.
/// </summary>
public sealed record LspSymbol(string Name, string Detail, int Kind, LspRange Range, LspRange SelectionRange, IReadOnlyList<LspSymbol> Children);

/// <summary>What the editor may offer where the cursor is: one item of the completion.</summary>
public sealed record LspCompletionItem
{
    public required string Label { get; init; }

    /// <summary>A line about it, shown next to it.</summary>
    public string Detail { get; init; } = "";

    /// <summary>What it is about (markdown), shown beside the list.</summary>
    public string Documentation { get; init; } = "";

    /// <summary>What is written when it is chosen; a <see cref="LspTextEdit"/> where the server says where it goes.</summary>
    public string? InsertText { get; init; }

    /// <summary>1 for plain text, 2 for a snippet.</summary>
    public int InsertTextFormat { get; init; } = 1;

    public LspRange? TextEditRange { get; init; }

    public string? TextEditNewText { get; init; }

    public string FilterText { get; init; } = "";

    public string? SortText { get; init; }

    /// <summary>
    /// What else choosing the item writes in the document, never where the item's own text goes: the using line a type that
    /// is not in scope is imported with.
    /// </summary>
    public IReadOnlyList<LspTextEdit> AdditionalTextEdits { get; init; } = Array.Empty<LspTextEdit>();

    /// <summary>
    /// The name of what the server asks to run once the text is in: "arazor.suggestValue", to ask for completion again at
    /// once — what was written is an attribute with its value, and the value is picked from a list.
    /// </summary>
    public string? Command { get; init; }
}

/// <summary>Where a name is written in the document, for the editor to mark while the cursor is on it. <see cref="Kind"/> is 1 for text, 2 read, 3 written.</summary>
public sealed record LspDocumentHighlight(LspRange Range, int Kind);

/// <summary>What renaming a name comes to: the text changes, by file, and whether files are renamed with it.</summary>
public sealed class LspWorkspaceEdit
{
    public List<(string FilePath, LspRange Range, string NewText)> TextChanges { get; } = new();

    /// <summary>True when files are renamed or moved with it: the server's answer says which, in its documentChanges.</summary>
    public bool HasFileOperations { get; set; }

    /// <summary>The files renamed with it: from, to.</summary>
    public List<(string From, string To)> RenamedFiles { get; } = new();
}

/// <summary>What renaming the name where the cursor is would type over: the range, and what to show in the box.</summary>
public sealed record LspPrepareRename(LspRange Range, string Placeholder);
