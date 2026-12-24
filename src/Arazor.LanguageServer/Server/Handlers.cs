using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Newtonsoft.Json.Linq;
using OmniSharp.Extensions.JsonRpc;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Server.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Workspace;
using Document = OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Protocol = OmniSharp.Extensions.LanguageServer.Protocol;
using ProtocolRange = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;
using Watcher = OmniSharp.Extensions.LanguageServer.Protocol.Models.FileSystemWatcher;

namespace Arazor.LanguageServer.Server;

/// <summary>The language id the editor extensions register, and what selects .arazor documents.</summary>
internal static class ArazorDocuments
{
    public const string Language = "arazor";
    public const string CSharpLanguage = "csharp";

    public static readonly TextDocumentSelector Selector = new(new Document.TextDocumentFilter { Language = Language, Scheme = "file" });
    public static readonly TextDocumentSelector AllSelector = new(
        new Document.TextDocumentFilter { Language = Language, Scheme = "file" },
        new Document.TextDocumentFilter { Language = CSharpLanguage, Scheme = "file" });

    public static TextPosition Position(Document.Position position) => new(position.Line, position.Character);
}

/// <summary>Keeps the session's documents in step with the editor's: nothing is done here but converting.</summary>
public sealed class DocumentSyncHandler(ArazorSession session) : TextDocumentSyncHandlerBase
{
    public override TextDocumentAttributes GetTextDocumentAttributes(Protocol.DocumentUri uri)
        => new(uri, "file", uri.GetFileSystemPath().EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
            ? ArazorDocuments.CSharpLanguage
            : ArazorDocuments.Language);

    public override Task<Unit> Handle(DidOpenTextDocumentParams request, CancellationToken cancellationToken)
    {
        var document = request.TextDocument;
        session.DidOpen(document.Uri.GetFileSystemPath(), document.Text, document.Version ?? -1);
        return Unit.Task;
    }

    public override Task<Unit> Handle(DidChangeTextDocumentParams request, CancellationToken cancellationToken)
    {
        var changes = request.ContentChanges.Select(change => new TextChange(
            change.Range == null ? null : new TextRange(ArazorDocuments.Position(change.Range.Start), ArazorDocuments.Position(change.Range.End)),
            change.Text)).ToList();
        session.DidChange(request.TextDocument.Uri.GetFileSystemPath(), request.TextDocument.Version ?? -1, changes);
        return Unit.Task;
    }

    // Saving changes what is on disk, which is what the session reads once the document is closed. Nothing to do now.
    public override Task<Unit> Handle(DidSaveTextDocumentParams request, CancellationToken cancellationToken) => Unit.Task;

    public override Task<Unit> Handle(DidCloseTextDocumentParams request, CancellationToken cancellationToken)
    {
        session.DidClose(request.TextDocument.Uri.GetFileSystemPath());
        return Unit.Task;
    }

    protected override TextDocumentSyncRegistrationOptions CreateRegistrationOptions(TextSynchronizationCapability capability, ClientCapabilities clientCapabilities)
        => new(TextDocumentSyncKind.Incremental) { DocumentSelector = ArazorDocuments.AllSelector, Save = new SaveOptions { IncludeText = false } };
}

public sealed class HoverHandler(ArazorSession session) : HoverHandlerBase
{
    public override async Task<Document.Hover?> Handle(HoverParams request, CancellationToken cancellationToken)
    {
        var hover = await session.HoverAsync(request.TextDocument.Uri.GetFileSystemPath(), ArazorDocuments.Position(request.Position), cancellationToken).ConfigureAwait(false);
        if (hover == null) return null;
        return new Document.Hover
        {
            Range = new ProtocolRange(hover.Range.Start.Line, hover.Range.Start.Character, hover.Range.End.Line, hover.Range.End.Character),
            Contents = new MarkedStringsOrMarkupContent(new MarkupContent { Kind = MarkupKind.Markdown, Value = hover.Markdown }),
        };
    }

    protected override HoverRegistrationOptions CreateRegistrationOptions(HoverCapability capability, ClientCapabilities clientCapabilities)
        => new() { DocumentSelector = ArazorDocuments.AllSelector };
}

