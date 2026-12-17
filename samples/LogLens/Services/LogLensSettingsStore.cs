using System.Text;
using System.Text.Json;

namespace LogLens.Services;

public sealed class LogLensSettings
{
    public int Version { get; set; } = 1;
    public bool Follow { get; set; } = true;
    public List<string> RecentFiles { get; set; } = new();
}

public sealed class LogLensSettingsStore
{
    public const int CurrentVersion = 1;
    public const string SettingsPathEnvironmentVariable = "LOGLENS_SETTINGS";

    public LogLensSettingsStore(string? filePath = null)
    {
        FilePath = ResolvePath(filePath);
    }

    public string FilePath { get; }

    public LogLensSettings Load()
    {
        if (!File.Exists(FilePath)) return new LogLensSettings();
        try
        {
            using var stream = File.OpenRead(FilePath);
            var settings = JsonSerializer.Deserialize(stream, SettingsJsonContext.Default.LogLensSettings);
            if (settings == null || settings.Version != CurrentVersion) return new LogLensSettings();
            settings.RecentFiles = Normalize(settings.RecentFiles);
            return settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new LogLensSettings();
        }
    }

    public void Save(LogLensSettings settings)
    {
        try
        {
            settings.Version = CurrentVersion;
            settings.RecentFiles = Normalize(settings.RecentFiles);
            var json = JsonSerializer.Serialize(settings, SettingsJsonContext.Default.LogLensSettings);
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, json, new UTF8Encoding(false));
                File.Move(temp, FilePath, overwrite: true);
            }
            finally
            {
                try
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Settings are a convenience. Failing to save them must not interrupt log viewing.
        }
    }

    private static List<string> Normalize(IEnumerable<string>? paths)
    {
        var result = new List<string>();
        if (paths == null) return result;
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            if (result.Any(existing => SamePath(existing, path))) continue;
            result.Add(path);
            if (result.Count == 10) break;
        }
        return result;
    }

    private static bool SamePath(string left, string right)
        => string.Equals(
            left, right,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string ResolvePath(string? filePath)
    {
        if (!string.IsNullOrWhiteSpace(filePath)) return Path.GetFullPath(filePath);
        var fromEnvironment = Environment.GetEnvironmentVariable(SettingsPathEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment)) return Path.GetFullPath(fromEnvironment);
        var baseDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(baseDirectory)) baseDirectory = AppContext.BaseDirectory;
        return Path.Combine(baseDirectory, "LogLens", "settings.json");
    }
}
