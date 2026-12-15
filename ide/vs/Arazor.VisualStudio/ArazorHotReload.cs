using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;

namespace Arazor.VisualStudio
{
    /// <summary>
    /// The "Run with Hot Reload" command: which project to run, and starting <c>dotnet watch run</c> for it in
    /// the terminal. The projects worth running are those that can be (an executable, as the project file says)
    /// and have markup, preferring the ones that are both; the active file's project comes first, then the
    /// project selected in Solution Explorer, then the startup project, then the only candidate.
    /// </summary>
    internal static class ArazorHotReload
    {
        private static readonly Regex Executable = new Regex(@"<OutputType>\s*(Exe|WinExe)\s*</OutputType>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private sealed class Candidate
        {
            public string Path;
            public string Name;
            public int Rank;
        }

        private sealed class Snapshot
        {
            public bool HasSolution;
            public List<Candidate> Projects = new List<Candidate>();
            public string Active;
            public string Selected;
            public string Startup;
        }

        public static async Task RunAsync(ArazorPackage package)
        {
            var dte = await package.GetDteAsync().ConfigureAwait(false);
            if (dte == null)
            {
                await ArazorUi.ShowAsync(package, "Arazor: Visual Studio did not give the solution, so there is no project to run.", true);
                return;
            }

            await package.JoinableTaskFactory.SwitchToMainThreadAsync();
            var snapshot = TakeSnapshot(dte);
            if (!snapshot.HasSolution)
            {
                await ArazorUi.ShowAsync(package, "Arazor: open a solution with a C# project to run with hot reload.");
                return;
            }
            if (snapshot.Projects.Count == 0)
            {
                await ArazorUi.ShowAsync(package, "Arazor: there is no .csproj in the solution to run with hot reload.", true);
                return;
            }
            string active = snapshot.Active;
            string selected = snapshot.Selected;
            string startup = snapshot.Startup;

            var candidates = await Task.Run(() => Rank(snapshot.Projects)).ConfigureAwait(false);
            if (candidates.Count == 0)
            {
                await ArazorUi.ShowAsync(package, "Arazor: the solution has no project that can be run.", true);
                return;
            }

            Candidate chosen = candidates.FirstOrDefault(c => Same(c.Path, active)) ??
                               candidates.FirstOrDefault(c => Same(c.Path, selected)) ??
                               candidates.FirstOrDefault(c => Same(c.Path, startup));
            if (chosen == null && candidates.Count == 1) chosen = candidates[0];
            if (chosen == null)
            {
                var names = string.Join(", ", candidates.Take(8).Select(c => c.Name));
                if (candidates.Count > 8) names += ", ...";
                await ArazorUi.ShowAsync(package,
                    "Arazor: several projects can be run (" + names + "). Select the one to run in Solution Explorer, or open one of its .arazor files, then run the command again.", true);
                return;
            }

            var settings = ArazorSettings.Current;
            var dotnet = await ArazorDotnet.FindAsync(settings.DotnetPath, CancellationToken.None).ConfigureAwait(false);
            ArazorLog.Write("extension.log", "hot reload for " + chosen.Path + " with " + dotnet);
            if (!await ArazorTerminal.StartHotReloadAsync(dotnet, chosen.Path, chosen.Name, CancellationToken.None).ConfigureAwait(false))
            {
                await ArazorUi.ShowAsync(package, "Arazor: the hot reload for " + chosen.Name + " could not be started. The dotnet path in Tools > Options > Arazor may be wrong: " + dotnet, true);
            }
        }

        private static Snapshot TakeSnapshot(DTE2 dte)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var snapshot = new Snapshot();
            if (dte.Solution == null || string.IsNullOrEmpty(dte.Solution.FullName)) return snapshot;
            snapshot.HasSolution = true;
            var projects = Projects(dte.Solution);
            snapshot.Active = ActiveProjectPath(dte);
            snapshot.Selected = SelectedProjectPath(dte);
            snapshot.Startup = StartupProjectPath(dte, projects);
            foreach (var project in projects)
            {
                try
                {
                    string file = project.FullName;
                    if (string.IsNullOrEmpty(file)) continue;
                    snapshot.Projects.Add(new Candidate
                    {
                        Path = file,
                        Name = string.IsNullOrEmpty(project.Name) ? Path.GetFileNameWithoutExtension(file) : project.Name,
                    });
                }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException) { }
            }
            return snapshot;
        }

