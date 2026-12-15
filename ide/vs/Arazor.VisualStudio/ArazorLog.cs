using System;
using System.IO;
using System.Text;

namespace Arazor.VisualStudio
{
    /// <summary>
    /// What the extension writes for whoever is looking into why something does not work: in
    /// <c>%LOCALAPPDATA%\Arazor\logs</c>, next to what the language server writes there.
    /// </summary>
    internal static class ArazorLog
    {
        private static readonly object Gate = new object();

        public static string Folder
        {
            get
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(string.IsNullOrEmpty(local) ? Path.GetTempPath() : local, "Arazor", "logs");
            }
        }

        /// <summary>True when ARAZOR_LSP_LOG=1 is set: the protocol requests and their answers are kept too.</summary>
        public static bool Protocol => string.Equals(Environment.GetEnvironmentVariable("ARAZOR_LSP_LOG"), "1", StringComparison.Ordinal);

        public static string FilePath(string file) => Path.Combine(Folder, file);

        /// <summary>Deletes a log that grew past 4 MB before whatever writes it opens it.</summary>
        public static void Rotate(string file)
        {
            try
            {
                var info = new FileInfo(FilePath(file));
                if (info.Exists && info.Length > 4 * 1024 * 1024) info.Delete();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // A log is for when something does not work, never a reason for the extension not to start.
            }
        }

        /// <summary>A line in one of the logs in the folder. Never throws: a log is not worth a broken editor.</summary>
        public static void Write(string file, string line)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Folder);
                    var path = FilePath(file);
                    var info = new FileInfo(path);
                    if (info.Exists && info.Length > 4 * 1024 * 1024) info.Delete();
                    File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + line + Environment.NewLine, new UTF8Encoding(false));
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Dropped: logging must never break the editor.
            }
        }
    }
}