/// <summary>
/// The signatures of the call the cursor is in the arguments of, for the editor to show under the line. Asked for
/// when "(" or "," is typed. Nothing is worked out here.
/// </summary>
public sealed class SignatureHelpHandler(ArazorSession session) : SignatureHelpHandlerBase
{
    public override async Task<Document.SignatureHelp?> Handle(SignatureHelpParams request, CancellationToken cancellationToken)
    {
        var help = await session.SignatureHelpAsync(request.TextDocument.Uri.GetFileSystemPath(), ArazorDocuments.Position(request.Position), cancellationToken).ConfigureAwait(false);
        if (help == null) return null;
        return new Document.SignatureHelp
        {
            Signatures = new Container<Document.SignatureInformation>(help.Signatures.Select(Said)),
            ActiveSignature = help.ActiveSignature,
            ActiveParameter = help.ActiveParameter,
        };
    }

    private static Document.SignatureInformation Said(SignatureItem signature)
        => new()
        {
            Label = signature.Label,
            Documentation = Markdown(signature.Documentation),
            Parameters = new Container<Document.ParameterInformation>(signature.Parameters.Select((parameter, index) => new Document.ParameterInformation
            {
                // Said as text, which every editor shows: offsets into the signature are the older way of saying it.
                Label = signature.Label.Substring(parameter.Start, parameter.End - parameter.Start),
                Documentation = Markdown(index < signature.ParameterDocumentation.Count ? signature.ParameterDocumentation[index] : null),
            })),
        };

    private static StringOrMarkupContent? Markdown(string? text)
        => text == null ? null : new StringOrMarkupContent(new MarkupContent { Kind = MarkupKind.Markdown, Value = text });

    protected override SignatureHelpRegistrationOptions CreateRegistrationOptions(SignatureHelpCapability capability, ClientCapabilities clientCapabilities)
        => new() { DocumentSelector = ArazorDocuments.AllSelector, TriggerCharacters = new[] { "(", "," } };
}

/// <summary>
/// The outline of a document, for the editor's outline and breadcrumbs. Most editors show symbols in a tree; one that
/// did not say it can takes the flat kind the protocol had before. Nothing is worked out here.
/// </summary>
public sealed class DocumentSymbolHandler(ArazorSession session) : DocumentSymbolHandlerBase
{
    private bool _hierarchical = true;

    public override async Task<SymbolInformationOrDocumentSymbolContainer?> Handle(DocumentSymbolParams request, CancellationToken cancellationToken)
    {
        var path = request.TextDocument.Uri.GetFileSystemPath();
        var items = await session.DocumentSymbolsAsync(path, cancellationToken).ConfigureAwait(false);
        if (items == null) return null;
        if (_hierarchical)
            return items.Select(item => new SymbolInformationOrDocumentSymbol(Symbol(item))).ToArray();
        var flat = new List<SymbolInformationOrDocumentSymbol>();
        foreach (var item in items) Flat(item, path, null, flat);
        return flat.ToArray();
    }

    private static Document.DocumentSymbol Symbol(DocumentSymbolItem item)
        => new()
        {
            Name = item.Name,
            Detail = item.Detail,
            Kind = (SymbolKind)(int)item.Kind,
            Range = Places.Protocol(item.Range),
            SelectionRange = Places.Protocol(item.SelectionRange),
            Children = item.Children.Count == 0 ? null : new Container<Document.DocumentSymbol>(item.Children.Select(Symbol)),
        };

    private static void Flat(DocumentSymbolItem item, string path, string? within, List<SymbolInformationOrDocumentSymbol> flat)
    {
        flat.Add(new Document.SymbolInformation { Name = item.Name, Kind = (SymbolKind)(int)item.Kind, Location = Places.At(path, item.Range), ContainerName = within });
        foreach (var child in item.Children) Flat(child, path, item.Name, flat);
    }

    protected override DocumentSymbolRegistrationOptions CreateRegistrationOptions(DocumentSymbolCapability capability, ClientCapabilities clientCapabilities)
    {
        // An editor that says nothing of it is taken to show symbols in a tree, as most do.
        _hierarchical = capability?.HierarchicalDocumentSymbolSupport ?? true;
        return new() { DocumentSelector = ArazorDocuments.AllSelector };
    }
}

