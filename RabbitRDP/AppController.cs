using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;
using RabbitRDP.Licensing;
using Rdp.Shared;
using RabbitRDP.Localization;

namespace RabbitRDP;

/// <summary>
/// Owns the session, the monitor windows and the debug preview; supports
/// reconnecting with a new configuration (layout/audio changes need it) and
/// switching between saved connection profiles.
/// </summary>
public sealed class AppController
{
    private readonly string _configPath;

    /// <summary>All saved machines (config.json root).</summary>
    public AppConfig Root { get; }
    /// <summary>Current hotkey snapshot, refreshed when the config is saved.</summary>
    public HotkeyMap Hotkeys { get; private set; }

    /// <summary>The profile currently in use (or to be used on Start).</summary>
    public ConnectionProfile Config { get; private set; }

    public List<MonitorLayout> Monitors { get; private set; } = new();
    internal RdpSession Session { get; private set; } = new();

    private List<MonitorWindow> _windows = new();
    private DebugPreviewWindow? _debugWindow;
    private CertificateWindow? _certificateWindow;
    private WindowSwitcherWindow? _switcherWindow;

    private readonly object _globalHotkeyLock = new();
    private int _activeGlobalHotkeyVk;
    private string? _activeGlobalHotkeyAction;

    public IReadOnlyList<MonitorWindow> Windows => _windows;

    public event Action? ProfilesChanged;
    public event Action? WindowsChanged;
    public event Action? Disconnected;

    private readonly DispatcherTimer _layoutSaveTimer;

    /// <summary>True while tearing down + recreating windows (suppresses "app exit" logic).</summary>
    public volatile bool IsReconnecting;

    /// <summary>
    /// Set after a monitor-layout change that the user postponed: the next
    /// reconnect must restart the session instead of using the soft reconnect
    /// cookie, otherwise the new layout would not be applied.
    /// </summary>
    private bool _pendingFullRestart;

    private static readonly TimeSpan ReconnectCooldown = TimeSpan.FromSeconds(2);
    private DateTime _lastFullReconnectUtc = DateTime.MinValue;
    private DispatcherTimer? _deferredReconnect;
    private ConnectionProfile? _deferredReconnectProfile;

    /// <summary>Pro/VIP auto-reconnect after an unexpected connection loss.</summary>
    public AutoReconnectCoordinator AutoReconnect { get; }
    private readonly DispatcherTimer _autoReconnectTimer;
    private bool _wasConnected;
    private volatile bool _suppressAutoReconnect;

    /// <summary>Debounces local display changes (dock/undock) before a live layout attempt.</summary>
    private DispatcherTimer? _displayDebounce;
    private bool _liveLayoutBusy;
    private Screens? _hookedScreens;

    public AppController(string configPath)
    {
        HotkeyCatalog.IncludeWindowSwitcher = true;
        _configPath = configPath;
        var (root, selected, monitors) = ConfigLoader.Load(configPath);
        Root = root;
        Config = selected ?? new ConnectionProfile();
        Monitors = monitors;
        Hotkeys = HotkeyMap.FromConfig(root);
        Platform.GlobalKeyboardHook.GlobalHotkeyHandler = HandleGlobalHotkey;
        ApplyGlobalHotkey();

        // debounce: moving/resizing windows writes config.json at most ~1/s
        _layoutSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _layoutSaveTimer.Tick += (_, _) =>
        {
            _layoutSaveTimer.Stop();
            CaptureWindowLayouts();
            SaveRoot();
        };

        // dock/undock and resolution changes: recompute an "auto" layout live.
        _displayDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _displayDebounce.Tick += async (_, _) =>
        {
            _displayDebounce!.Stop();
            await ApplyLocalDisplayLayoutAsync();
        };

        AutoReconnect = new AutoReconnectCoordinator(TryAutoReconnectAttempt);
        AutoReconnect.Stopped += OnAutoReconnectStopped;
        _autoReconnectTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _autoReconnectTimer.Tick += (_, _) => AutoReconnect.Tick();
        LicenseRuntime.Changed += OnLicenseChanged;
    }

    private void HookScreens(Window window)
    {
        var screens = window.Screens;
        if (ReferenceEquals(_hookedScreens, screens))
            return;
        if (_hookedScreens is not null)
            _hookedScreens.Changed -= OnScreensChanged;
        _hookedScreens = screens;
        screens.Changed += OnScreensChanged;
    }

