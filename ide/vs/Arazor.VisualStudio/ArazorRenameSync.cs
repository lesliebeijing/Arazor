using System;
using System.IO;
using System.Threading.Tasks;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Newtonsoft.Json.Linq;
using StreamJsonRpc;

namespace Arazor.VisualStudio
{
    /// <summary>
    /// Visual Studio's LSP client does not send workspace/willRenameFiles when a file is renamed in Solution
    /// Explorer. The language server does implement it, so when a .arazor project item is renamed the extension
    /// asks the server what the rename changes elsewhere and applies that answer: open documents through the text
    /// buffer, the other files on disk. The server has to be running (a .arazor document was opened before).
    /// </summary>
    internal sealed class ArazorRenameSync
    {
        private readonly ArazorPackage _package;
        private readonly DTE2 _dte;
        private ProjectItemsEvents _projectItemsEvents;
        private bool _attached;

        public ArazorRenameSync(ArazorPackage package, DTE2 dte)
        {
            _package = package;
            _dte = dte;
        }

        public void Attach()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_attached || _dte == null) return;
            try
            {
                var events = _dte.Events as Events2;
                if (events == null)
                {
                    ArazorLog.Write("extension.log", "file rename sync is off: Visual Studio did not give the DTE event object");
                    return;
                }
                _projectItemsEvents = events.ProjectItemsEvents;
                if (_projectItemsEvents == null)
                {
                    ArazorLog.Write("extension.log", "file rename sync is off: Visual Studio did not give the project item events");
                    return;
                }
                _projectItemsEvents.ItemRenamed += OnItemRenamed;
                _attached = true;
                ArazorLog.Write("extension.log", "watching for .arazor file renames");
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException || ex is NotSupportedException)
            {
                ArazorLog.Write("extension.log", "file rename sync is off: " + ex.Message);
            }
        }

        public void Detach()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!_attached || _projectItemsEvents == null) return;
            try
            {
                _projectItemsEvents.ItemRenamed -= OnItemRenamed;
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException)
            {
                // Visual Studio is going away; there is nothing left to unsubscribe from.
            }
            _projectItemsEvents = null;
            _attached = false;
        }

        private void OnItemRenamed(ProjectItem item, string oldName)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                if (item == null) return;
                string newPath;
                try { newPath = item.FileNames[1]; }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException) { return; }
                if (string.IsNullOrEmpty(newPath) || !IsRazor(newPath)) return;

                string oldPath;
                if (Path.IsPathRooted(oldName))
                {
                    oldPath = oldName;
                }
                else
                {
                    var folder = Path.GetDirectoryName(newPath);
                    if (string.IsNullOrEmpty(folder)) return;
                    oldPath = Path.Combine(folder, oldName ?? string.Empty);
                }
                if (!IsRazor(oldPath)) return;

                oldPath = Path.GetFullPath(oldPath);
                newPath = Path.GetFullPath(newPath);
                if (string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase)) return;

                ArazorLog.Write("extension.log", "renamed " + oldPath + " -> " + newPath);
                // Start straight away (the request leaves before the first await) so it reaches the server before
                // the file watcher's project reload does. The method handles its own failures.
                _ = PropagateAsync(oldPath, newPath);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                ArazorLog.Write("extension.log", "file rename sync skipped a path: " + ex.Message);
            }
        }

        private async Task PropagateAsync(string oldPath, string newPath)
        {
            var rpc = ArazorLanguageClient.Current?.Rpc;
            if (rpc == null)
            {
                ArazorLog.Write("extension.log", "rename sync: the language server is not running");
                await ShowAsync("Arazor: the language server is not running, so references to the renamed component were not updated. Open any .arazor file first, then rename again if needed.");
                return;
            }

            JToken answer;
            try
            {
                answer = await rpc.InvokeWithParameterObjectAsync<JToken>(
                    "workspace/willRenameFiles",
                    new
                    {
                        files = new[]
                        {
                            new
                            {
                                oldUri = new Uri(oldPath).AbsoluteUri,
                                newUri = new Uri(newPath).AbsoluteUri,
                            },
                        },
                    }).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is RemoteInvocationException || ex is RemoteMethodNotFoundException ||
                                       ex is OperationCanceledException || ex is ObjectDisposedException ||
                                       ex is IOException || ex is InvalidOperationException)
            {
                ArazorLog.Write("extension.log", "rename sync: the language server could not answer for " + Path.GetFileName(newPath) + ": " + ex.Message);
                await ShowAsync("Arazor: the rename of " + Path.GetFileName(newPath) + " could not be propagated to its references (" + ex.Message + "). The file is renamed; its references are not.");
                return;
            }

            if (answer == null || answer.Type == JTokenType.Null)
            {
                ArazorLog.Write("extension.log", "rename sync: nothing else writes " + Path.GetFileName(newPath));
                return;
            }

            var applied = await ArazorWorkspaceEdit.ApplyAsync(_dte, answer, oldPath, newPath).ConfigureAwait(false);
            ArazorLog.Write("extension.log", "rename sync of " + Path.GetFileName(newPath) + ": " + applied.ChangedFiles.Count + " file(s) changed" +
                                               (applied.Failures.Count == 0 ? string.Empty : ", failures: " + string.Join("; ", applied.Failures)));
            if (applied.Failures.Count > 0)
            {
                await ShowAsync("Arazor: the rename of " + Path.GetFileName(newPath) + " left these files unchanged:\r\n" + string.Join("\r\n", applied.Failures));
            }
        }

        private async Task ShowAsync(string message)
        {
            try
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                VsShellUtilities.ShowMessageBox(_package, message, "Arazor", OLEMSGICON.OLEMSGICON_WARNING,
                    OLEMSGBUTTON.OLEMSGBUTTON_OK, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException)
            {
                // The warning is a courtesy; the log already has what happened.
            }
        }

        private static bool IsRazor(string path) => path.EndsWith(".arazor", StringComparison.OrdinalIgnoreCase);
    }
}
