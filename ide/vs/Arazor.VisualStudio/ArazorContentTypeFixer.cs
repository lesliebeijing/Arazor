using System;
using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;

namespace Arazor.VisualStudio
{
    /// <summary>
    /// Visual Studio looks at the content of a file whose extension it does not know and treats what looks like XML
    /// as XML. Arazor.pkgdef keeps .arazor out of that path by mapping it to the generic source code editor, so
    /// this normally never runs. It is the fallback for a file that still opens as XML (an editor mapping overridden
    /// by something else, for instance): as soon as the view is made the buffer is changed back to the Arazor
    /// content type, and the language client, the grammar and the diagnostics attach to it. Command handlers the
    /// editor set up for XML (Go to Definition, hover) may stay with the XML editor in that case.
    /// </summary>
    [Export(typeof(IVsTextViewCreationListener))]
    [ContentType("text")]
    [TextViewRole(PredefinedTextViewRoles.Document)]
    internal sealed class ArazorContentTypeFixer : IVsTextViewCreationListener
    {
        [Import]
        internal IVsEditorAdaptersFactoryService Adapters = null;

        [Import]
        internal ITextDocumentFactoryService Documents = null;

        [Import]
        internal IContentTypeRegistryService ContentTypes = null;

        public void VsTextViewCreated(Microsoft.VisualStudio.TextManager.Interop.IVsTextView textViewAdapter)
        {
            IWpfTextView view;
            try
            {
                view = Adapters.GetWpfTextView(textViewAdapter);
            }
            catch (Exception ex)
            {
                ArazorLog.Write("extension.log", "could not look at a view for the content type: " + ex.Message);
                return;
            }
            if (view == null) return;

            var buffer = view.TextBuffer;
            if (buffer.ContentType.IsOfType(ArazorContentTypes.Arazor)) return;

            ITextDocument document;
            if (!Documents.TryGetTextDocument(buffer, out document) || document.FilePath == null ||
                !document.FilePath.EndsWith(".arazor", StringComparison.OrdinalIgnoreCase)) return;

            var arazor = ContentTypes.GetContentType(ArazorContentTypes.Arazor);
            if (arazor == null) return;
            var before = buffer.ContentType.TypeName;
            buffer.ChangeContentType(arazor, this);
            ArazorLog.Write("extension.log", "content type of " + document.FilePath + " was " + before + "; changed to " + ArazorContentTypes.Arazor);
        }
    }
}
