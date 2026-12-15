using System;
using System.ComponentModel.Design;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace Arazor.VisualStudio
{
    /// <summary>
    /// The Visual Studio package of the extension. The language client itself is a MEF component; the package
    /// loads early, owns the commands and the options page, and listens for .arazor files renamed in Solution
    /// Explorer.
    /// </summary>
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [ProvideBindingPath]
    [ProvideMenuResource("Menus.ctmenu", 1)]
    [ProvideOptionPage(typeof(ArazorOptionsPage), "Arazor", "General", 0, 0, true)]
    [ProvideAutoLoad(UIContextGuids80.NoSolution, PackageAutoLoadFlags.BackgroundLoad)]
    [ProvideAutoLoad(UIContextGuids80.SolutionExists, PackageAutoLoadFlags.BackgroundLoad)]
    [Guid(PackageGuidString)]
    public sealed class ArazorPackage : AsyncPackage
    {
        public const string PackageGuidString = "0c3ff0f5-5c3e-48fa-9d3c-8f2f6b3b1f0a";

        private DTE2 _dte;
        private ArazorRenameSync _renameSync;

        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
            ArazorLog.Write("extension.log", "package loaded");

            try
            {
                _dte = await GetServiceAsync(typeof(DTE)) as DTE2;
                ArazorLog.Write("extension.log", _dte == null ? "the DTE service is null" : "the DTE service is available");
            }
            catch (Exception ex)
            {
                ArazorLog.Write("extension.log", "the DTE service is not available: " + ex.Message);
            }

            try
            {
                var commands = await GetServiceAsync(typeof(IMenuCommandService)) as OleMenuCommandService;
                if (commands != null)
                {
                    commands.AddCommand(new MenuCommand(OnHotReload, new CommandID(ArazorCommands.CommandSet, ArazorCommands.HotReloadCommand)));
                    commands.AddCommand(new MenuCommand(OnRestartLanguageServer, new CommandID(ArazorCommands.CommandSet, ArazorCommands.RestartLanguageServerCommand)));
                    ArazorLog.Write("extension.log", "the Arazor commands are registered");
                }
                else
                {
                    ArazorLog.Write("extension.log", "the menu command service is not available; the Arazor commands are not in the menus");
                }
            }
            catch (Exception ex)
            {
                ArazorLog.Write("extension.log", "the Arazor commands could not be registered: " + ex.Message);
            }

            if (_dte != null)
            {
                _renameSync = new ArazorRenameSync(this, _dte);
                _renameSync.Attach();
            }
        }

        internal async Task<DTE2> GetDteAsync()
        {
            if (_dte != null) return _dte;
            await JoinableTaskFactory.SwitchToMainThreadAsync();
            _dte = await GetServiceAsync(typeof(DTE)) as DTE2;
            return _dte;
        }

        private void OnHotReload(object sender, EventArgs e)
        {
            _ = GuardAsync(() => ArazorHotReload.RunAsync(this), "the hot reload command");
        }

        private void OnRestartLanguageServer(object sender, EventArgs e)
        {
            _ = GuardAsync(async () =>
            {
                bool restarted;
                try
                {
                    restarted = await ArazorLanguageClient.RestartIfRunningAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    ArazorLog.Write("extension.log", "the language server could not be restarted: " + ex);
                    await ArazorUi.ShowAsync(this, "Arazor: the language server could not be restarted: " + ex.Message, true);
                    return;
                }
                if (!restarted)
                {
                    await ArazorUi.ShowAsync(this, "Arazor: the language server is not running. Open an .arazor file to start it.");
                }
            }, "the restart language server command");
        }

        private static async Task GuardAsync(Func<Task> work, string what)
        {
            try
            {
                await work().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                ArazorLog.Write("extension.log", what + " failed: " + ex);
            }
        }

    }

    /// <summary>The command IDs of ArazorCommands.vsct. Keep the two in step.</summary>
    internal static class ArazorCommands
    {
        public static readonly Guid CommandSet = new Guid("F1E0C4A5-6B4A-4C75-9C6B-7A1B4D3E2F11");
        public const int HotReloadCommand = 0x0100;
        public const int RestartLanguageServerCommand = 0x0101;
    }
}
