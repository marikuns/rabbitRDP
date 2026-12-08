using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace RabbitRDP.Updates;

/// <summary>
/// Checks GitHub releases, downloads a package only when asked, verifies it and
/// leaves it staged for the platform-specific installer.
/// </summary>
public sealed class UpdateService
{
    private readonly UpdateOptions _options;
    private readonly IReleaseClient _releaseClient;
    private readonly UpdateStateStore _store;
    private readonly HttpClient _downloadClient;
    private readonly SemanticVersion _currentVersion;
    private readonly SemaphoreSlim _checkGate = new(1, 1);
    private readonly object _snapshotLock = new();

    private UpdateSnapshot _snapshot = UpdateSnapshot.Hidden;
    private ReleaseInfo? _latestRelease;
    private ReleaseAsset? _latestAsset;
    private CancellationTokenSource? _downloadCancellation;
    private int _downloading;
    private ReadyPackage? _readyPackage;

    public UpdateService(
        UpdateOptions options,
        IReleaseClient releaseClient,
        UpdateStateStore store,
        HttpClient downloadClient)
    {
        _options = options;
        _releaseClient = releaseClient;
        _store = store;
        _downloadClient = downloadClient;
        _currentVersion = SemanticVersion.FromVersion(options.CurrentVersion);

        var state = _store.Load();
        _readyPackage = TryLoadReady(state);
        _store.Cleanup(_readyPackage?.SourcePath);
        if (_readyPackage is not null)
            _snapshot = new UpdateSnapshot(UpdatePhase.Ready, _readyPackage.Version);
    }

    public string DataDirectory => _store.DataDirectory;
    public string UpdateDirectory => _store.UpdateDirectory;
    public UpdateSnapshot Snapshot
    {
        get
        {
            lock (_snapshotLock)
                return _snapshot;
        }
    }

    public ReadyPackage? CurrentReadyPackage
    {
        get
        {
            lock (_snapshotLock)
                return _readyPackage;
        }
    }

    public bool HasPendingRelease => _latestRelease is not null && _latestAsset is not null;

    public event Action<UpdateSnapshot>? Changed;

