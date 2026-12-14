using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;

namespace Arazor.VisualStudio
{
    /// <summary>
    /// The Visual Studio package of the extension. The language client itself is a MEF component; the package is
    /// what makes Visual Studio load the extension and its registration early (and is where commands and options
    /// live as they are added).
    /// </summary>
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [ProvideBindingPath]
    [ProvideAutoLoad(UIContextGuids80.NoSolution, PackageAutoLoadFlags.BackgroundLoad)]
    [ProvideAutoLoad(UIContextGuids80.SolutionExists, PackageAutoLoadFlags.BackgroundLoad)]
    [Guid(PackageGuidString)]
    public sealed class ArazorPackage : AsyncPackage
    {
        public const string PackageGuidString = "0c3ff0f5-5c3e-48fa-9d3c-8f2f6b3b1f0a";

        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
            try
            {
                var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Arazor", "logs");
                Directory.CreateDirectory(folder);
                using (var writer = new StreamWriter(Path.Combine(folder, "extension.log"), true, new UTF8Encoding(false)))
                {
                    writer.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + "package loaded");
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Logging is never a reason for the package not to load.
            }
        }
    }
}