/// <summary>
/// Where what the cursor is on is declared. Nothing is worked out here either: what the session gives is said where
/// the protocol says it is.
/// </summary>
public sealed class DefinitionHandler(ArazorSession session) : DefinitionHandlerBase
{
    public override async Task<LocationOrLocationLinks?> Handle(DefinitionParams request, CancellationToken cancellationToken)
    {
        var places = await session.DefinitionAsync(request.TextDocument.Uri.GetFileSystemPath(), ArazorDocuments.Position(request.Position), cancellationToken).ConfigureAwait(false);
        // Nothing to go to is said the way the protocol says it, with null: the editor then says so itself.
        if (places == null) return null;
        return new LocationOrLocationLinks(places.Select(place => new LocationOrLocationLink(Places.At(place.Path, place.Range))));
    }

    protected override DefinitionRegistrationOptions CreateRegistrationOptions(DefinitionCapability capability, ClientCapabilities clientCapabilities)
        => new() { DocumentSelector = ArazorDocuments.AllSelector };
}

/// <summary>
/// Where else the name at a position is written. Nothing is worked out here: the places the session gives are said
/// where the protocol says they are.
/// </summary>
public sealed class ReferencesHandler(ArazorSession session) : ReferencesHandlerBase
{
    public override async Task<LocationContainer?> Handle(ReferenceParams request, CancellationToken cancellationToken)
    {
        var places = await session.ReferencesAsync(request.TextDocument.Uri.GetFileSystemPath(), ArazorDocuments.Position(request.Position),
            request.Context?.IncludeDeclaration ?? true, cancellationToken).ConfigureAwait(false);
        // Nothing found is said the way the protocol says it, with null.
        if (places == null) return null;
        return LocationContainer.From(places.Select(place => Places.At(place.Path, place.Range)));
    }

    protected override ReferenceRegistrationOptions CreateRegistrationOptions(ReferenceCapability capability, ClientCapabilities clientCapabilities)
        => new() { DocumentSelector = ArazorDocuments.AllSelector };
}

/// <summary>
/// What is to be typed over where the cursor is, for the editor to open its box on it. Nothing there is null; a name
/// that is not to be renamed is an error that says why (<see cref="RenameRefused"/>).
/// </summary>
public sealed class PrepareRenameHandler(ArazorSession session) : PrepareRenameHandlerBase
{
    public override async Task<RangeOrPlaceholderRange?> Handle(PrepareRenameParams request, CancellationToken cancellationToken)
    {
        try
        {
            var spot = await session.PrepareRenameAsync(request.TextDocument.Uri.GetFileSystemPath(), ArazorDocuments.Position(request.Position), cancellationToken).ConfigureAwait(false);
            if (spot == null) return null;
            return new RangeOrPlaceholderRange(new PlaceholderRange { Range = Places.Protocol(spot.Range), Placeholder = spot.Placeholder });
        }
        catch (RenameRefused refused)
        {
            throw new RpcErrorException(ErrorCodes.InvalidParameters, refused.Reason, refused.Reason);
        }
    }

    protected override RenameRegistrationOptions CreateRegistrationOptions(RenameCapability capability, ClientCapabilities clientCapabilities)
        => new() { DocumentSelector = ArazorDocuments.Selector, PrepareProvider = true };
}

/// <summary>
/// What renaming the name at a position comes to: the edits, and a file to rename where the name is a component's.
/// Nothing there is null; a name that is not to be renamed is an error that says why.
/// </summary>
public sealed class RenameHandler(ArazorSession session) : RenameHandlerBase
{
    public override async Task<WorkspaceEdit?> Handle(RenameParams request, CancellationToken cancellationToken)
    {
        try
        {
            var edits = await session.RenameAsync(request.TextDocument.Uri.GetFileSystemPath(), ArazorDocuments.Position(request.Position), request.NewName, cancellationToken).ConfigureAwait(false);
            return edits == null ? null : Places.Edit(edits, session);
        }
        catch (RenameRefused refused)
        {
            throw new RpcErrorException(ErrorCodes.InvalidParameters, refused.Reason, refused.Reason);
        }
    }

    protected override RenameRegistrationOptions CreateRegistrationOptions(RenameCapability capability, ClientCapabilities clientCapabilities)
        => new() { DocumentSelector = ArazorDocuments.Selector, PrepareProvider = true };
}

