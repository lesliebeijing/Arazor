using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace Arazor.VisualStudio
{
    /// <summary>What the options page edits. Kept in a JSON file of the user, next to the logs.</summary>
    [DataContract]
    internal sealed class ArazorSettingsData
    {
        [DataMember(Name = "dotnetPath", Order = 0)]
        public string DotnetPath { get; set; } = string.Empty;

        [DataMember(Name = "diagnostics", Order = 1)]
        public bool Diagnostics { get; set; } = true;

        [DataMember(Name = "log", Order = 2)]
        public bool Log { get; set; }

        public ArazorSettingsData Copy() => new ArazorSettingsData
        {
            DotnetPath = DotnetPath ?? string.Empty,
            Diagnostics = Diagnostics,
            Log = Log,
        };
    }

    /// <summary>
    /// The settings of the extension: dotnetPath, diagnostics and log. Visual Studio's options page reads and
    /// writes them through here, and the language client reads them when it starts.
    /// </summary>
    internal static class ArazorSettings
    {
        private static readonly object Gate = new object();
        private static ArazorSettingsData _current;

        public static string Folder => Path.Combine(
            string.IsNullOrEmpty(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))
                ? Path.GetTempPath()
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Arazor");

        public static string FilePath => Path.Combine(Folder, "settings.json");

        public static ArazorSettingsData Current
        {
            get
            {
                lock (Gate)
                {
                    if (_current == null) _current = Read();
                    return _current.Copy();
                }
            }
        }

        /// <summary>Makes what is on disk the current settings again (the options page calls this when it opens).</summary>
        public static void Reload()
        {
            lock (Gate) _current = Read();
        }

        /// <summary>Writes the settings and makes them current. True when they differ from what was current before.</summary>
        public static bool Save(string dotnetPath, bool diagnostics, bool log)
        {
            var settings = new ArazorSettingsData
            {
                DotnetPath = Normalize(dotnetPath),
                Diagnostics = diagnostics,
                Log = log,
            };
            lock (Gate)
            {
                var before = _current ?? Read();
                bool changed = !string.Equals(before.DotnetPath ?? string.Empty, settings.DotnetPath, StringComparison.Ordinal) ||
                               before.Diagnostics != settings.Diagnostics || before.Log != settings.Log;
                Write(settings);
                _current = settings;
                return changed;
            }
        }

        public static string Normalize(string dotnetPath)
        {
            var path = (dotnetPath ?? string.Empty).Trim();
            if (path.Length >= 2 && path[0] == '"' && path[path.Length - 1] == '"') path = path.Substring(1, path.Length - 2).Trim();
            return path;
        }

        private static ArazorSettingsData Read()
        {
            try
            {
                if (!File.Exists(FilePath)) return new ArazorSettingsData();
                using (var stream = File.OpenRead(FilePath))
                {
                    var serializer = new DataContractJsonSerializer(typeof(ArazorSettingsData));
                    var settings = serializer.ReadObject(stream) as ArazorSettingsData;
                    if (settings != null) return settings.Copy();
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SerializationException || ex is InvalidOperationException)
            {
                ArazorLog.Write("extension.log", "could not read " + FilePath + ": " + ex.Message);
            }
            return new ArazorSettingsData();
        }

        private static void Write(ArazorSettingsData settings)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var serializer = new DataContractJsonSerializer(typeof(ArazorSettingsData));
                using (var stream = new MemoryStream())
                {
                    serializer.WriteObject(stream, settings);
                    File.WriteAllBytes(FilePath, stream.ToArray());
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                ArazorLog.Write("extension.log", "could not write " + FilePath + ": " + ex.Message);
            }
        }
    }
}
