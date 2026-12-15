using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Shell;

namespace Arazor.VisualStudio
{
    /// <summary>
    /// Tools > Options > Arazor: where dotnet is, whether diagnostics are shown and whether the language server
    /// keeps a log. OK applies the values; the language server is restarted so the new values take effect.
    /// </summary>
    [Guid("F1E0C4A5-6B4A-4C75-9C6B-7A1B4D3E2F10")]
    public sealed class ArazorOptionsPage : DialogPage
    {
        [Category("Arazor")]
        [DisplayName("dotnetPath")]
        [Description("The dotnet executable that runs the Arazor language server. Leave empty to find it: ARAZOR_DOTNET, then the PATH, then where dotnet is usually installed.")]
        public string DotnetPath { get; set; } = string.Empty;

        [Category("Arazor")]
        [DisplayName("diagnostics")]
        [Description("Show errors and warnings of .arazor files while they are edited: Arazor's own diagnostics and the C# compiler's for the C# written in them.")]
        public bool Diagnostics { get; set; } = true;

        [Category("Arazor")]
        [DisplayName("log")]
        [Description("Keep the language server's log in %LOCALAPPDATA%\\Arazor\\logs.")]
        public bool Log { get; set; }

        public override void LoadSettingsFromStorage()
        {
            ArazorSettings.Reload();
            var settings = ArazorSettings.Current;
            DotnetPath = settings.DotnetPath;
            Diagnostics = settings.Diagnostics;
            Log = settings.Log;
        }

        public override void SaveSettingsToStorage()
        {
            bool changed = ArazorSettings.Save(DotnetPath, Diagnostics, Log);
            if (!changed) return;

            ArazorLog.Write("extension.log", "settings changed (dotnet path '" + ArazorSettings.Current.DotnetPath + "', diagnostics " + ArazorSettings.Current.Diagnostics + ", log " + ArazorSettings.Current.Log + ")");
            // The language server is started with the settings as initialization options and as its command
            // line; a restart is what makes a changed one take effect.
            _ = RestartAfterSettingsChangeAsync();
        }

        private static async Task RestartAfterSettingsChangeAsync()
        {
            try
            {
                await ArazorLanguageClient.RestartIfRunningAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                ArazorLog.Write("extension.log", "could not restart the language server after the settings changed: " + ex);
            }
        }
    }
}
