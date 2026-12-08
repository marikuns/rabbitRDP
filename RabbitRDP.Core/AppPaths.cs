namespace RabbitRDP;

/// <summary>
/// Resolves the user configuration location. Every platform uses the per-user
/// application-data directory; a legacy portable config.json next to the
/// executable is migrated on first launch.
/// </summary>
public static class AppPaths
{
    public static string ExampleConfigPath =>
        Path.Combine(AppContext.BaseDirectory, "config.example.json");

    public static string LegacyConfigPath =>
        Path.Combine(AppContext.BaseDirectory, "config.json");

    /// <summary>Final config path for the current platform.</summary>
    public static string ConfigPath
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root))
                return LegacyConfigPath;

            return Path.Combine(root, "rabbitRDP", "config.json");
        }
    }

    /// <summary>
    /// Returns the config path after migrating a legacy portable config into the
    /// per-user application-data directory. Existing target configs always win.
    /// </summary>
    public static string ResolveConfigPath()
    {
        var target = ConfigPath;
        if (string.Equals(target, LegacyConfigPath, StringComparison.Ordinal))
        {
            EnsureExampleCopy(target, ExampleConfigPath);
            return target;
        }

        return ResolveConfigPath(target, LegacyConfigPath, ExampleConfigPath);
    }

    public static string ResolveConfigPath(
        string targetPath, string legacyPath, string examplePath)
    {
        var directory = Path.GetDirectoryName(targetPath);
        if (string.IsNullOrEmpty(directory))
            return targetPath;

        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (Exception exception)
        {
            Log.WriteRaw("WARN",
                $"config: cannot create '{directory}': {exception.Message}");
            return legacyPath;
        }

        if (!File.Exists(targetPath))
        {
            if (File.Exists(legacyPath))
            {
                if (TryCopy(legacyPath, targetPath))
                {
                    TryDelete(legacyPath);
                    Log.WriteRaw("INFO",
                        $"config: migrated '{legacyPath}' to '{targetPath}'");
                }
                else
                {
                    Log.WriteRaw("WARN",
                        $"config: migration to '{targetPath}' failed; staying portable");
                    return legacyPath;
                }
            }
            else
            {
                EnsureExampleCopy(targetPath, examplePath);
            }
        }

        return targetPath;
    }

    private static void EnsureExampleCopy(string targetPath, string examplePath)
    {
        if (File.Exists(targetPath) || !File.Exists(examplePath))
            return;

        try
        {
            var directory = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            File.Copy(examplePath, targetPath);
        }
        catch (Exception exception)
        {
            Log.WriteRaw("WARN",
                $"config: cannot create '{targetPath}': {exception.Message}");
        }
    }

    private static bool TryCopy(string source, string destination)
    {
        try
        {
            File.Copy(source, destination, overwrite: false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // The target config is already authoritative; a read-only legacy
            // file can stay in place.
        }
    }
}
