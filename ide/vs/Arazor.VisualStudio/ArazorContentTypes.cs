using System.ComponentModel.Composition;
using Microsoft.VisualStudio.LanguageServer.Client;
using Microsoft.VisualStudio.Utilities;

namespace Arazor.VisualStudio
{
    /// <summary>
    /// The content type of .arazor files. It derives from the code-remote content type of the language client, which
    /// lights up the editor features the server answers for and lets the TextMate grammar colorize the text.
    /// </summary>
    internal static class ArazorContentTypes
    {
        public const string Arazor = "arazor";

        [Export(typeof(ContentTypeDefinition))]
        [Name(Arazor)]
        [BaseDefinition(CodeRemoteContentDefinition.CodeRemoteContentTypeName)]
        internal static ContentTypeDefinition Definition = null;

        [Export(typeof(FileExtensionToContentTypeDefinition))]
        [FileExtension(".arazor")]
        [ContentType(Arazor)]
        internal static FileExtensionToContentTypeDefinition FileExtension = null;
    }
}