/// <summary>
/// What renaming .arazor files in the editor's file explorer comes to: the tags of the components they are, renamed
/// with them. Asked before the files are renamed; what comes back is changed along with them.
/// </summary>
// Serial: Visual Studio asks after the rename, when the file watcher's change notifications are already in the
// queue. As a parallel request it would be abandoned with Content Modified as soon as the first serial request
// after the rename arrives; in the serial queue it is answered. Program.cs also sets this when registering the
// handler, since the registration option is what the handler collection reads first.
[Serial]
public sealed class WillRenameFilesHandler(ArazorSession session) : WillRenameFilesHandlerBase
{
    public override async Task<WorkspaceEdit?> Handle(WillRenameFilesParams request, CancellationToken cancellationToken)
    {
        var changes = new List<WorkspaceEditDocumentChange>();
        foreach (var file in request.Files)
        {
            var edits = await session.FileRenamedAsync(file.OldUri.LocalPath, file.NewUri.LocalPath, cancellationToken).ConfigureAwait(false);
            if (edits != null && (edits.Files.Count > 0 || edits.Renamed.Count > 0)) changes.AddRange(Places.Edit(edits, session).DocumentChanges ?? []);
        }
        // Nothing to change is said the way the protocol says it, with null: the files are renamed, and nothing else.
        return changes.Count == 0 ? null : new WorkspaceEdit { DocumentChanges = new Container<WorkspaceEditDocumentChange>(changes) };
    }

    protected override WillRenameFilesRegistrationOptions CreateRegistrationOptions(FileOperationsWorkspaceClientCapabilities capability, ClientCapabilities clientCapabilities)
        => new()
        {
            // Only files, and only .arazor ones: the editor asks about nothing else.
            Filters = new Container<FileOperationFilter>(new FileOperationFilter
            {
                Scheme = "file",
                Pattern = new FileOperationPattern { Glob = "**/*.arazor", Matches = FileOperationPatternKind.File },
            }),
        };
}

/// <summary>
/// The other places in a file that write the name at a position, for the editor to mark while the cursor is on it.
/// </summary>
public sealed class DocumentHighlightHandler(ArazorSession session) : DocumentHighlightHandlerBase
{
    public override async Task<DocumentHighlightContainer?> Handle(DocumentHighlightParams request, CancellationToken cancellationToken)
    {
        var ranges = await session.HighlightsAsync(request.TextDocument.Uri.GetFileSystemPath(), ArazorDocuments.Position(request.Position), cancellationToken).ConfigureAwait(false);
        if (ranges == null) return null;
        return DocumentHighlightContainer.From(ranges.Select(range => new DocumentHighlight { Range = Places.Protocol(range), Kind = DocumentHighlightKind.Read }));
    }

    protected override DocumentHighlightRegistrationOptions CreateRegistrationOptions(DocumentHighlightCapability capability, ClientCapabilities clientCapabilities)
        => new() { DocumentSelector = ArazorDocuments.AllSelector };
}

/// <summary>Where the session says a place is, in the words of the protocol.</summary>
internal static class Places
{
    private const string Metadata = "arazor-metadata:";

    /// <summary>
    /// A place in a file. A place in a document the server provides (<see cref="DefinitionPlace.Provided"/>) is said by
    /// its address, as it was made: the editor's extension answers for it.
    /// </summary>
    public static Location At(string path, TextRange range) => new()
    {
        Uri = path.StartsWith(Metadata, StringComparison.Ordinal) ? DocumentUri.Parse(path, false) : DocumentUri.FromFileSystemPath(path),
        Range = Protocol(range),
    };

    public static ProtocolRange Protocol(TextRange range) => new(range.Start.Line, range.Start.Character, range.End.Line, range.End.Character);

