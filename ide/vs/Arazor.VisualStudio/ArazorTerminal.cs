using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Shell;

namespace Arazor.VisualStudio
{
    /// <summary>
    /// Runs <c>dotnet watch run</c> for the hot reload command. Visual Studio 2026 exposes its own terminal
    /// through Microsoft.VisualStudio.Terminal.dll, which has no NuGet package: the types are found by reflection
    /// and called through it. Where that is not there (Visual Studio 2022, or a failure), an ordinary console
    /// window runs the same command. The terminal stays interactive either way, which dotnet watch needs.
    /// </summary>
    internal static class ArazorTerminal
    {
        private const string TerminalAssemblyName = "Microsoft.VisualStudio.Terminal.dll";
        private const string TerminalAssemblyPath = @"CommonExtensions\Microsoft\Terminal";

        private static readonly object Gate = new object();
        private static readonly Dictionary<string, Guid> Terminals = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Process> Consoles = new Dictionary<string, Process>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Assembly> Loaded = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Starts the hot reload for a project, or brings the terminal already running it to the front.</summary>
        public static async Task<bool> StartHotReloadAsync(string dotnet, string projectPath, string projectName, CancellationToken token)
        {
            if (await FocusTerminalAsync(projectPath, token).ConfigureAwait(false)) return true;
            if (FocusConsole(projectPath)) return true;
            if (await StartInTerminalAsync(dotnet, projectPath, projectName, token).ConfigureAwait(false)) return true;
            if (token.IsCancellationRequested) return false;
            return StartConsole(dotnet, projectPath);
        }

        // --- Visual Studio's own terminal ---

        private static async Task<bool> FocusTerminalAsync(string projectPath, CancellationToken token)
        {
            Guid guid;
            lock (Gate)
            {
                if (!Terminals.TryGetValue(projectPath, out guid)) return false;
            }
            try
            {
                var service = await GetTerminalServiceAsync(token).ConfigureAwait(false);
                var serviceType = FindType("Microsoft.VisualStudio.Terminal.ITerminalService");
                if (service == null || serviceType == null) return false;
                var show = PickMethod(serviceType, "ShowAsync", m => m.GetParameters().Length == 2 &&
                    m.GetParameters()[0].ParameterType == typeof(Guid));
                if (show == null) return false;
                await UnwrapAsync(show.Invoke(service, new object[] { guid, token })).ConfigureAwait(false);
                return true;
            }
            catch (Exception ex)
            {
                lock (Gate) Terminals.Remove(projectPath);
                ArazorLog.Write("extension.log", "hot reload: the previous terminal could not be shown: " + ex.Message);
                return false;
            }
        }

        private static async Task<bool> StartInTerminalAsync(string dotnet, string projectPath, string projectName, CancellationToken token)
        {
            try
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(token);
                var serviceType = FindType("Microsoft.VisualStudio.Terminal.ITerminalService");
                var windowOptionsType = FindType("Microsoft.VisualStudio.Terminal.TerminalWindowOptions");
                var profileType = FindType("Microsoft.VisualStudio.Terminal.ProfileConfig");
                if (serviceType == null || profileType == null || windowOptionsType == null)
                {
                    ArazorLog.Write("extension.log", "hot reload: this Visual Studio has no terminal service the extension can reach; using a console window");
                    return false;
                }

                var service = await GetTerminalServiceAsync(token).ConfigureAwait(false);
                if (service == null)
                {
                    ArazorLog.Write("extension.log", "hot reload: the terminal service is not available; using a console window");
                    return false;
                }

                var comSpec = Environment.GetEnvironmentVariable("ComSpec");
                if (string.IsNullOrEmpty(comSpec)) comSpec = "cmd.exe";
                var commandLine = "watch run --project " + Quote(projectPath);
                // The doubled outer quotes are what cmd /K needs when both the executable and an argument are quoted.
                var args = "/K \"" + Quote(dotnet) + " " + commandLine + "\"";
                var constructor = profileType.GetConstructors().FirstOrDefault(c => c.GetParameters().Length == 4);
                var profile = constructor?.Invoke(new object[] { "Arazor Hot Reload", comSpec, args, false });
                if (profile == null)
                {
                    ArazorLog.Write("extension.log", "hot reload: the terminal profile type has an unexpected shape; using a console window");
                    return false;
                }

                var create = PickMethod(serviceType, "CreateTerminalWindowAsync", m =>
                {
                    var p = m.GetParameters();
                    return p.Length == 2 && p[0].ParameterType == typeof(CancellationToken) && windowOptionsType.IsAssignableFrom(p[1].ParameterType);
                });
                if (create == null)
                {
                    ArazorLog.Write("extension.log", "hot reload: the terminal service has no CreateTerminalWindowAsync; using a console window");
                    return false;
                }

                try
                {
                    PickMethod(serviceType, "AddCachedProfile", m => m.GetParameters().Length == 1)?.Invoke(service, new[] { profile });
                    var options = Activator.CreateInstance(windowOptionsType);
                    Set(options, "Name", "Arazor Hot Reload: " + projectName);
                    Set(options, "WorkingDirectory", Path.GetDirectoryName(projectPath));
                    Set(options, "Profile", profile);
                    Set(options, "Focus", true);
                    var answer = await UnwrapAsync(create.Invoke(service, new object[] { token, options })).ConfigureAwait(true);
                    if (!(answer is Guid guid) || guid == Guid.Empty)
                    {
                        ArazorLog.Write("extension.log", "hot reload: the terminal service gave no terminal; using a console window");
                        return false;
                    }
                    lock (Gate) Terminals[projectPath] = guid;
                    ArazorLog.Write("extension.log", "hot reload: " + projectName + " runs in a Visual Studio terminal (" + guid + ")");
                    return true;
                }
                finally
                {
                    try { PickMethod(serviceType, "RemoveCachedProfile", m => m.GetParameters().Length == 1)?.Invoke(service, new[] { profile }); }
                    catch (Exception ex) when (ex is TargetInvocationException || ex is InvalidOperationException) { }
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException || ex is TargetInvocationException ||
                                       ex is InvalidOperationException || ex is ArgumentException ||
                                       ex is MissingMethodException || ex is System.Runtime.InteropServices.COMException)
            {
                ArazorLog.Write("extension.log", "hot reload: the Visual Studio terminal could not start (" + ex.GetType().Name + ": " + ex.Message + "); using a console window");
                return false;
            }
        }

