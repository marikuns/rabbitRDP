using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using RabbitRDP.Licensing;
using RabbitRDP.Localization;
using RabbitRDP.Updates;
using Rdp.Shared;

namespace RabbitRDP;

/// <summary>
/// Connects the update service to the license, global settings and the desktop
/// lifetime. All UI callbacks are marshalled to the Avalonia UI thread.
/// </summary>
public sealed class UpdateCoordinator : IDisposable
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);

    private readonly AppController _controller;
    private readonly IClassicDesktopStyleApplicationLifetime _lifetime;
    private readonly UpdateService _service;
    private readonly UpdatePlatform _platform;
    private readonly string _installDirectory;
    private readonly string? _appImagePath;
    private readonly string _logPath;
    private readonly Timer _timer;

    private UpdateSnapshot _snapshot;
    private int _checking;
    private bool _started;
    private bool _applying;
    private bool _disposed;

    public UpdateCoordinator(AppController controller, IClassicDesktopStyleApplicationLifetime lifetime)
    {
        _controller = controller;
        _lifetime = lifetime;

        var (platform, installDirectory, appImagePath) = DetectPlatform();
        _platform = platform;
        _installDirectory = installDirectory;
        _appImagePath = appImagePath;

        var version = typeof(UpdateCoordinator).Assembly.GetName().Version ?? new Version(0, 0, 0);
        var options = new UpdateOptions
        {
            CurrentVersion = version,
            Platform = platform,
            ApplicationDirectory = installDirectory,
            AppImagePath = appImagePath,
            Log = message => Log.WriteRaw("INFO", $"update: {message}"),
        };

        _service = UpdateService.Create(options);
        _snapshot = _service.Snapshot;
        _logPath = Path.Combine(_service.DataDirectory, "update", "update.log");
        _service.Changed += OnServiceChanged;
        LicenseRuntime.Changed += OnLicenseChanged;

        _timer = new Timer(_ => _ = CheckAsync(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public UpdateSnapshot Snapshot => _snapshot;
    public string DataDirectory => _service.DataDirectory;
    public event Action? Changed;

    public void Start()
    {
        if (_started)
            return;
        _started = true;
        RefreshEligibility();
    }

    public void RefreshEligibility()
    {
        if (_disposed)
            return;

        if (Dispatcher.UIThread.CheckAccess())
            ApplyEligibility();
        else
            Dispatcher.UIThread.Post(ApplyEligibility);
    }

    private void ApplyEligibility()
    {
        if (_disposed || !_started)
            return;

        if (!Eligible)
        {
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            if (!LicenseRuntime.State.IsPaid)
                _service.ClearReady();
            else
                _service.Suspend();
            Publish(UpdateSnapshot.Hidden);
            return;
        }

        _timer.Change(CheckInterval, CheckInterval);
        _service.RestoreReadySnapshot();
        Publish(_service.Snapshot);

        if (_service.Snapshot.Phase is UpdatePhase.Idle or UpdatePhase.UpToDate &&
            !_service.HasPendingRelease)
        {
            _ = CheckAsync();
        }
    }

    public async Task RequestUpdateAsync(Window? owner)
    {
        if (!Eligible || _disposed)
            return;

        switch (_service.Snapshot.Phase)
        {
            case UpdatePhase.Available:
                if (!UpdateInstaller.CanWrite(_installDirectory))
                {
                    await ShowManualFallbackAsync(owner);
                    return;
                }

                if (await _service.DownloadAsync())
                    await PromptRestartAsync(owner);
                break;

            case UpdatePhase.Ready:
                if (!UpdateInstaller.CanWrite(_installDirectory))
                {
                    await ShowManualFallbackAsync(owner);
                    return;
                }
                await PromptRestartAsync(owner);
                break;

            case UpdatePhase.Failed:
                if (_service.HasPendingRelease)
                {
                    if (!UpdateInstaller.CanWrite(_installDirectory))
                    {
                        await ShowManualFallbackAsync(owner);
                        return;
                    }
                    if (await _service.DownloadAsync())
                        await PromptRestartAsync(owner);
                }
                else
                {
                    await CheckAsync();
                }
                break;

            case UpdatePhase.Idle:
            case UpdatePhase.UpToDate:
                await CheckAsync();
                break;
        }
    }

    public void Shutdown()
    {
        if (_applying || _disposed)
            return;
        if (!Eligible)
            return;

        var ready = _service.CurrentReadyPackage;
        if (ready is null)
            return;

        if (!UpdateInstaller.TryStart(
                ready, _installDirectory, _appImagePath, restart: false, _logPath, out var error))
        {
            Log.WriteRaw("WARN", $"update: install on exit failed: {error}");
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        LicenseRuntime.Changed -= OnLicenseChanged;
        _service.Changed -= OnServiceChanged;
        _service.CancelDownload();
        _timer.Dispose();
    }

    private bool Eligible =>
        _started &&
        !_disposed &&
        _platform != UpdatePlatform.Unsupported &&
        LicenseRuntime.State.IsPaid &&
        _controller.Root.AutoUpdate;

    private async Task CheckAsync()
    {
        if (!Eligible || _disposed)
            return;
        if (Interlocked.Exchange(ref _checking, 1) == 1)
            return;

        try
        {
            await _service.CheckAsync();
        }
        catch (Exception exception)
        {
            Log.WriteRaw("WARN", $"update: check failed: {exception.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _checking, 0);
        }
    }

    private void OnLicenseChanged() => RefreshEligibility();

    private void OnServiceChanged(UpdateSnapshot snapshot)
    {
        if (_disposed)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
                return;
            Publish(Eligible ? snapshot : UpdateSnapshot.Hidden);
        });
    }

    private void Publish(UpdateSnapshot snapshot)
    {
        _snapshot = snapshot;
        Changed?.Invoke();
    }

    private async Task PromptRestartAsync(Window? owner)
    {
        var ready = _service.CurrentReadyPackage;
        var version = _service.Snapshot.Version ?? ready?.Version ?? "";
        var activeSession = _controller.Connected ||
                            _controller.Windows.Any(window => window.IsVisible);

        var message = activeSession
            ? Loc.F("Обновление {0} готово. Перезапуск разорвёт активную RDP-сессию. Перезапустить сейчас?", version)
            : Loc.F("Обновление {0} готово. Перезапустить RabbitRDP сейчас?", version);

        if (!await MessageWindow.AskAsync(owner, "RabbitRDP", message, Loc.T("Перезапустить")))
            return;

        await ApplyAndRestartAsync(owner);
    }

    private async Task ApplyAndRestartAsync(Window? owner)
    {
        if (_applying)
            return;

        var ready = _service.CurrentReadyPackage;
        if (ready is null)
            return;

        _applying = true;
        try
        {
            if (!UpdateInstaller.CanWrite(_installDirectory))
            {
                _applying = false;
                await ShowManualFallbackAsync(owner);
                return;
            }

            _controller.CaptureWindowLayouts();
            _controller.SaveRoot();

            if (!UpdateInstaller.TryStart(
                    ready, _installDirectory, _appImagePath, restart: true, _logPath, out var error))
            {
                _applying = false;
                await MessageWindow.InfoAsync(owner, "RabbitRDP",
                    Loc.F("Не удалось запустить установку обновления: {0}", error));
                return;
            }

            Log.WriteRaw("INFO", $"update: restarting into {ready.Version}");
            _lifetime.Shutdown();
        }
        catch (Exception exception)
        {
            _applying = false;
            Log.WriteRaw("WARN", $"update: restart failed: {exception.Message}");
            await MessageWindow.InfoAsync(owner, "RabbitRDP",
                Loc.F("Не удалось запустить установку обновления: {0}", exception.Message));
        }
    }

    private async Task ShowManualFallbackAsync(Window? owner)
    {
        var url = _service.Snapshot.ReleaseUrl;
        await MessageWindow.InfoAsync(owner, "RabbitRDP", Loc.T(
            "Нет прав на запись в папку программы. Скачайте обновление вручную со страницы релиза."));
        if (!string.IsNullOrWhiteSpace(url))
            SupportLinks.Open(url);
    }

    private static (UpdatePlatform Platform, string InstallDirectory, string? AppImagePath) DetectPlatform()
    {
        var baseDirectory = AppContext.BaseDirectory.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (OperatingSystem.IsWindows())
        {
            var platform = RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? UpdatePlatform.WindowsX64
                : UpdatePlatform.Unsupported;
            return (platform, baseDirectory, null);
        }

        if (OperatingSystem.IsLinux())
        {
            var appImage = Environment.GetEnvironmentVariable("APPIMAGE");
            if (!string.IsNullOrWhiteSpace(appImage))
            {
                try
                {
                    var fullPath = Path.GetFullPath(appImage);
                    if (File.Exists(fullPath))
                    {
                        return (UpdatePlatform.LinuxX64AppImage,
                            Path.GetDirectoryName(fullPath) ?? baseDirectory, fullPath);
                    }
                }
                catch
                {
                    // Fall back to the tar.gz layout.
                }
            }

            var platform = RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? UpdatePlatform.LinuxX64TarGz
                : UpdatePlatform.Unsupported;
            return (platform, baseDirectory, null);
        }

        return (UpdatePlatform.Unsupported, baseDirectory, null);
    }
}