        private static List<Project> Projects(Solution solution)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var result = new List<Project>();
            try
            {
                AddProjects(solution.Projects, result);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException || ex is NotSupportedException)
            {
                ArazorLog.Write("extension.log", "hot reload could not list the projects: " + ex.Message);
            }
            return result;
        }

        private static void AddProjects(Projects projects, List<Project> result)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (projects == null) return;
            foreach (Project project in projects)
            {
                AddProject(project, result);
            }
        }

        private static void AddProject(Project project, List<Project> result)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (project == null) return;
            string fullName = null;
            try { fullName = project.FullName; }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException) { return; }
            if (!string.IsNullOrEmpty(fullName) && fullName.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                result.Add(project);
                return;
            }
            // A solution folder (or anything that is not a C# project of its own): look inside it.
            try
            {
                if (project.ProjectItems == null) return;
                foreach (ProjectItem item in project.ProjectItems)
                {
                    try
                    {
                        if (item?.SubProject != null) AddProject(item.SubProject, result);
                    }
                    catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException) { }
                }
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException) { }
        }

        private static List<Candidate> Rank(List<Candidate> inputs)
        {
            var candidates = new List<Candidate>();
            foreach (var project in inputs)
            {
                string file = project.Path;
                var folder = Path.GetDirectoryName(file);
                if (string.IsNullOrEmpty(folder)) continue;
                bool executable = false;
                try { executable = Executable.IsMatch(File.ReadAllText(file)); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException) { }
                bool markup = false;
                try
                {
                    markup = Directory.EnumerateFiles(folder, "*.arazor", SearchOption.AllDirectories)
                        .Any(f => !InsideGeneratedFolder(folder, f));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException) { }
                candidates.Add(new Candidate { Path = file, Name = project.Name, Rank = (executable ? 2 : 0) + (markup ? 1 : 0) });
            }
            int best = candidates.Count == 0 ? -1 : candidates.Max(c => c.Rank);
            return candidates.Where(c => c.Rank == best).OrderBy(c => c.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static bool InsideGeneratedFolder(string projectFolder, string file)
        {
            var relative = file.Substring(projectFolder.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (var part in relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (part == "bin" || part == "obj" || part == "node_modules" || part == ".git" || part == ".vs") return true;
            }
            return false;
        }

        private static string ActiveProjectPath(DTE2 dte)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                var item = dte.ActiveDocument?.ProjectItem;
                var project = item?.ContainingProject;
                return project?.FullName;
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException)
            {
                return null;
            }
        }

        private static string SelectedProjectPath(DTE2 dte)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                var selected = dte.ToolWindows?.SolutionExplorer?.SelectedItems;
                if (selected is Array array)
                {
                    foreach (var entry in array)
                    {
                        if (!(entry is UIHierarchyItem item)) continue;
                        object value = item.Object;
                        var project = value as Project ?? (value as ProjectItem)?.ContainingProject;
                        var path = project?.FullName;
                        if (!string.IsNullOrEmpty(path)) return path;
                    }
                }
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException)
            {
            }
            return null;
        }

        private static string StartupProjectPath(DTE2 dte, List<Project> projects)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                var startup = dte.Solution?.SolutionBuild?.StartupProjects as Array;
                if (startup == null || startup.Length == 0) return null;
                var unique = startup.GetValue(0) as string;
                if (string.IsNullOrEmpty(unique)) return null;
                foreach (var project in projects)
                {
                    if (string.Equals(project.UniqueName, unique, StringComparison.OrdinalIgnoreCase)) return project.FullName;
                }
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException)
            {
            }
            return null;
        }

        private static bool Same(string first, string second) =>
            !string.IsNullOrEmpty(first) && !string.IsNullOrEmpty(second) && string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
    }
}
