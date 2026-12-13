using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Newtonsoft.Json.Linq;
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

    public static readonly TextDocumentSelector Selector = new(new Document.TextDocumentFilter { Language = Language, Scheme = "file" });

    public static TextPosition Position(Document.Position position) => new(position.Line, position.Character);
}

/// <summary>Keeps the session's documents in step with the editor's: nothing is done here but converting.</summary>
public sealed class DocumentSyncHandler(ArazorSession session) : TextDocumentSyncHandlerBase
{
    public override TextDocumentAttributes GetTextDocumentAttributes(Protocol.DocumentUri uri) => new(uri, "file", ArazorDocuments.Language);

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
        => new(TextDocumentSyncKind.Incremental) { DocumentSelector = ArazorDocuments.Selector, Save = new SaveOptions { IncludeText = false } };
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
        => new() { DocumentSelector = ArazorDocuments.Selector };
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
        return new LocationOrLocationLinks(places.Select(place => new LocationOrLocationLink(Place(place))));
    }

    private static Location Place(DefinitionPlace place) => new()
    {
        Uri = DocumentUri.FromFileSystemPath(place.Path),
        Range = new ProtocolRange(place.Range.Start.Line, place.Range.Start.Character, place.Range.End.Line, place.Range.End.Character),
    };

    protected override DefinitionRegistrationOptions CreateRegistrationOptions(DefinitionCapability capability, ClientCapabilities clientCapabilities)
        => new() { DocumentSelector = ArazorDocuments.Selector };
}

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

/// <summary>How a handler reaches the editor, to ask it something. The handlers are made before the server is, so the server arrives here after.</summary>
public sealed class EditorLink
{
    public ILanguageServer? Server { get; internal set; }

    /// <summary>True when the editor carried the extension's settings at start: there is nothing to ask for then.</summary>
    public bool Carried { get; internal set; }
}
