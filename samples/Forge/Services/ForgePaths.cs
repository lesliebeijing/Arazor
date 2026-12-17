namespace Forge.Services;

public static class ForgePaths
{
    public static string DataDirectory
    {
        get
        {
            if (OperatingSystem.IsMacOS())
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "Library", "Application Support", "Forge");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Forge");
        }
    }

    public static string DefaultStateFile
    {
        get
        {
            var overridden = Environment.GetEnvironmentVariable("FORGE_STATE_FILE");
            return string.IsNullOrWhiteSpace(overridden) ? Path.Combine(DataDirectory, "state.json") : overridden;
        }
    }

    public static string LogDirectory
    {
        get
        {
            var overridden = Environment.GetEnvironmentVariable("FORGE_LOG_DIRECTORY");
            return string.IsNullOrWhiteSpace(overridden) ? Path.Combine(DataDirectory, "logs") : overridden;
        }
    }
}