    /// <summary>
    /// What the session says renaming comes to, in the words of the protocol: the edits of each file as changes to that
    /// document (by the number the editor gave it, where it is open: an edit of what is no longer there is not made),
    /// and the files to rename after them — for the edits in a file that is renamed are made while it still has its name.
    /// </summary>
    public static WorkspaceEdit Edit(RenameEdits edits, ArazorSession session)
    {
        var changes = new List<WorkspaceEditDocumentChange>();
        foreach (var file in edits.Files)
        {
            var version = session.VersionOf(file.Path);
            changes.Add(new TextDocumentEdit
            {
                TextDocument = new OptionalVersionedTextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(file.Path), Version = version >= 0 ? version : null },
                Edits = new TextEditContainer(file.Edits.Select(edit => new Document.TextEdit { Range = Protocol(edit.Range ?? default), NewText = edit.Text })),
            });
        }
        changes.AddRange(edits.Renamed.Select(renamed => new WorkspaceEditDocumentChange(new RenameFile
        {
            OldUri = DocumentUri.FromFileSystemPath(renamed.From),
            NewUri = DocumentUri.FromFileSystemPath(renamed.To),
        })));
        return new WorkspaceEdit { DocumentChanges = new Container<WorkspaceEditDocumentChange>(changes) };
    }
}

/// <summary>
/// What the protocol says of a request whose parameters it does not take: said, with why, of a name that is not to be
/// renamed — the editor shows the why.
/// </summary>
internal static class ErrorCodes
{
    public const int InvalidParameters = -32602;
}

/// <summary>Asked for the text of a document the server said it provides (<see cref="DefinitionPlace.Provided"/>).</summary>
public sealed record MetadataTextRequest(string Uri);

/// <summary>
/// The text of that document, or null where there is none to give: the address is not one of this server's. An object,
/// for a bare null is not a thing the protocol carries well.
/// </summary>
public sealed record MetadataText(string? Text);

/// <summary>
/// A definition in a C# document the server was not told is open, with the text the editor has for it. Asked by
/// the Visual Studio extension: its language client is attached to .arazor documents, while Ctrl+Click and F12 in
/// a .cs file have to land in the .arazor file the type or member was made from.
/// </summary>
public sealed record DefinitionInCSharpRequest(string Path, string Text, Document.Position Position);

/// <summary>Where the name is declared, or none when it is declared nowhere the server can point at.</summary>
public sealed record DefinitionInCSharpPlaces(IReadOnlyList<DefinitionPlace>? Places);

/// <summary>
/// What can be written where the cursor is. Nothing is worked out here: the item the session gives is said in the
/// words of the protocol, with the place its text goes as an edit.
/// </summary>
public sealed class CompletionHandler(ArazorSession session) : CompletionHandlerBase
{
    public override async Task<Document.CompletionList> Handle(CompletionParams request, CancellationToken cancellationToken)
    {
        var items = await session.CompleteAsync(request.TextDocument.Uri.GetFileSystemPath(), ArazorDocuments.Position(request.Position), cancellationToken).ConfigureAwait(false);
        // Nothing to offer is said the way the protocol says it, with null: the editor then shows no empty list.
        return items == null ? null! : new Document.CompletionList(items.Select(Item).ToArray());
    }

    /// <summary>
    /// Asked about an item again, the editor gets the same item — an item of the markup was said whole — or, for one of
    /// C#, the item with what it is about: the list came without it, for two thousand of them would have cost.
    /// </summary>
    public override async Task<Document.CompletionItem> Handle(Document.CompletionItem request, CancellationToken cancellationToken)
    {
        // What the item came with, to be told by: the document, by its number, and its number in the list.
        var documentation = request.Data is JObject data && data["document"] is { Type: JTokenType.Integer } document && data["number"] is { Type: JTokenType.Integer } number
            && session.PathOf((int)document) is { } path
            ? await session.DescribeCompletionAsync(new CompletionKey(path, (int)number), cancellationToken).ConfigureAwait(false)
            : null;
        return documentation == null ? request : request with { Documentation = new StringOrMarkupContent(new MarkupContent { Kind = MarkupKind.Markdown, Value = documentation }) };
    }

    protected override CompletionRegistrationOptions CreateRegistrationOptions(CompletionCapability capability, ClientCapabilities clientCapabilities)
        => new()
        {
            DocumentSelector = ArazorDocuments.Selector,
            TriggerCharacters = new Container<string>(ArazorSession.CompletionTriggers),
            ResolveProvider = true,
        };

