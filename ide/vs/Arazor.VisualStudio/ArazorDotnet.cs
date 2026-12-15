using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Arazor.VisualStudio
{
    /// <summary>
    /// Finds the dotnet the language server and the hot reload command run. The order is the one the settings
    /// describe: the dotnet path from the options page, then ARAZOR_DOTNET, then the PATH, then where dotnet is
    /// usually installed. The .NET runtime the server needs (10) is checked for the candidates that are not
    /// simply "dotnet".
    /// </summary>
    internal static class ArazorDotnet
    {
        // The runtime the server is built for: the first digit of its target framework.
        internal const int RuntimeMajor = 10;

        public static async Task<string> FindAsync(string configured, CancellationToken token)
        {
            configured = ArazorSettings.Normalize(configured);
            if (configured.Length > 0) return configured;

            var environment = ArazorSettings.Normalize(Environment.GetEnvironmentVariable("ARAZOR_DOTNET"));
            if (environment.Length > 0) return environment;

            var usual = new List<string>();
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrEmpty(programFiles)) usual.Add(Path.Combine(programFiles, "dotnet", "dotnet.exe"));
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(local)) usual.Add(Path.Combine(local, "Microsoft", "dotnet", "dotnet.exe"));

            // On the PATH first, then where dotnet is usually installed (Visual Studio may not have the PATH of a shell).
            foreach (var candidate in new[] { "dotnet" }.Concat(usual))
            {
                token.ThrowIfCancellationRequested();
                if (candidate != "dotnet" && !File.Exists(candidate)) continue;
                if (await HasRuntimeAsync(candidate, token).ConfigureAwait(false)) return candidate;
            }
            // Nothing found with the runtime: the one on the PATH then, and the server says what is missing.
            return "dotnet";
        }

        /// <summary>The same question "is there a .NET 10 runtime" for the hot reload command, without throwing.</summary>
        public static async Task<bool> HasRuntimeAsync(string dotnet, CancellationToken token)
        {
            try
            {
                return await Task.Run(() =>
                {
                    try
                    {
                        var info = new ProcessStartInfo
                        {
                            FileName = dotnet,
                            Arguments = "--list-runtimes",
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            RedirectStandardOutput = true,
                            RedirectStandardError = true,
                        };
                        using (var process = Process.Start(info))
                        {
                            if (process == null) return false;
                            var output = process.StandardOutput.ReadToEnd();
                            if (!process.WaitForExit(10000))
                            {
                                try { process.Kill(); } catch { }
                                return false;
                            }
                            return Regex.Matches(output, @"^Microsoft\.NETCore\.App (\d+)\.", RegexOptions.Multiline)
                                .Cast<Match>()
                                .Any(match => int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) >= RuntimeMajor);
                        }
                    }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException || ex is IOException)
                    {
                        return false;
                    }
                }, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
        }
    }
}
