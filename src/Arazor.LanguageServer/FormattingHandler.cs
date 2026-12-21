using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Arazor.LanguageServer.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server.Capabilities;
using ProtocolRange = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Arazor.LanguageServer;

/// <summary>
/// The document with its whitespace made even, as the editor asks for the whole of it ("Format Document"). Nothing is
/// worked out here: the changes the session gives are said in the words of the protocol.
/// </summary>
public sealed class DocumentFormattingHandler(ArazorSession session) : DocumentFormattingHandlerBase
{
    public override async Task<TextEditContainer?> Handle(DocumentFormattingParams request, CancellationToken cancellation)
        => Edits(await session.FormatAsync(request.TextDocument.Uri.GetFileSystemPath(), null, (int)request.Options.TabSize, request.Options.InsertSpaces, cancellation).ConfigureAwait(false));

    protected override DocumentFormattingRegistrationOptions CreateRegistrationOptions(DocumentFormattingCapability capability, ClientCapabilities clientCapabilities)
        => new() { DocumentSelector = ArazorDocuments.Selector };

    /// <summary>Nothing to change is said the way the protocol says it, with null.</summary>
    internal static TextEditContainer? Edits(System.Collections.Generic.IReadOnlyList<TextChange>? changes)
        => changes == null || changes.Count == 0 ? null : new TextEditContainer(changes.Select(change => new TextEdit
        {
            Range = new ProtocolRange(change.Range!.Value.Start.Line, change.Range.Value.Start.Character, change.Range.Value.End.Line, change.Range.Value.End.Character),
            NewText = change.Text,
        }));
}

/// <summary>The same for a range of the document ("Format Selection"): the lines the range touches, each as it would be in the whole.</summary>
public sealed class DocumentRangeFormattingHandler(ArazorSession session) : DocumentRangeFormattingHandlerBase
{
    public override async Task<TextEditContainer> Handle(DocumentRangeFormattingParams request, CancellationToken cancellation)
    {
        var range = new TextRange(ArazorDocuments.Position(request.Range.Start), ArazorDocuments.Position(request.Range.End));
        // Nothing to change is null on the wire, whatever the signature says.
        return DocumentFormattingHandler.Edits(await session.FormatAsync(request.TextDocument.Uri.GetFileSystemPath(), range, (int)request.Options.TabSize, request.Options.InsertSpaces, cancellation).ConfigureAwait(false))!;
    }

    protected override DocumentRangeFormattingRegistrationOptions CreateRegistrationOptions(DocumentRangeFormattingCapability capability, ClientCapabilities clientCapabilities)
        => new() { DocumentSelector = ArazorDocuments.Selector };
}