    private void OnScreensChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _displayDebounce?.Stop();
            _displayDebounce?.Start();
        });
    }

    public bool Connected => Session.IsConnected;

    public void SaveRoot()
    {
        try
        {
            ConfigLoader.Save(_configPath, Root);
            Hotkeys = HotkeyMap.FromConfig(Root);
            ApplyGlobalHotkey();
            Log.WriteRaw("INFO", $"config saved: {_configPath}");
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"config save failed: {ex.Message}");
        }
    }

    public void SaveConfig()
    {
        try
        {
            ConfigLoader.Upsert(Root, Config);
            ConfigLoader.Save(_configPath, Root);
            Log.WriteRaw("INFO", $"config saved: {_configPath}");
            ProfilesChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"config save failed: {ex.Message}");
        }
    }

    public void SetActive(ConnectionProfile profile)
    {
        Config = profile;
        SaveConfig();
    }

    public void NotifyProfilesChanged() => ProfilesChanged?.Invoke();

    /// <summary>Live settings (no reconnect needed): fit mode, overlay, debug preview.</summary>
    public void ApplyLive(ConnectionProfile cfg)
    {
        var stretch = string.Equals(cfg.FitMode, "stretch", StringComparison.OrdinalIgnoreCase);
        var borderColor = ConfigLoader.ParseColor(cfg.BorderColor, RgbColor.FromArgb(0xFFFF3B30));
        foreach (var w in _windows.Where(w => w.IsWindowShown))
        {
            w.SetFitMode(stretch);
            w.SetOverlay(cfg.BorderOverlay, borderColor, cfg.BorderThickness, cfg.WatermarkText);
            w.SetRemoteCursor(cfg.RemoteCursor);
            w.SetRendering(cfg.MaxFps, cfg.ScalingQuality);
        }
        Config.FitMode = stretch ? "stretch" : "contain";
        Config.BorderOverlay = cfg.BorderOverlay;
        Config.BorderColor = cfg.BorderColor;
        Config.BorderThickness = cfg.BorderThickness;
        Config.WatermarkText = cfg.WatermarkText;
        if (_debugWindow is { IsVisible: true })
            _debugWindow.IsVisible = Root.DebugPreview;
    }

    /// <summary>
    /// Inserts or replaces a profile and persists the configuration. The active
    /// profile also updates the live client-side settings.
    /// </summary>
    public void ApplyProfile(ConnectionProfile profile, bool makeActive)
    {
        ConfigLoader.Upsert(Root, profile, makeLast: makeActive);
        if (makeActive)
        {
            Config = profile;
            ApplyLive(profile);
        }
        SaveRoot();
        NotifyProfilesChanged();
    }

    /// <summary>Connects to a (possibly other) saved machine.</summary>
    public void Connect(ConnectionProfile profile)
    {
        ConfigLoader.Upsert(Root, profile);
        Config = profile;
        Log.WriteRaw("INFO",
            $"connect: '{ConfigLoader.DisplayName(profile)}' ({profile.Host}:{profile.Port})");
        try
        {
            if (Connected || _windows.Count > 0)
                Reconnect(profile);
            else
                Start();
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"connect failed: {ex.Message}");
            _ = MessageWindow.InfoAsync(null, "RabbitRDP",
                Loc.F("Не удалось запустить сессию: {0}", ex.Message));
        }
    }

    /// <summary>Reconnect with the current profile (overlay button / panel).</summary>
    public void ReconnectCurrent()
    {
        CancelAutoReconnect("manual reconnect");
        if (Session.IsConnecting)
        {
            Log.WriteRaw("INFO", "reconnect ignored: already connecting");
            return;
        }

        if (_pendingFullRestart)
        {
            _pendingFullRestart = false;
            Log.WriteRaw("INFO", "reconnect: full restart required (monitor layout changed)");
            Reconnect(Config);
            return;
        }

        SaveConfig();
        if (Session.TrySoftReconnect())
        {
            Log.WriteRaw("INFO", "soft reconnect requested (session kept)");
            return;
        }

        Log.WriteRaw("INFO", "soft reconnect unavailable; full restart");
        Reconnect(Config);
    }

    /// <summary>Reconnect with (possibly) new config: layout, audio, credentials.</summary>
    public void Reconnect(ConnectionProfile cfg)
    {
        var now = DateTime.UtcNow;
        var elapsed = now - _lastFullReconnectUtc;
        if (IsReconnecting || elapsed < ReconnectCooldown)
        {
            var remaining = IsReconnecting ? ReconnectCooldown : ReconnectCooldown - elapsed;
            ScheduleDeferredReconnect(cfg, remaining);
            return;
        }

        _deferredReconnect?.Stop();
        _deferredReconnect = null;
        _deferredReconnectProfile = null;
        ReconnectCore(cfg);
    }

    private void ScheduleDeferredReconnect(ConnectionProfile cfg, TimeSpan delay)
    {
        // keep only the latest request; the timer is re-armed for the
        // remainder of the cooldown so repeated clicks coalesce
        _deferredReconnectProfile = cfg;
        if (_deferredReconnect is null)
        {
            _deferredReconnect = new DispatcherTimer { Interval = delay };
            _deferredReconnect.Tick += (_, _) =>
            {
                _deferredReconnect!.Stop();
                _deferredReconnect = null;
                var pending = _deferredReconnectProfile;
                _deferredReconnectProfile = null;
                if (pending is null)
                    return;

                Log.WriteRaw("INFO", "reconnect: cooldown elapsed, starting deferred full restart");
                ReconnectCore(pending);
            };
            _deferredReconnect.Start();
        }
        else
        {
            _deferredReconnect.Interval = delay;
        }

        Log.WriteRaw("INFO",
            $"reconnect: cooldown active, full restart deferred for {delay.TotalMilliseconds:F0} ms");
    }

    private void ReconnectCore(ConnectionProfile cfg)
    {
        Log.WriteRaw("INFO", "reconnect: starting");
        _pendingFullRestart = false;

        // save the current (old) profile's window geometry before switching configs
        _layoutSaveTimer.Stop();
        CaptureWindowLayouts();
        SaveRoot();

        Config = cfg;
        Monitors = ConfigLoader.ResolveLayout(cfg, CaptureLocalScreens());
        IsReconnecting = true;
        try
        {
            Teardown(false, captureLayout: false);
            Start();
        }
        finally
        {
            IsReconnecting = false;
            _lastFullReconnectUtc = DateTime.UtcNow;
            WindowsChanged?.Invoke();
        }
    }

    /// <summary>True when the running session can adopt a new layout without a restart.</summary>
    public bool CanChangeLayoutLive => Session.CanChangeLayoutLive;

    /// <summary>
    /// Applies a layout live and rebuilds windows. Returns false when the caller
    /// must fall back to a full restart.
    /// </summary>
    public async Task<bool> TryApplyLayoutLiveAsync(IReadOnlyList<MonitorLayout> monitors, string reason)
    {
        if (_liveLayoutBusy)
        {
            Log.WriteRaw("INFO", $"live layout ({reason}): busy, request ignored");
            return false;
        }
        if (!Session.CanChangeLayoutLive)
        {
            Log.WriteRaw("INFO", $"live layout ({reason}): not supported by this session");
            return false;
        }

        var normalized = ConfigLoader.NormalizeLayout(monitors);
        if (!LiveLayout.IsValid(normalized, out var error))
        {
            Log.WriteRaw("WARN", $"live layout ({reason}): invalid layout ({error})");
            return false;
        }
        if (LiveLayout.SameLayout(Monitors, normalized))
        {
            Log.WriteRaw("DEBUG", $"live layout ({reason}): layout unchanged");
            return true;
        }

        var (expectedWidth, expectedHeight) = LiveLayout.Bounds(normalized);
        var (oldWidth, oldHeight) = LiveLayout.Bounds(Monitors);
        var boundsChanged = expectedWidth != oldWidth || expectedHeight != oldHeight;

        _liveLayoutBusy = true;
        try
        {
            var result = await Session.ApplyLayoutAsync(normalized, TimeSpan.FromSeconds(3));
            if (result != LiveLayoutResult.Applied)
            {
                Log.WriteRaw("WARN", $"live layout ({reason}): {result}");
                return false;
            }

            if (boundsChanged &&
                !await WaitForDesktopSizeAsync(expectedWidth, expectedHeight, TimeSpan.FromSeconds(5)))
            {
                Log.WriteRaw("WARN",
                    $"live layout ({reason}): desktop stayed {Session.DesktopWidth}×{Session.DesktopHeight}, " +
                    $"expected {expectedWidth}×{expectedHeight}");
                return false;
            }

            ApplyLayoutToWindows(normalized);
            Log.WriteRaw("INFO",
                $"live layout ({reason}): applied {normalized.Count} monitor(s), " +
                $"desktop {expectedWidth}×{expectedHeight}");
            return true;
        }
        finally
        {
            _liveLayoutBusy = false;
        }
    }

    /// <summary>
    /// Applies the profile's layout live, or reconnects when that is not
    /// possible. Used by settings "Apply" when only layout-safe fields changed.
    /// </summary>
    public async Task ApplyLayoutOrReconnectAsync(ConnectionProfile cfg, string reason)
    {
        var target = ConfigLoader.ResolveLayout(cfg, CaptureLocalScreens());
        if (LiveLayout.SameLayout(target, Monitors))
        {
            Log.WriteRaw("DEBUG", $"live layout ({reason}): no layout change");
            return;
        }

        if (Session.CanChangeLayoutLive && await TryApplyLayoutLiveAsync(target, reason))
        {
            SaveConfig();
            return;
        }

        Log.WriteRaw("INFO", $"live layout ({reason}): falling back to full restart");
        Reconnect(cfg);
    }

    private async Task<bool> WaitForDesktopSizeAsync(int width, int height, TimeSpan timeout)
    {
        var completion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(int w, int h)
        {
            if (w == width && h == height)
                completion.TrySetResult(true);
        }

        // subscribe before the check: the resize may arrive between the check
        // and the subscription and would otherwise be missed
        Session.DesktopResized += Handler;
        try
        {
            if (Session.DesktopWidth == width && Session.DesktopHeight == height)
                return true;

            var finished = await Task.WhenAny(completion.Task, Task.Delay(timeout));
            return finished == completion.Task && completion.Task.IsCompletedSuccessfully;
        }
        finally
        {
            Session.DesktopResized -= Handler;
        }
    }

    private async Task ApplyLocalDisplayLayoutAsync()
    {
        if (!Connected || IsReconnecting || _liveLayoutBusy)
            return;
        if (!string.Equals(Config.MonitorsMode, "auto", StringComparison.OrdinalIgnoreCase))
            return; // custom layouts are never overwritten automatically

        var local = CaptureLocalScreens();
        if (local.Count == 0)
            return;

        var target = ConfigLoader.ResolveLayout(Config, local);
        if (LiveLayout.SameLayout(target, Monitors))
            return;

        Log.WriteRaw("INFO", $"local displays changed: {target.Count} screen(s)");
        if (await TryApplyLayoutLiveAsync(target, "local displays"))
            return;

        Log.WriteRaw("INFO", "local displays: live layout failed, reconnecting");
        Reconnect(Config);
    }

    /// <summary>
    /// Points existing windows at the new slices, creates windows for added
    /// monitors and closes windows for removed ones. Geometry is preserved.
    /// </summary>
    private void ApplyLayoutToWindows(IReadOnlyList<MonitorLayout> monitors)
    {
        _layoutSaveTimer.Stop();
        CaptureWindowLayouts();
        var saved = Config.WindowLayouts ?? new List<WindowLayoutState>();
        var previous = _windows;
        var updated = new List<MonitorWindow>(monitors.Count);

        for (var i = 0; i < monitors.Count; i++)
        {
            if (i < previous.Count)
            {
                var existing = previous[i];
                existing.SetMonitor(monitors[i], i);
                updated.Add(existing);
                continue;
            }

            var state = i < saved.Count ? saved[i] : null;
            var window = CreateMonitorWindow(monitors[i], i, state);
            window.Show();
            if (state is not null && IsUsableState(state, window))
                window.RestoreLayout(state.X, state.Y, state.Width, state.Height, state.Fullscreen);
            else
                window.PlaceOnScreen();
            window.SetAlwaysOnTop(state?.AlwaysOnTop == true);
            updated.Add(window);
        }

        for (var i = monitors.Count; i < previous.Count; i++)
            previous[i].Close();

        _windows = updated;
        Monitors = monitors.ToList();
        _pendingFullRestart = false;

        if (_windows.Count > 0)
            HookScreens(_windows[0]);
        CaptureWindowLayouts();
        SaveRoot();
        RebuildDebugWindow();
        WindowsChanged?.Invoke();
    }

    private MonitorWindow CreateMonitorWindow(MonitorLayout monitor, int index,
                                              WindowLayoutState? savedLayout)
    {
        var cfg = Config;
        var stretch = string.Equals(cfg.FitMode, "stretch", StringComparison.OrdinalIgnoreCase);
        var profileName = ConfigLoader.DisplayName(cfg);
        var borderColor = ConfigLoader.ParseColor(cfg.BorderColor, RgbColor.FromArgb(0xFFFF3B30));
        var quality = QualitySettings.FromProfile(cfg);

        var window = new MonitorWindow(Session, monitor, index, profileName,
                                       ToggleDebug, ToggleControlBar, stretch, RevealControlBar,
                                       ReconnectCurrent, TryMapScreenToDesktop,
                                       ConfigLoader.ParsePanelSide(savedLayout?.PanelSide),
                                       savedLayout?.PanelOffset ?? 0.5,
                                       savedLayout?.PanelAlwaysVisible ?? false);
        window.SetOverlay(cfg.BorderOverlay, borderColor, cfg.BorderThickness, cfg.WatermarkText);
        window.SetRemoteCursor(cfg.RemoteCursor);
        window.SetRendering(quality.MaxFps, quality.ScalingQuality);
        window.LayoutChanged += NotifyWindowLayoutChanged;
        return window;
    }

    private void RebuildDebugWindow()
    {
        if (_debugWindow is null)
            return;
        var wasVisible = _debugWindow.IsVisible;
        _debugWindow.Close();
        _debugWindow = null;
        if (Root.DebugPreview)
            EnsureDebugWindow(show: wasVisible);
    }

    /// <summary>
    /// Makes the remote monitor matching <paramref name="window"/> equal to its
    /// visible image area, saves the profile and applies it (live when possible).
    /// </summary>
    public async void SyncMonitorToWindow(MonitorWindow window)
    {
        if (window.Index < 0 || window.Index >= Monitors.Count)
        {
            Log.WriteRaw("WARN", $"size sync ignored: no monitor for window index {window.Index}");
            return;
        }

        var (width, height) = window.GetVisibleImageSizePixels();
        width = MakeEven(width);
        height = MakeEven(height);
        if (width < MinMonitorSide || height < MinMonitorSide ||
            width > MaxMonitorSide || height > MaxMonitorSide)
        {
            await MessageWindow.InfoAsync(window, "RabbitRDP",
                Loc.F("Размер видимой области окна ({0}×{1}) вне поддерживаемых пределов ({2}..{3}).",
                    width, height, MinMonitorSide, MaxMonitorSide));
            return;
        }

        var layout = Monitors
            .Select(m => new MonitorLayout(m.X, m.Y, m.Width, m.Height, m.Primary))
            .ToList();
        var current = layout[window.Index];
        if (current.Width == width && current.Height == height)
        {
            await MessageWindow.InfoAsync(window, "RabbitRDP",
                Loc.F("Монитор {0} уже равен видимой области окна ({1}×{2}).",
                    window.Index + 1, width, height));
            return;
        }

        var oldWidth = current.Width;
        var oldHeight = current.Height;
        current.Width = width;
        current.Height = height;

        var normalized = ConfigLoader.NormalizeLayout(layout);
        var maxX = normalized.Max(m => m.X + m.Width);
        var maxY = normalized.Max(m => m.Y + m.Height);
        if (maxX > MaxVirtualDesktop || maxY > MaxVirtualDesktop)
        {
            await MessageWindow.InfoAsync(window, "RabbitRDP",
                Loc.F("Раскладка {0}×{1} превышает поддерживаемый максимум ({2}×{2}). Размер монитора не изменён.",
                    maxX, maxY, MaxVirtualDesktop));
            return;
        }

        Log.WriteRaw("INFO",
            $"monitor {window.Index + 1}: size sync {oldWidth}×{oldHeight} -> {width}×{height}");

        Config.MonitorsMode = "custom";
        Config.CustomMonitors = normalized;
        SaveConfig();

        if (Session.CanChangeLayoutLive)
        {
            Log.WriteRaw("INFO", $"monitor {window.Index + 1}: size sync via live layout");
            if (await TryApplyLayoutLiveAsync(normalized, "size sync"))
                return;
            Log.WriteRaw("WARN", $"monitor {window.Index + 1}: live size sync failed, asking to reconnect");
        }

        _pendingFullRestart = true;

        var reconnect = await MessageWindow.AskAsync(window, "RabbitRDP",
            Loc.F("Монитор {0} теперь {1}×{2} — по размеру видимой области окна.\n\n{3}",
                window.Index + 1, width, height,
                Loc.T("Для применения нужна новая сессия. Переподключиться сейчас?")),
            Loc.T("Переподключиться"));
        if (!reconnect)
        {
            Log.WriteRaw("INFO", "size sync saved; reconnect postponed");
            return;
        }

        _pendingFullRestart = false;
        Reconnect(Config);
    }

    private const int MinMonitorSide = 200;
    private const int MaxMonitorSide = 8192;
    private const int MaxVirtualDesktop = 8192;

    private static int MakeEven(int value) => Math.Max(2, value & ~1);

    /// <summary>Creates the session + windows and starts the RDP connection.</summary>
    public void Start()
    {
        CancelAutoReconnect("new session");
        _wasConnected = false;
        _suppressAutoReconnect = false;

        var cfg = Config;
        var quality = QualitySettings.FromProfile(cfg);

        // At startup the controller is created before any window exists, so the
        // initial ConfigLoader.Load() has no local screens and resolves "auto"
        // to the 1280x720 fallback. Re-resolve once a window is available; this
        // also keeps custom layouts untouched.
        var monitors = ConfigLoader.ResolveLayout(cfg, CaptureLocalScreens());
        Monitors = monitors;

        Session = new RdpSession();
        Session.LogReceived += (level, message) => Log.Write(level, message);
        Session.StateChanged += OnStateChanged;
        ConfigureCertificatePrompt();

        _windows = new List<MonitorWindow>();
        for (var i = 0; i < monitors.Count; i++)
        {
            var savedLayout = cfg.WindowLayouts is { } layouts && i < layouts.Count
                ? layouts[i]
                : null;
            var window = CreateMonitorWindow(monitors[i], i, savedLayout);
            _windows.Add(window);
            Log.WriteRaw("INFO",
                $"window for monitor {i + 1} created (fit: {(string.Equals(cfg.FitMode, "stretch", StringComparison.OrdinalIgnoreCase) ? "stretch" : "contain")})");
        }
        if (_windows.Count > 0)
            HookScreens(_windows[0]);

        _debugWindow = null;
        if (Root.DebugPreview)
            EnsureDebugWindow(show: false);
        if (_debugWindow is not null)
            Log.WriteRaw("INFO", "debug preview window created");

        var logLevel = Log.ParseLevel(cfg.LogLevel);
        if ((!string.IsNullOrEmpty(cfg.PasswordEncrypted) ||
             !string.IsNullOrEmpty(cfg.LegacyPassword)) &&
            string.IsNullOrEmpty(cfg.Password) &&
            !VaultSession.IsUnlocked)
        {
            Log.WriteRaw("WARN", "vault locked: connecting without saved password");
        }
        Log.WriteRaw("INFO", $"target {cfg.Host}:{cfg.Port} user='{cfg.Username}' domain='{cfg.Domain}'");
        for (var i = 0; i < monitors.Count; i++)
        {
            var m = monitors[i];
            Log.WriteRaw("INFO",
                $"monitor[{i}]: {m.Width}x{m.Height} at {m.X},{m.Y}{(m.Primary ? " (primary)" : "")}");
        }

        Session.Clipboard = _windows.Count > 0 ? _windows[0].Clipboard : null;
        Session.Start(cfg.Host, cfg.Port, cfg.Username, cfg.Password, cfg.Domain, monitors,
                      logLevel, quality, cfg.Microphone);

        ShowAll();
        Session.Clipboard ??= _windows.Count > 0 ? _windows[0].Clipboard : null;
        Session.EnableClipboardSync();
        _debugWindow?.Show();
        WindowsChanged?.Invoke();

        if (cfg.DebugDump && _debugWindow is not null)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                _debugWindow?.SaveSnapshot();
            };
            timer.Start();
        }
    }

    private void ShowAll()
    {
        var saved = Config.WindowLayouts;
        for (var i = 0; i < _windows.Count; i++)
        {
            var w = _windows[i];
            w.Show();

            var state = saved is not null && i < saved.Count ? saved[i] : null;
            if (state is not null && IsUsableState(state, w))
            {
                w.RestoreLayout(state.X, state.Y, state.Width, state.Height, state.Fullscreen);
            }
            else
            {
                w.PlaceOnScreen();
            }

            w.SetAlwaysOnTop(state?.AlwaysOnTop == true);
        }
    }

    private static bool IsUsableState(WindowLayoutState state, Window window)
    {
        if (state.Width < 200 || state.Height < 150)
            return false;

        // use the window's own screen list: at startup the manager may be hidden
        // and desktop.Windows is not a reliable source yet
        var screens = window.Screens.All;
        if (screens.Count == 0)
            return true;

        var rect = new PixelRect(state.X, state.Y, state.Width, state.Height);
        foreach (var screen in screens)
        {
            var intersection = rect.Intersect(screen.Bounds);
            if (intersection.Width >= 120 && intersection.Height >= 80)
                return true;
        }
        return false;
    }

    /// <summary>Remembers the current monitor-window geometry into the active profile.</summary>
    public void CaptureWindowLayouts()
    {
        if (_windows.Count == 0 || Monitors.Count == 0)
            return;

        var previous = Config.WindowLayouts;
        var layouts = new List<WindowLayoutState>(Monitors.Count);
        for (var i = 0; i < Monitors.Count; i++)
        {
            WindowLayoutState? state = null;
            if (i < _windows.Count)
            {
                var w = _windows[i];
                var rect = w.WindowedPixels;
                if (rect.Width > 0 && rect.Height > 0)
                {
                    state = new WindowLayoutState
                    {
                        X = rect.X,
                        Y = rect.Y,
                        Width = rect.Width,
                        Height = rect.Height,
                        Fullscreen = w.IsFullscreen,
                        AlwaysOnTop = w.IsAlwaysOnTop,
                        PanelSide = ConfigLoader.ToConfigValue(w.PanelSide),
                        PanelOffset = w.PanelOffset,
                        PanelAlwaysVisible = w.IsPanelAlwaysVisible,
                    };
                }
            }

            if (state is null && previous is not null && i < previous.Count)
                state = previous[i];

            layouts.Add(state ?? new WindowLayoutState());
        }

        Config.WindowLayouts = layouts;
    }

    private void NotifyWindowLayoutChanged()
    {
        _layoutSaveTimer.Stop();
        _layoutSaveTimer.Start();
    }

    /// <summary>
    /// Applies the global debug-preview setting. The window is created lazily on
    /// the next start when no session is running yet.
    /// </summary>
    public void ApplyDebugPreview(bool enabled)
    {
        Root.DebugPreview = enabled;
        if (!enabled)
        {
            _debugWindow?.Close();
            _debugWindow = null;
            return;
        }

        if (_windows.Count == 0 && !Session.IsConnected)
            return;

        EnsureDebugWindow(show: true);
    }

    private void EnsureDebugWindow(bool show)
    {
        if (_debugWindow is null)
        {
            var window = new DebugPreviewWindow(Session, Monitors);
            _debugWindow = window;
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_debugWindow, window))
                    _debugWindow = null;
            };
        }

        if (!show)
            return;

        _debugWindow!.IsVisible = true;
        _debugWindow.Show();
        _debugWindow.Activate();
    }

    public void ToggleDebug()
    {
        if (!Root.DebugPreview)
        {
            Log.WriteRaw("DEBUG", "debug preview disabled in global settings");
            return;
        }
        if (_debugWindow is null)
            return;
        _debugWindow.IsVisible = !_debugWindow.IsVisible;
        if (_debugWindow.IsVisible)
            _debugWindow.Activate();
        Log.WriteRaw("DEBUG", $"debug preview visible={_debugWindow.IsVisible}");
    }

    /// <summary>Handles the system-wide minimize and window-switcher hotkeys.</summary>
    internal bool HandleGlobalHotkey(uint vk, bool ctrl, bool alt, bool shift, bool win, bool down)
    {
        if (down)
        {
            if (_windows.Count == 0)
                return false;

            string? action;
            lock (_globalHotkeyLock)
            {
                if (_activeGlobalHotkeyVk == (int)vk)
                    return _activeGlobalHotkeyAction is not null;

                action = Hotkeys.Match((int)vk, ctrl, alt, shift, win);
                if (action is not (HotkeyCatalog.MinimizeWindow or HotkeyCatalog.ShowWindowSwitcher))
                    return false;

                _activeGlobalHotkeyVk = (int)vk;
                _activeGlobalHotkeyAction = action;
            }

            if (action == HotkeyCatalog.MinimizeWindow)
            {
                var target = MonitorWindow.ActiveWindow;
                if (target is { IsVisible: true })
                    Dispatcher.UIThread.Post(target.MinimizeWindow, DispatcherPriority.Input);
            }
            else
            {
                Dispatcher.UIThread.Post(ToggleWindowSwitcher, DispatcherPriority.Input);
            }

            return true;
        }

        lock (_globalHotkeyLock)
        {
            if (_activeGlobalHotkeyVk != (int)vk)
                return false;
            _activeGlobalHotkeyVk = 0;
            _activeGlobalHotkeyAction = null;
            return true;
        }
    }

    private void ApplyGlobalHotkey()
    {
        var gestures = new List<HotkeyGesture>(2);
        if (Hotkeys.Gestures.TryGetValue(HotkeyCatalog.MinimizeWindow, out var minimize))
            gestures.Add(minimize);
        if (Hotkeys.Gestures.TryGetValue(HotkeyCatalog.ShowWindowSwitcher, out var switcher))
            gestures.Add(switcher);

        Platform.GlobalKeyboardHook.SetGlobalHotkeys(gestures);
    }

    private void ToggleWindowSwitcher()
    {
        if (_switcherWindow is { IsVisible: true })
        {
            _switcherWindow.Close();
            return;
        }

        var windows = _windows.Where(w => w.IsVisible).ToList();
        if (windows.Count == 0)
            return;

        var switcher = new WindowSwitcherWindow(windows, ActivateMonitorWindow);
        _switcherWindow = switcher;
        switcher.Closed += (_, _) =>
        {
            if (ReferenceEquals(_switcherWindow, switcher))
                _switcherWindow = null;
        };
        switcher.Show();
        switcher.Activate();
    }

    private void ActivateMonitorWindow(MonitorWindow window)
    {
        _switcherWindow?.Close();
        window.RestoreFromMinimize();
    }

    /// <summary>Applies the global control-bar button order/visibility to all windows.</summary>
    public void ApplyControlBarButtons()
    {
        Root.ControlBarButtons = ControlBarButtonCatalog.Normalize(Root.ControlBarButtons);
        foreach (var window in _windows)
            window.RefreshControlBarButtons();
    }

    /// <summary>Ctrl+F10 / tray: expand all control bars, or retract them all.</summary>
    public void ToggleControlBar(MonitorWindow? anchor)
    {
        var windows = _windows
            .Where(w => w.IsVisible && w.WindowState != WindowState.Minimized)
            .ToList();
        var anyShown = windows.Any(w => w.IsControlBarShown);
        foreach (var window in windows)
        {
            if (anyShown)
                window.HideControlBar();
            else
                window.ShowControlBar();
        }
    }

    private void RevealControlBar(MonitorWindow anchor)
    {
        // hovering the top edge reveals top-docked bars on every monitor window
        foreach (var window in _windows.Where(w =>
                     w.IsVisible && w.WindowState != WindowState.Minimized))
            window.RevealControlBar();
    }

    public void ToggleFullscreenAll()
    {
        foreach (var w in _windows.Where(w => w.IsWindowShown))
            w.ToggleFullscreen();
    }

    /// <summary>Stops the native session when the last monitor window is gone.</summary>
    public void StopSessionIfNoWindows()
    {
        if (_windows.Any(w => w.IsVisible))
            return;

        CancelAutoReconnect("no monitor windows");
        CaptureWindowLayouts();
        SaveRoot();

        _suppressAutoReconnect = true;
        try
        {
            Session.Stop();
            _wasConnected = false;
            Log.WriteRaw("INFO", "session stopped: no monitor windows");
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"session stop failed: {ex.Message}");
        }
        finally
        {
            _suppressAutoReconnect = false;
        }
    }

    /// <summary>Cancels an active auto-reconnect and aborts an in-flight attempt.</summary>
    public void CancelAutoReconnect(string reason)
    {
        if (!AutoReconnect.IsActive)
            return;

        var wasAttempting = AutoReconnect.Snapshot.Attempting;
        Log.WriteRaw("INFO", $"auto-reconnect: cancel requested ({reason})");
        AutoReconnect.Cancel();
        _autoReconnectTimer.Stop();

        if (!wasAttempting)
            return;

        _suppressAutoReconnect = true;
        try
        {
            Session.Stop();
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"auto-reconnect: abort attempt failed: {ex.Message}");
        }
        finally
        {
            _suppressAutoReconnect = false;
        }
    }

    private bool TryAutoReconnectAttempt()
    {
        Log.WriteRaw("INFO", $"auto-reconnect: attempt {AutoReconnect.Snapshot.Attempt}");
        try
        {
            if (Session.TrySoftReconnect())
                return true;
            if (Session.RestartConnection())
                return true;
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"auto-reconnect: attempt failed: {ex.Message}");
        }

        Log.WriteRaw("WARN", "auto-reconnect: could not start connection attempt");
        return false;
    }

    private void OnAutoReconnectStopped(AutoReconnectStopReason reason)
    {
        _autoReconnectTimer.Stop();
        var detail = reason switch
        {
            AutoReconnectStopReason.Connected => "connected",
            AutoReconnectStopReason.Expired => "window expired",
            AutoReconnectStopReason.Cancelled => "cancelled",
            _ => reason.ToString(),
        };
        Log.WriteRaw(reason == AutoReconnectStopReason.Connected ? "INFO" : "WARN",
            $"auto-reconnect: stopped ({detail})");
    }

    private void OnLicenseChanged()
    {
        if (Dispatcher.UIThread.CheckAccess())
            ApplyLicenseChange();
        else
            Dispatcher.UIThread.Post(ApplyLicenseChange);
    }

    private void ApplyLicenseChange()
    {
        if (AutoReconnect.IsActive && !LicenseRuntime.State.IsPaid)
            CancelAutoReconnect("license is no longer Pro/VIP");
    }

    /// <summary>
    /// Maps a physical screen point to the remote desktop across all monitor
    /// windows (used while dragging a remote window between monitors).
    /// </summary>
    internal bool TryMapScreenToDesktop(PixelPoint screen, out int x, out int y)
    {
        var best = double.MaxValue;
        x = 0;
        y = 0;
        var found = false;
        foreach (var window in _windows)
        {
            if (!window.IsWindowShown || !window.IsVisible)
                continue;
            var (distance, wx, wy) = window.MapScreenPointToDesktop(screen);
            if (!found || distance < best)
            {
                best = distance;
                x = wx;
                y = wy;
                found = true;
            }
        }
        return found;
    }

    private void OnStateChanged(int state, string info)
    {
        var detail = string.IsNullOrWhiteSpace(info) ? "" : $" ({info})";
        Log.WriteRaw(state == 2 ? "INFO" : "WARN", $"session state changed: {state}{detail}");
        if (state is 0 or 3)
            Disconnected?.Invoke();

        var suppressed = _suppressAutoReconnect;
        if (Dispatcher.UIThread.CheckAccess())
            HandleSessionState(state, info, suppressed);
        else
            Dispatcher.UIThread.Post(() => HandleSessionState(state, info, suppressed));
    }

    private void HandleSessionState(int state, string info, bool suppressed)
    {
        if (state == 2)
        {
            _wasConnected = true;
            AutoReconnect.OnConnected();
            return;
        }

        if (state == 1)
            return;

        if (state is not (0 or 3) || suppressed)
            return;

        var kind = DisconnectReasonClassifier.Classify(state, info, _wasConnected);

        if (AutoReconnect.IsActive)
        {
            // srdp_stop() inside our own in-place restart emits DISCONNECTED(0).
            if (state == 0 && AutoReconnect.Snapshot.Attempting)
                return;

            if (AutoReconnect.Snapshot.Attempting)
            {
                if (kind is not (DisconnectReasonKind.ConnectionLost or DisconnectReasonKind.SessionEnded))
                {
                    Log.WriteRaw("WARN",
                        $"auto-reconnect: terminal reason during attempt ({kind}): {info}");
                    AutoReconnect.Cancel();
                    return;
                }

                AutoReconnect.OnAttemptFailed();
                return;
            }

            if (kind is not (DisconnectReasonKind.ConnectionLost or DisconnectReasonKind.SessionEnded))
            {
                Log.WriteRaw("WARN", $"auto-reconnect: terminal reason ({kind}): {info}");
                AutoReconnect.Cancel();
            }
            return;
        }

        if (!AutoReconnectPolicy.CanStart(LicenseRuntime.State.IsPaid, Root.AutoReconnect,
                _wasConnected, kind))
            return;

        var seconds = AutoReconnectPolicy.NormalizeSeconds(Root.AutoReconnectSeconds);
        Log.WriteRaw("INFO",
            $"auto-reconnect: unexpected disconnect ({kind}), window {seconds}s");
        AutoReconnect.Start(TimeSpan.FromSeconds(seconds));
        _autoReconnectTimer.Start();
    }

    // ------------------------------------------------------------------
    // certificate prompt

    private void ConfigureCertificatePrompt()
    {
        CertificatePrompt.Post = action =>
        {
            if (Application.Current is null)
                return false;
            Dispatcher.UIThread.Post(action);
            return true;
        };

        CertificatePrompt.Show = async info =>
        {
            var owner = _windows.FirstOrDefault(w => w.IsVisible)
                        ?? (Application.Current?.ApplicationLifetime as
                            IClassicDesktopStyleApplicationLifetime)?.MainWindow;
            if (owner is null)
                return CertificateDecision.Reject;

            var window = new CertificateWindow(info);
            _certificateWindow = window;
            try
            {
                return await window.ShowDialog<CertificateDecision>(owner);
            }
            finally
            {
                if (ReferenceEquals(_certificateWindow, window))
                    _certificateWindow = null;
            }
        };

        CertificatePrompt.CloseOpen = () =>
        {
            var window = _certificateWindow;
            if (window is null)
                return;
            Dispatcher.UIThread.Post(window.Close);
        };

        RdpSession.CertificateConfirmation = CertificatePrompt.Ask;
    }

    // ------------------------------------------------------------------
    // vault

    /// <summary>Ensures the AES-GCM vault is unlocked, prompting the user if needed.</summary>
    public async Task<bool> EnsureVaultUnlockedAsync(Window? owner)
    {
        if (VaultSession.IsUnlocked)
            return true;

        if (Root.Vault is not null)
        {
            string? error = null;
            while (true)
            {
                var password = await MasterPasswordWindow.AskUnlockAsync(owner, error);
                if (password is null)
                    return false;

                var key = VaultService.Unlock(Root.Vault, password);
                if (key is null)
                {
                    error = Loc.T("Неверный мастер-пароль.");
                    continue;
                }

                VaultSession.Unlock(key);
                AfterUnlock();
                return true;
            }
        }

        var created = await MasterPasswordWindow.AskCreateAsync(owner);
        if (created is null)
            return false;

        var (vault, newKey) = VaultService.Create(created);
        Root.Vault = vault;
        VaultSession.Unlock(newKey);
        AfterUnlock();
        return true;
    }

    private void AfterUnlock()
    {
        var key = VaultSession.Key;
        foreach (var profile in Root.Connections)
        {
            if (!profile.SavePassword)
            {
                profile.PasswordEncrypted = "";
                profile.PasswordDirty = false;
                continue;
            }

            if (!string.IsNullOrEmpty(profile.Password))
            {
                profile.PasswordEncrypted = VaultService.Encrypt(key, profile.Password);
                profile.PasswordDirty = false;
            }
            else if (!string.IsNullOrEmpty(profile.PasswordEncrypted))
            {
                profile.Password = VaultService.Decrypt(key, profile.PasswordEncrypted) ?? "";
            }
        }

        SaveRoot();
    }

    // ------------------------------------------------------------------
    // local screens

    private static IReadOnlyList<Screen> AllScreens()
    {
        var desktop = Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        var window = desktop?.Windows.FirstOrDefault();
        return window?.Screens.All ?? Array.Empty<Screen>();
    }

    private static List<MonitorLayout> CaptureLocalScreens()
    {
        var screens = AllScreens();
        var result = new List<MonitorLayout>(Math.Min(screens.Count, 16));
        if (screens.Count == 0)
        {
            result.Add(new MonitorLayout(0, 0, 1920, 1080, true));
            return result;
        }

        var minX = screens.Min(s => s.Bounds.X);
        var minY = screens.Min(s => s.Bounds.Y);
        foreach (var screen in screens.Take(16))
        {
            var b = screen.Bounds;
            result.Add(new MonitorLayout(b.X - minX, b.Y - minY, b.Width, b.Height,
                                         screen.IsPrimary));
        }
        return result;
    }

    // ------------------------------------------------------------------
    // teardown

    /// <summary>Stops the session and closes the windows.</summary>
    public void Teardown(bool closeWindows, bool captureLayout = true)
    {
        Log.WriteRaw("INFO", "tearing down session");
        CancelAutoReconnect("teardown");

        if (captureLayout)
        {
            // remember geometry before the windows go away
            _layoutSaveTimer.Stop();
            CaptureWindowLayouts();
            SaveRoot();
        }

        _suppressAutoReconnect = true;
        try
        {
            Session.Stop();
            _wasConnected = false;
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"session stop failed: {ex.Message}");
        }
        finally
        {
            _suppressAutoReconnect = false;
        }

        foreach (var w in _windows.ToList())
            w.Close();
        _windows.Clear();

        _debugWindow?.Close();
        _debugWindow = null;
    }
}
