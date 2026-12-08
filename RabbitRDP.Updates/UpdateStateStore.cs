using System.Text.Json;
using System.Text.Json.Serialization;

namespace RabbitRDP.Updates;

public sealed class UpdateState
{
    public string? ETag { get; set; }
    public DateTimeOffset? LastCheckUtc { get; set; }
    public string? ReadyVersion { get; set; }
    public string? ReadySourcePath { get; set; }
    public bool ReadyIsFile { get; set; }
    public string? ReadySha256 { get; set; }
    public string? ReadyPlatform { get; set; }
    public string? ReadyAssetName { get; set; }
}

/// <summary>
/// Persists the update ETag and the prepared package metadata under the
/// per-user data directory (next to the license store).
/// </summary>
public sealed class UpdateStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };

    public UpdateStateStore(string? baseDirectory = null)
    {
        DataDirectory = string.IsNullOrWhiteSpace(baseDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RabbitRDP")
            : baseDirectory;
        UpdateDirectory = Path.Combine(DataDirectory, "update");
        DownloadDirectory = Path.Combine(UpdateDirectory, "download");
        StagingDirectory = Path.Combine(UpdateDirectory, "staging");
    }

    public string DataDirectory { get; }
    public string UpdateDirectory { get; }
    public string DownloadDirectory { get; }
    public string StagingDirectory { get; }
    public string StatePath => Path.Combine(UpdateDirectory, "state.json");

    public UpdateState Load()
    {
        try
        {
            if (!File.Exists(StatePath))
                return new UpdateState();

            var json = File.ReadAllText(StatePath);
            return JsonSerializer.Deserialize<UpdateState>(json, JsonOptions) ?? new UpdateState();
        }
        catch
        {
            return new UpdateState();
        }
    }

    public void Save(UpdateState state)
    {
        Directory.CreateDirectory(UpdateDirectory);
        var json = JsonSerializer.Serialize(state, JsonOptions);
        var temp = StatePath + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, StatePath, overwrite: true);
    }

    public string DownloadPath(string assetName) =>
        Path.Combine(DownloadDirectory, SanitizeFileName(assetName));

    public string PrepareStaging(string version)
    {
        Directory.CreateDirectory(StagingDirectory);
        var safeVersion = SanitizeFileName(version);
        var target = Path.Combine(StagingDirectory, safeVersion);
        if (Directory.Exists(target))
            Directory.Delete(target, recursive: true);
        Directory.CreateDirectory(target);
        return target;
    }

    /// <summary>Removes leftover staging directories and interrupted downloads.</summary>
    public void Cleanup(string? keepStagingPath = null)
    {
        try
        {
            if (Directory.Exists(StagingDirectory))
            {
                foreach (var directory in Directory.GetDirectories(StagingDirectory))
                {
                    if (keepStagingPath is not null &&
                        IsSameOrChild(directory, keepStagingPath))
                    {
                        continue;
                    }
                    TryDeleteDirectory(directory);
                }
            }

            if (Directory.Exists(DownloadDirectory))
            {
                foreach (var file in Directory.GetFiles(DownloadDirectory, "*.part"))
                    TryDeleteFile(file);
            }
        }
        catch
        {
            // Best effort; a damaged cache never blocks the client.
        }
    }

    public bool IsUnderUpdateDirectory(string path)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            var root = Path.GetFullPath(UpdateDirectory);
            return IsSameOrChild(root, fullPath);
        }
        catch
        {
            return false;
        }
    }

    public static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = value.Select(ch => invalid.Contains(ch) || ch is '/' or '\\' ? '_' : ch).ToArray();
        var result = new string(chars).Trim();
        return result.Length == 0 ? "update" : result;
    }

    private static bool IsSameOrChild(string root, string candidate)
    {
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var normalizedRoot = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedCandidate = Path.GetFullPath(candidate)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(normalizedCandidate, normalizedRoot, comparison) ||
               normalizedCandidate.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, comparison);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best effort.
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best effort.
        }
    }
}