        private static async Task<object> GetTerminalServiceAsync(CancellationToken token)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(token);
            var markerType = FindType("Microsoft.VisualStudio.Terminal.SVsTerminalService");
            var vsServiceType = FindType("Microsoft.VisualStudio.Terminal.IVsTerminalService");
            if (markerType == null || vsServiceType == null) return null;
            var service = await AsyncServiceProvider.GlobalProvider.GetServiceAsync(markerType).ConfigureAwait(true);
            if (service == null) return null;
            token.ThrowIfCancellationRequested();
            var create = PickMethod(vsServiceType, "CreateTerminalService", m => m.GetParameters().Length == 0);
            return create?.Invoke(service, null);
        }

        // --- the console window that is the fallback ---

        private static bool FocusConsole(string projectPath)
        {
            lock (Gate)
            {
                if (!Consoles.TryGetValue(projectPath, out var process)) return false;
                try
                {
                    if (process.HasExited)
                    {
                        Consoles.Remove(projectPath);
                        return false;
                    }
                    process.Refresh();
                    var handle = process.MainWindowHandle;
                    if (handle == IntPtr.Zero) return true;
                    ShowWindow(handle, 9 /* SW_RESTORE */);
                    SetForegroundWindow(handle);
                    return true;
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
                {
                    Consoles.Remove(projectPath);
                    return false;
                }
            }
        }

        private static bool StartConsole(string dotnet, string projectPath)
        {
            try
            {
                var command = Quote(dotnet) + " watch run --project " + Quote(projectPath);
                var info = new ProcessStartInfo
                {
                    FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
                    Arguments = "/K \"" + command + "\"",
                    WorkingDirectory = Path.GetDirectoryName(projectPath) ?? Environment.CurrentDirectory,
                    UseShellExecute = true,
                    CreateNoWindow = false,
                };
                var process = Process.Start(info);
                if (process == null) return false;
                lock (Gate) Consoles[projectPath] = process;
                ArazorLog.Write("extension.log", "hot reload: " + Path.GetFileNameWithoutExtension(projectPath) + " runs in a console window");
                return true;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException || ex is IOException)
            {
                ArazorLog.Write("extension.log", "hot reload: the console window could not be started: " + ex.Message);
                return false;
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        // --- reflection ---

        private static Type FindType(string fullName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { var type = assembly.GetType(fullName, false); if (type != null) return type; }
                catch { }
            }
            try
            {
                var ide = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule?.FileName);
                if (string.IsNullOrEmpty(ide)) return null;
                var path = Path.Combine(ide, TerminalAssemblyPath, TerminalAssemblyName);
                if (!File.Exists(path)) return null;
                if (!Loaded.TryGetValue(path, out var loaded))
                {
                    loaded = Assembly.LoadFrom(path);
                    Loaded[path] = loaded;
                }
                return loaded.GetType(fullName, false);
            }
            catch { return null; }
        }

        private static MethodInfo PickMethod(Type type, string name, Func<MethodInfo, bool> where)
        {
            return type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                .Where(m => m.Name == name && where(m))
                .OrderBy(m => m.GetParameters().Length)
                .FirstOrDefault();
        }

        private static void Set(object target, string property, object value)
        {
            var info = target?.GetType().GetProperty(property, BindingFlags.Public | BindingFlags.Instance);
            if (info != null && info.CanWrite) info.SetValue(target, value);
        }

        private static async Task<object> UnwrapAsync(object returned)
        {
            if (returned == null) return null;
            var type = returned.GetType();
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ValueTask<>))
            {
                returned = type.GetMethod("AsTask")?.Invoke(returned, null);
                if (returned == null) return null;
                type = returned.GetType();
            }
            if (returned is Task task)
            {
                await task.ConfigureAwait(true);
                var result = task.GetType().GetProperty("Result");
                return result != null && result.PropertyType != typeof(void) ? result.GetValue(task) : null;
            }
            return returned;
        }

        private static string Quote(string value) => "\"" + value + "\"";
    }
}
