using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;

namespace Arazor.VisualStudio
{
    /// <summary>
    /// After an attribute with a value is accepted, the cursor is between its quotes and the server's
    /// arazor.suggestValue command asks for the value list. Visual Studio has no such command, so the extension asks
    /// the editor's completion broker to open the list at the cursor once the completion that inserted the attribute
    /// is dismissed.
    /// </summary>
    internal static class ArazorCompletion
    {
        public static async Task TriggerAsync(int line, int character)
        {
            try
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                var componentModel = await AsyncServiceProvider.GlobalProvider.GetServiceAsync(typeof(SComponentModel)).ConfigureAwait(true) as IComponentModel;
                if (componentModel == null) return;
                var broker = componentModel.GetService<IAsyncCompletionBroker>();
                var adapters = componentModel.GetService<IVsEditorAdaptersFactoryService>();
                var textManager = await AsyncServiceProvider.GlobalProvider.GetServiceAsync(typeof(SVsTextManager)).ConfigureAwait(true) as IVsTextManager;
                if (broker == null || adapters == null || textManager == null) return;

                // The completion that accepted the attribute is still dismissing when the command arrives. Asking the
                // broker while it is still there would only hand the old session back; wait for it to go, then start
                // a new completion at the caret.
                IWpfTextView view = null;
                for (int attempt = 0; attempt < 30; attempt++)
                {
                    await Task.Delay(50).ConfigureAwait(true);
                    await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                    textManager.GetActiveView(0, null, out var vsView);
                    view = vsView == null ? null : adapters.GetWpfTextView(vsView);
                    if (view == null) continue;
                    var session = broker.GetSession(view);
                    if (session == null || session.IsDismissed) break;
                    view = null;
                }
                if (view == null) return;

                // The item was written as plain text at its place in the document; its command carries where the
                // cursor belongs, between the quotes of the value.
                if (line >= 0 && character >= 0)
                {
                    var snapshot = view.TextSnapshot;
                    if (line < snapshot.LineCount)
                    {
                        var textLine = snapshot.GetLineFromLineNumber(line);
                        view.Caret.MoveTo(textLine.Start.Add(Math.Max(0, Math.Min(character, textLine.Length))));
                    }
                }
                var caret = view.Caret.Position.BufferPosition;
                var trigger = new CompletionTrigger(CompletionTriggerReason.Invoke, view.TextSnapshot);
                var started = broker.TriggerCompletion(view, trigger, caret, CancellationToken.None);
                started?.OpenOrUpdate(trigger, caret, CancellationToken.None);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ObjectDisposedException || ex is System.Runtime.InteropServices.COMException)
            {
                ArazorLog.Write("extension.log", "could not open the value list: " + ex.Message);
            }
        }
    }
}
