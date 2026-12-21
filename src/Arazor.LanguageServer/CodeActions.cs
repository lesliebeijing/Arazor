using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Arazor.Generator;
using Arazor.LanguageServer.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server.Capabilities;
using Protocol = OmniSharp.Extensions.LanguageServer.Protocol;
using ProtocolRange = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;
using Document = OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Arazor.LanguageServer;

/// <summary>
/// What an editor offers next to what it says of a place (<see cref="Diagnostic"/>), and what choosing it comes to:
/// the text <see cref="Edits"/> puts in the document, in place of what is at each range.
/// </summary>
public sealed record CodeAction(string Title, string Kind, IReadOnlyList<(TextRange Range, string Text)> Edits, DocumentDiagnostic Diagnostic);

/// <summary>
/// The fixes of the diagnostics of a document that lie in a range: what the parser and the generator said with them
/// (<see cref="ArzFix"/>). Nothing is worked out here: an editor asks about what it shows, and is given what takes it away.
/// </summary>
internal static class CodeActions
{
    /// <summary>What the protocol calls a fix of what is underlined.</summary>
    public const string QuickFix = "quickfix";

    /// <summary>
    /// For each diagnostic in <paramref name="range"/> that has fixes, one action per fix, in the order of the file.
    /// A diagnostic said twice of the same place (once as the editor typed, once by the project's compiler) is one.
    /// </summary>
    public static IReadOnlyList<CodeAction> In(IEnumerable<ArzDiagnostic> diagnostics, DocumentText document, TextRange range)
    {
        var actions = new List<CodeAction>();
        var said = new HashSet<(string Id, int Offset)>();
        foreach (var diagnostic in diagnostics.OrderBy(diagnostic => diagnostic.Offset))
        {
            if (!diagnostic.HasFix) continue;
            var where = diagnostic.Length > 1 ? document.RangeOf(diagnostic.Offset, diagnostic.Length) : Ranges.Of(document, diagnostic.Offset);
            if (Before(where.End, range.Start) || Before(range.End, where.Start)) continue;
            if (!said.Add((diagnostic.Id, diagnostic.Offset))) continue;
            var shown = new DocumentDiagnostic(diagnostic.Id, diagnostic.Message, where, diagnostic.IsWarning ? MessageKind.Warning : MessageKind.Error);
            foreach (var fix in diagnostic.Fixes)
                actions.Add(new CodeAction(fix.Title, QuickFix, fix.Edits.Select(edit => (document.RangeOf(edit.Offset, edit.Length), edit.Text)).ToArray(), shown));
        }
        return actions;
    }

    private static bool Before(TextPosition a, TextPosition b) => a.Line < b.Line || (a.Line == b.Line && a.Character < b.Character);
}

/// <summary>
/// What an editor offers next to what is underlined in a range of a document. Nothing is worked out here: the actions
/// the session gives are said in the words of the protocol, each with the diagnostic it takes away, so that the editor
/// shows it under that one.
/// </summary>
public sealed class CodeActionHandler(ArazorSession session) : CodeActionHandlerBase
{
    public override async Task<Document.CommandOrCodeActionContainer?> Handle(CodeActionParams request, CancellationToken cancellation)
    {
        var path = request.TextDocument.Uri.GetFileSystemPath();
        var range = new TextRange(ArazorDocuments.Position(request.Range.Start), ArazorDocuments.Position(request.Range.End));
        var actions = await session.CodeActionsAsync(path, range, cancellation).ConfigureAwait(false);
        // Nothing to offer is said the way the protocol says it, with null.
        if (actions == null || actions.Count == 0) return null;
        var version = session.VersionOf(path);
        return new Document.CommandOrCodeActionContainer(actions.Select(action => new Document.CommandOrCodeAction(new Document.CodeAction
        {
            Title = action.Title,
            Kind = action.Kind,
            Diagnostics = new Container<Document.Diagnostic>(Said(action.Diagnostic)),
            Edit = new WorkspaceEdit
            {
                // A change to the document by the number the editor gave it, where it is open: an edit of what is no longer there is not made.
                DocumentChanges = new Container<WorkspaceEditDocumentChange>(new TextDocumentEdit
                {
                    TextDocument = new OptionalVersionedTextDocumentIdentifier { Uri = request.TextDocument.Uri, Version = version >= 0 ? version : null },
                    Edits = new TextEditContainer(action.Edits.Select(edit => new Document.TextEdit { Range = Place(edit.Range), NewText = edit.Text })),
                }),
            },
        })));
    }

    /// <summary>Asked about an action again, the editor gets the same one: an action came whole.</summary>
    public override Task<Document.CodeAction> Handle(Document.CodeAction request, CancellationToken cancellation) => Task.FromResult(request);

    /// <summary>The diagnostic an action takes away, as the protocol says one: the editor shows the action under it.</summary>
    internal static IEnumerable<Document.Diagnostic> Said(DocumentDiagnostic diagnostic) => new[]
    {
        new Document.Diagnostic
        {
            Range = Place(diagnostic.Range),
            Severity = diagnostic.Severity == MessageKind.Warning ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error,
            Code = diagnostic.Id,
            Source = "Arazor",
            Message = diagnostic.Message,
        },
    };

    private static ProtocolRange Place(TextRange range) => new(range.Start.Line, range.Start.Character, range.End.Line, range.End.Character);

    protected override CodeActionRegistrationOptions CreateRegistrationOptions(CodeActionCapability capability, ClientCapabilities clientCapabilities)
        => new()
        {
            DocumentSelector = ArazorDocuments.Selector,
            CodeActionKinds = new Container<CodeActionKind>(CodeActionKind.QuickFix),
            ResolveProvider = false,
        };
}