    public static UpdateService Create(UpdateOptions options)
    {
        var apiClient = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            ConnectTimeout = TimeSpan.FromSeconds(15),
        })
        {
            Timeout = TimeSpan.FromSeconds(30),
        };

        var downloadClient = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            ConnectTimeout = TimeSpan.FromSeconds(15),
        })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

        var releaseClient = new GitHubReleaseClient(apiClient, options);
        var store = new UpdateStateStore(options.DataDirectory);
        return new UpdateService(options, releaseClient, store, downloadClient);
    }

    public async Task<UpdateSnapshot> CheckAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _downloading) == 1)
            return Snapshot;

        if (!await _checkGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            return Snapshot;

        try
        {
            var state = _store.Load();
            var current = Snapshot;
            if (current.Phase is UpdatePhase.Idle or UpdatePhase.UpToDate or UpdatePhase.Checking)
                Set(new UpdateSnapshot(UpdatePhase.Checking, current.Version));

            // A cached ETag is useful only when the release details are already in
            // memory. On the first check after a restart always fetch the body so a
            // 304 cannot hide an available update.
            var etag = _latestRelease is not null || _readyPackage is not null
                ? state.ETag
                : null;
            var result = await _releaseClient.GetLatestAsync(etag, cancellationToken)
                .ConfigureAwait(false);

            state.ETag = result.ETag ?? state.ETag;
            state.LastCheckUtc = DateTimeOffset.UtcNow;

            switch (result.Kind)
            {
                case ReleaseCheckKind.NotModified:
                    SaveStateQuiet(state);
                    RestoreReadyOrUpToDate();
                    return Snapshot;

                case ReleaseCheckKind.NoRelease:
                    SaveStateQuiet(state);
                    ClearPendingRelease();
                    RestoreReadyOrUpToDate();
                    return Snapshot;

                case ReleaseCheckKind.RateLimited:
                case ReleaseCheckKind.Error:
                    SaveStateQuiet(state);
                    _options.Log?.Invoke($"check skipped: {result.Error}");
                    RestoreReadyOrIdle();
                    return Snapshot;

                case ReleaseCheckKind.Found when result.Release is not null:
                    SaveStateQuiet(state);
                    var release = result.Release;
                    var baseline = _readyPackage is not null &&
                                   SemanticVersion.TryParse(_readyPackage.Version, out var readyVersion)
                        ? readyVersion
                        : _currentVersion;
                    if (release.Version <= baseline)
                    {
                        _options.Log?.Invoke($"latest release {release.VersionText} is not newer");
                        ClearPendingRelease();
                        RestoreReadyOrUpToDate();
                        return Snapshot;
                    }

                    var asset = UpdateAssetSelector.Select(release, _options.Platform);
                    if (asset is null)
                    {
                        _options.Log?.Invoke(
                            $"release {release.VersionText} has no asset for {_options.Platform}");
                        ClearPendingRelease();
                        RestoreReadyOrUpToDate();
                        return Snapshot;
                    }

                    if (asset.Sha256 is null)
                    {
                        _options.Log?.Invoke(
                            $"release {release.VersionText} asset {asset.Name} has no SHA-256 digest");
                        ClearPendingRelease();
                        RestoreReadyOrUpToDate();
                        return Snapshot;
                    }

                    if (_readyPackage is not null &&
                        string.Equals(_readyPackage.Version, release.VersionText, StringComparison.Ordinal))
                    {
                        Set(new UpdateSnapshot(UpdatePhase.Ready, _readyPackage.Version,
                            ReleaseUrl: release.HtmlUrl.ToString()));
                        return Snapshot;
                    }

                    _latestRelease = release;
                    _latestAsset = asset;
                    _options.Log?.Invoke($"update available: {release.VersionText}");
                    Set(new UpdateSnapshot(UpdatePhase.Available, release.VersionText,
                        ReleaseUrl: release.HtmlUrl.ToString()));
                    return Snapshot;
            }

            RestoreReadyOrIdle();
            return Snapshot;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Snapshot;
        }
        catch (Exception exception)
        {
            _options.Log?.Invoke($"check failed: {exception.Message}");
            RestoreReadyOrIdle();
            return Snapshot;
        }
        finally
        {
            _checkGate.Release();
        }
    }

    public async Task<bool> DownloadAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _downloading, 1) == 1)
            return false;

        if (_latestRelease is null || _latestAsset is null)
        {
            Interlocked.Exchange(ref _downloading, 0);
            if (_readyPackage is not null)
                RestoreReadyOrUpToDate();
            return _readyPackage is not null;
        }

        var release = _latestRelease;
        var asset = _latestAsset;
        if (asset.Size > _options.MaxDownloadBytes)
        {
            Set(new UpdateSnapshot(UpdatePhase.Failed, release.VersionText,
                Error: "The update package is larger than the allowed limit.",
                ReleaseUrl: release.HtmlUrl.ToString()));
            Interlocked.Exchange(ref _downloading, 0);
            return false;
        }

        Directory.CreateDirectory(_store.DownloadDirectory);
        var downloadPath = _store.DownloadPath(asset.Name);
        var partPath = downloadPath + ".part";

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(TimeSpan.FromMinutes(30));
        _downloadCancellation = linked;

        try
        {
            Set(new UpdateSnapshot(UpdatePhase.Downloading, release.VersionText,
                ReleaseUrl: release.HtmlUrl.ToString()));

            _options.Log?.Invoke($"downloading {asset.Name}");
            var actualHash = await DownloadToFileAsync(asset, partPath, linked.Token)
                .ConfigureAwait(false);

            if (asset.Sha256 is null ||
                !string.Equals(asset.Sha256, actualHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"SHA-256 mismatch for {asset.Name}: expected {asset.Sha256 ?? "(missing)"}, got {actualHash}.");
            }

            var staging = _store.PrepareStaging(release.VersionText);
            string sourcePath;
            var isFile = false;

            if (_options.Platform == UpdatePlatform.LinuxX64AppImage)
            {
                sourcePath = Path.Combine(staging, asset.Name);
                File.Move(partPath, sourcePath, overwrite: true);
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(sourcePath,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                        UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                        UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                }
                isFile = true;
            }
            else
            {
                UpdatePackageExtractor.Extract(
                    partPath, staging, _options.Platform, _options.MaxExtractedBytes);
                sourcePath = UpdatePackageExtractor.FindPayloadRoot(staging, _options.Platform);
                TryDeleteFile(partPath);
            }

            var ready = new ReadyPackage(
                release.VersionText, sourcePath, isFile, _options.Platform, actualHash);

            linked.Token.ThrowIfCancellationRequested();

            var state = _store.Load();
            state.ReadyVersion = ready.Version;
            state.ReadySourcePath = ready.SourcePath;
            state.ReadyIsFile = ready.IsFile;
            state.ReadySha256 = ready.Sha256;
            state.ReadyPlatform = ready.Platform.ToString();
            state.ReadyAssetName = asset.Name;
            _store.Save(state);
            _store.Cleanup(ready.SourcePath);

            lock (_snapshotLock)
                _readyPackage = ready;

            _options.Log?.Invoke($"update {release.VersionText} is ready at {ready.SourcePath}");
            Set(new UpdateSnapshot(UpdatePhase.Ready, release.VersionText,
                ReleaseUrl: release.HtmlUrl.ToString()));
            return true;
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(partPath);
            _options.Log?.Invoke("download cancelled");
            if (_readyPackage is not null)
                RestoreReadyOrUpToDate();
            else if (_latestRelease is not null)
                Set(new UpdateSnapshot(UpdatePhase.Available, _latestRelease.VersionText,
                    ReleaseUrl: _latestRelease.HtmlUrl.ToString()));
            else
                Set(UpdateSnapshot.Hidden);
            return false;
        }
        catch (Exception exception)
        {
            TryDeleteFile(partPath);
            _options.Log?.Invoke($"download failed: {exception.Message}");
            Set(new UpdateSnapshot(UpdatePhase.Failed, release.VersionText,
                Error: exception.Message, ReleaseUrl: release.HtmlUrl.ToString()));
            return false;
        }
        finally
        {
            _downloadCancellation = null;
            linked.Dispose();
            Interlocked.Exchange(ref _downloading, 0);
        }
    }

    public void CancelDownload()
    {
        try
        {
            _downloadCancellation?.Cancel();
        }
        catch
        {
            // Best effort.
        }
    }

    /// <summary>Hides the badge without deleting a prepared package.</summary>
    public void Suspend()
    {
        CancelDownload();
        Set(UpdateSnapshot.Hidden);
    }

    /// <summary>Restores the badge for an already prepared package after re-enabling.</summary>
    public void RestoreReadySnapshot()
    {
        if (_readyPackage is not null)
            Set(new UpdateSnapshot(UpdatePhase.Ready, _readyPackage.Version));
    }

    public void ClearReady()
    {
        CancelDownload();

        ReadyPackage? ready;
        lock (_snapshotLock)
        {
            ready = _readyPackage;
            _readyPackage = null;
        }

        if (ready is not null)
            DeleteReady(ready);

        var state = _store.Load();
        state.ReadyVersion = null;
        state.ReadySourcePath = null;
        state.ReadyIsFile = false;
        state.ReadySha256 = null;
        state.ReadyPlatform = null;
        state.ReadyAssetName = null;
        SaveStateQuiet(state);

        _latestRelease = null;
        _latestAsset = null;
        Set(UpdateSnapshot.Hidden);
    }

    private async Task<string> DownloadToFileAsync(
        ReleaseAsset asset, string partPath, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, asset.DownloadUrl);
        request.Headers.UserAgent.ParseAdd(
            GitHubReleaseClient.BuildUserAgent(_options.CurrentVersion));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));

        using var response = await _downloadClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"Download returned {(int)response.StatusCode} {response.ReasonPhrase}.");
        }

        var total = response.Content.Headers.ContentLength ?? (asset.Size > 0 ? asset.Size : 0);
        if (total > _options.MaxDownloadBytes)
            throw new InvalidDataException("The update package is larger than the allowed limit.");

        using var input = await response.Content.ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        using var output = new FileStream(
            partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        var buffer = new byte[81920];
        long downloaded = 0;
        var lastPercent = -1;
        var version = _latestRelease?.VersionText;
        var releaseUrl = _latestRelease?.HtmlUrl.ToString();

        while (true)
        {
            var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            hash.AppendData(buffer, 0, read);
            downloaded += read;

            var percent = total > 0
                ? Math.Clamp(downloaded * 100.0 / total, 0, 100)
                : 0;
            var rounded = (int)Math.Floor(percent);
            if (rounded > lastPercent)
            {
                lastPercent = rounded;
                Set(new UpdateSnapshot(UpdatePhase.Downloading, version, percent,
                    ReleaseUrl: releaseUrl));
            }
        }

        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private ReadyPackage? TryLoadReady(UpdateState state)
    {
        if (string.IsNullOrWhiteSpace(state.ReadyVersion) ||
            string.IsNullOrWhiteSpace(state.ReadySourcePath) ||
            !SemanticVersion.TryParse(state.ReadyVersion, out var version) ||
            version <= _currentVersion ||
            !_store.IsUnderUpdateDirectory(state.ReadySourcePath) ||
            string.IsNullOrWhiteSpace(state.ReadyPlatform) ||
            !Enum.TryParse<UpdatePlatform>(state.ReadyPlatform, ignoreCase: true, out var platform) ||
            platform != _options.Platform)
        {
            return null;
        }

        if (state.ReadyIsFile)
        {
            if (!File.Exists(state.ReadySourcePath))
                return null;
        }
        else
        {
            if (!Directory.Exists(state.ReadySourcePath))
                return null;
            var executable = platform == UpdatePlatform.WindowsX64 ? "RabbitRDP.exe" : "RabbitRDP";
            if (!File.Exists(Path.Combine(state.ReadySourcePath, executable)))
                return null;
        }

        return new ReadyPackage(
            state.ReadyVersion,
            state.ReadySourcePath,
            state.ReadyIsFile,
            platform,
            state.ReadySha256);
    }

    private void ClearPendingRelease()
    {
        _latestRelease = null;
        _latestAsset = null;
    }

    private void RestoreReadyOrUpToDate() => RestoreKnownState(upToDateWhenEmpty: true);

    private void RestoreReadyOrIdle() => RestoreKnownState(upToDateWhenEmpty: false);

    private void RestoreKnownState(bool upToDateWhenEmpty)
    {
        if (_readyPackage is not null)
        {
            Set(new UpdateSnapshot(UpdatePhase.Ready, _readyPackage.Version));
            return;
        }

        if (_latestRelease is not null && _latestAsset is not null)
        {
            Set(new UpdateSnapshot(UpdatePhase.Available, _latestRelease.VersionText,
                ReleaseUrl: _latestRelease.HtmlUrl.ToString()));
            return;
        }

        Set(upToDateWhenEmpty
            ? new UpdateSnapshot(UpdatePhase.UpToDate)
            : UpdateSnapshot.Hidden);
    }

    private void SaveStateQuiet(UpdateState state)
    {
        try
        {
            _store.Save(state);
        }
        catch (Exception exception)
        {
            _options.Log?.Invoke($"could not save update state: {exception.Message}");
        }
    }

    private void Set(UpdateSnapshot snapshot)
    {
        lock (_snapshotLock)
            _snapshot = snapshot;
        Changed?.Invoke(snapshot);
    }

    private void DeleteReady(ReadyPackage ready)
    {
        try
        {
            if (ready.IsFile)
            {
                if (File.Exists(ready.SourcePath))
                    File.Delete(ready.SourcePath);
            }
            else if (Directory.Exists(ready.SourcePath))
            {
                Directory.Delete(ready.SourcePath, recursive: true);
            }

            var parent = Path.GetDirectoryName(ready.SourcePath);
            if (parent is not null &&
                _store.IsUnderUpdateDirectory(parent) &&
                Directory.Exists(parent) &&
                !string.Equals(parent, _store.UpdateDirectory, StringComparison.OrdinalIgnoreCase))
            {
                Directory.Delete(parent, recursive: true);
            }
        }
        catch
        {
            // Best effort; the next cleanup pass removes leftovers.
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
