using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Workspace;

namespace Arazor.LanguageServer.Server;

/// <summary>
/// The settings the editor has for the extension, and the ways they reach the session: carried in the
/// initialization options or in the notification of a change, or asked for, which is what is left when nothing
/// usable was carried. A notification that carries nothing (<c>settings: null</c>) is how the reference client
/// of VS Code says "changed": the server is to ask.
/// </summary>
internal static class Settings
{
    public const string Section = "arazor";

    /// <summary>The extension's section in what the editor carried: its initialization options, or the settings of a change.</summary>
    public static ArazorSessionOptions? In(JToken? carried) => carried is { Type: JTokenType.Object } ? Of(carried[Section]) : null;

    /// <summary>What the editor has for the extension, from the editor itself: what it set, or the defaults when it set nothing.</summary>
    public static async Task<ArazorSessionOptions> AskAsync(ILanguageServer server, CancellationToken cancellation)
    {
        // One section was asked for: the answer is one value, which is null when nothing is set in it.
        var answer = await server.RequestConfiguration(new ConfigurationParams { Items = new Container<ConfigurationItem>(new ConfigurationItem { Section = Section }) },
            cancellation).ConfigureAwait(false);
        return Of(answer?.FirstOrDefault()) ?? new ArazorSessionOptions();
    }

    /// <summary>Asks the editor, and makes the session use what it says. When it does not answer, what the session has stays.</summary>
    public static async Task ApplyAsync(ILanguageServer server, ArazorSession session, CancellationToken cancellation)
    {
        try
        {
            session.Configure(await AskAsync(server, cancellation).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // An error instead of an answer (an editor that does not take questions about its settings), or an
            // editor that went away: what the session has stays.
            session.Trace("Asking the editor for its settings failed: " + ex.Message);
        }
    }

    // "null" comes as a token too (settings: null, or [null] for a section nothing is set in): it has no children.
    // What the section does not say stays as the session has it.
    private static ArazorSessionOptions? Of(JToken? section)
    {
        if (section is not { Type: JTokenType.Object }) return null;
        var diagnostics = section["diagnostics"] is { Type: JTokenType.Boolean } errors ? (bool?)errors : null;
        var documents = section["metadataDocuments"] is { Type: JTokenType.Boolean } provided ? (bool?)provided : null;
        if (diagnostics == null && documents == null) return null;
        return new ArazorSessionOptions { Diagnostics = diagnostics ?? true, MetadataDocuments = documents ?? true };
    }
}