    private Document.CompletionItem Item(CompletionItem item)
    {
        var made = new Document.CompletionItem
        {
            Label = item.Label,
            Kind = (CompletionItemKind)item.Kind,
            Detail = item.Detail,
            SortText = item.SortText,
            // Said whole the first time, an item of the markup; what an item of C# is about is said when it is asked about again.
            Documentation = item.Documentation is { } text ? new StringOrMarkupContent(new MarkupContent { Kind = MarkupKind.Markdown, Value = text }) : null!,
            // The document by its number, not by its path: a list says this in every one of its thousand items.
            Data = item.Key is { } key ? new JObject { ["document"] = session.NumberOf(key.Path), ["number"] = key.Number } : null!,
            InsertTextFormat = item.Snippet ? InsertTextFormat.Snippet : InsertTextFormat.PlainText,
            TextEdit = new TextEditOrInsertReplaceEdit(new TextEdit
            {
                Range = new ProtocolRange(item.Range.Start.Line, item.Range.Start.Character, item.Range.End.Line, item.Range.End.Character),
                NewText = item.Text,
            }),
            // What else the item writes: a @using line, a ";". Never where the item's own text goes.
            AdditionalTextEdits = item.Additional.Count == 0 ? null! : new TextEditContainer(item.Additional.Select(edit => new Document.TextEdit { Range = Places.Protocol(edit.Range ?? default), NewText = edit.Text })),
            // The command runs after the text is in; the extension's does what asking for completion does.
            Command = item.Suggest ? new Command { Title = string.Empty, Name = ArazorSession.SuggestValueCommand } : null!,
        };
        return made;
    }
}

/// <summary>
/// What changed on disk. The watchers are registered with the editor: it is the one that knows what to watch
/// (and what the user told it to leave out), for every editor alike.
/// </summary>
public sealed class WatchedFilesHandler(ArazorSession session) : IDidChangeWatchedFilesHandler
{
    private static readonly string[] Patterns =
    {
        "**/*.cs", "**/*.arazor", "**/*.csproj", "**/*.props", "**/*.targets", "**/project.assets.json", "**/global.json", "**/nuget.config", "**/packages.lock.json",
    };

    public Task<Unit> Handle(DidChangeWatchedFilesParams request, CancellationToken cancellationToken)
    {
        session.FilesChanged(request.Changes.Select(change => change.Uri.GetFileSystemPath()));
        return Unit.Task;
    }

    public DidChangeWatchedFilesRegistrationOptions GetRegistrationOptions(DidChangeWatchedFilesCapability capability, ClientCapabilities clientCapabilities)
        => new()
        {
            Watchers = new Container<Watcher>(Patterns.Select(pattern => new Watcher { GlobPattern = new GlobPattern(pattern), Kind = WatchKind.Create | WatchKind.Change | WatchKind.Delete })),
        };
}

/// <summary>
/// The editor's settings changed. What the notification carries differs between editors (VS Code sends the
/// settings, others send nothing), so when nothing usable came the editor is asked.
/// </summary>
public sealed class ConfigurationHandler(ArazorSession session, EditorLink editor) : IDidChangeConfigurationHandler
{
    public async Task<Unit> Handle(DidChangeConfigurationParams request, CancellationToken cancellationToken)
    {
        if (Settings.In(request.Settings) is { } carried)
            session.Configure(carried);
        else if (editor.Server is { } server)
            await Settings.ApplyAsync(server, session, cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }

    public void SetCapability(DidChangeConfigurationCapability capability, ClientCapabilities clientCapabilities)
    {
    }
}

/// <summary>
/// Advertises the editor-side command a completion item carries (<see cref="ArazorSession.SuggestValueCommand"/>).
/// Visual Studio only sends a completion item's workspace/executeCommand when the server says it takes that
/// command; the Visual Studio extension intercepts the request and opens the value list itself.
/// </summary>
public sealed class ExecuteCommandHandler : ExecuteCommandHandlerBase
{
    public override Task<Unit> Handle(ExecuteCommandParams request, CancellationToken cancellationToken) => Unit.Task;

    protected override ExecuteCommandRegistrationOptions CreateRegistrationOptions(ExecuteCommandCapability capability, ClientCapabilities clientCapabilities)
        => new() { Commands = new Container<string>(ArazorSession.SuggestValueCommand) };
}

/// <summary>How a handler reaches the editor, to ask it something. The handlers are made before the server is, so the server arrives here after.</summary>
public sealed class EditorLink
{
    public ILanguageServer? Server { get; internal set; }

    /// <summary>True when the editor carried the extension's settings at start: there is nothing to ask for then.</summary>
    public bool Carried { get; internal set; }
}
