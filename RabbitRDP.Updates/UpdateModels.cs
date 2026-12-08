namespace RabbitRDP.Updates;

public enum UpdatePlatform
{
    Unsupported,
    WindowsX64,
    LinuxX64TarGz,
    LinuxX64AppImage,
}

public enum UpdatePhase
{
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    Ready,
    Failed,
}

/// <summary>UI-facing state of the update flow.</summary>
public sealed record UpdateSnapshot(
    UpdatePhase Phase,
    string? Version = null,
    double Progress = 0,
    string? Error = null,
    string? ReleaseUrl = null)
{
    public static readonly UpdateSnapshot Hidden = new(UpdatePhase.Idle);

    public bool ShowsBadge => Phase is UpdatePhase.Available
        or UpdatePhase.Downloading
        or UpdatePhase.Ready
        or UpdatePhase.Failed;
}

public sealed record ReleaseAsset(
    string Name,
    Uri DownloadUrl,
    long Size,
    string? Sha256);

public sealed record ReleaseInfo(
    SemanticVersion Version,
    string VersionText,
    string TagName,
    Uri HtmlUrl,
    IReadOnlyList<ReleaseAsset> Assets);

public enum ReleaseCheckKind
{
    Found,
    NotModified,
    NoRelease,
    RateLimited,
    Error,
}

public sealed record ReleaseCheckResult(
    ReleaseCheckKind Kind,
    ReleaseInfo? Release = null,
    string? ETag = null,
    string? Error = null);

/// <summary>A verified package ready to be copied over the application.</summary>
public sealed record ReadyPackage(
    string Version,
    string SourcePath,
    bool IsFile,
    UpdatePlatform Platform,
    string? Sha256);

public interface IReleaseClient
{
    Task<ReleaseCheckResult> GetLatestAsync(string? etag, CancellationToken cancellationToken);
}

public sealed class UpdateOptions
{
    public string Owner { get; init; } = "marikuns";
    public string Repository { get; init; } = "rabbitRDP";
    public Version CurrentVersion { get; init; } = new(0, 0, 0);
    public UpdatePlatform Platform { get; init; } = UpdatePlatform.Unsupported;
    public string? DataDirectory { get; init; }
    public string? ApplicationDirectory { get; init; }
    public string? AppImagePath { get; init; }
    public long MaxDownloadBytes { get; init; } = 512L * 1024 * 1024;
    public long MaxExtractedBytes { get; init; } = 1024L * 1024 * 1024;
    public Action<string>? Log { get; init; }
}
