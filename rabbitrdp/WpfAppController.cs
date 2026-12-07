using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using RabbitRDP.Licensing;

namespace RabbitRDP;

/// <summary>
/// Owns the session, the monitor windows and the debug preview; supports
/// reconnecting with a new configuration (layout/audio changes need it) and
/// switching between saved connection profiles. WPF counterpart of the
/// WinForms AppController.
/// </summary>
internal sealed class WpfAppController
{
    private readonly string _configPath;

    /// <summary>All saved machines (config.json root).</summary>
    public AppConfig Root { get; }
    /// <summary>Current hotkey snapshot, refreshed when the config is saved.</summary>
    public HotkeyMap Hotkeys { get; private set; }
    /// <summary>The profile currently in use (or to be used on Start).</summary>
    public ConnectionProfile Config { get; set; }
    public List<MonitorLayout> Monitors { get; private set; } = new();
    public WpfSession Session { get; private set; } = new();
    private List<MonitorWindow> _windows = new();
    private DebugPreviewWindow? _debugWindow;
    private CertificateWindow? _certificateWindow;

    public IReadOnlyList<MonitorWindow> Windows => _windows;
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

    /// <summary>
    /// Minimum gap between full restarts. Gives the previous RDP session time
    /// to finish on the server before a new one is established.
    /// </summary>
    private static readonly TimeSpan ReconnectCooldown = TimeSpan.FromSeconds(2);

    private DateTime _lastFullReconnectUtc = DateTime.MinValue;
    private DispatcherTimer? _deferredReconnect;
    private ConnectionProfile? _deferredReconnectProfile;

    /// <summary>Debounces local display changes (dock/undock) before a live layout attempt.</summary>
    private DispatcherTimer? _displayDebounce;
    private bool _liveLayoutBusy;

    /// <summary>Raised after windows were (re)created; the app re-subscribes close handlers.</summary>
    public event Action? WindowsChanged;

    /// <summary>Raised when the saved-machine list or one of its profiles changes.</summary>
    public event Action? ProfilesChanged;

    public WpfAppController(string configPath, AppConfig root, ConnectionProfile? profile,
                            List<MonitorLayout> monitors)
    {
        _configPath = configPath;
        Root = root;
        Config = profile ?? new ConnectionProfile();
        Monitors = monitors;
        Hotkeys = HotkeyMap.FromConfig(root);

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
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
            return;
        dispatcher.BeginInvoke(new Action(() =>
        {
            _displayDebounce?.Stop();
            _displayDebounce?.Start();
        }));
    }

    public bool Connected => Session.IsConnected;

    /// <summary>Live settings (no reconnect needed): fit mode, overlay, debug preview.</summary>
    public void ApplyLive(ConnectionProfile cfg)
    {
        var stretch = string.Equals(cfg.FitMode, "stretch", StringComparison.OrdinalIgnoreCase);
        var borderColor = ConfigLoader.ParseColor(cfg.BorderColor, RgbColor.FromArgb(0xFFFF3B30)).ToMediaColor();
        foreach (var w in _windows.Where(w => w.IsLoaded))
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
        if (_debugWindow is { IsLoaded: true })
            _debugWindow.Visibility = Root.DebugPreview ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Applies a settings edit to a saved profile. The active profile also updates
    /// the live client-side settings; editing another profile only changes the list
    /// and config.json, leaving the running session untouched.
    /// </summary>
    public void ApplyProfile(ConnectionProfile updated, bool isActive)
    {
        ConfigLoader.Upsert(Root, updated, makeLast: isActive);
        if (isActive)
        {
            Config = updated;
            ApplyLive(updated);
        }
        SaveRoot();
        ProfilesChanged?.Invoke();
    }

    /// <summary>Notifies open managers that the saved profiles changed.</summary>
    public void NotifyProfilesChanged() => ProfilesChanged?.Invoke();

    /// <summary>Reconnect with the current profile (overlay button / panel).</summary>
    public void ReconnectCurrent()
    {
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

    /// <summary>Prompts for/create the master password and unlocks the vault.</summary>
    public bool EnsureVaultUnlocked(Window? owner)
    {
        return VaultSession.IsUnlocked ||
               VaultBootstrap.EnsureUnlocked(_configPath, Root, owner);
    }

    /// <summary>Stops the native session when the last monitor window is gone.</summary>
    public void StopSessionIfNoWindows()
    {
        if (_windows.Any(w => w.IsVisible))
            return;
        try
        {
            Session.Stop();
            Log.WriteRaw("INFO", "session stopped: no monitor windows");
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"session stop failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Maps a physical screen point to the remote desktop across all monitor
    /// windows (used while dragging a remote window between monitors).
    /// </summary>
    internal bool TryMapScreenToDesktop(int screenX, int screenY, out int x, out int y)
    {
        var best = double.MaxValue;
        x = 0;
        y = 0;
        var found = false;
        foreach (var window in _windows)
        {
            if (!window.IsLoaded || !window.IsVisible)
                continue;
            var (distance, wx, wy) = window.MapScreenPointToDesktop(screenX, screenY);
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

    /// <summary>
    /// Connects to a (possibly other) saved machine. When a session is already
    /// running it reconnects; otherwise it starts the first session.
    /// </summary>
    public void Connect(ConnectionProfile profile)
    {
        ConfigLoader.Upsert(Root, profile);
        Config = profile;
        Log.WriteRaw("INFO", $"connect: '{ConfigLoader.DisplayName(profile)}' ({profile.Host}:{profile.Port})");
        if (Connected || _windows.Count > 0)
            Reconnect(profile);
        else
            Start();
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
        Monitors = ConfigLoader.ResolveLayout(cfg, LocalScreens.Capture());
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
            var result = await Session.ApplyLayoutAsync(normalized, TimeSpan.FromSeconds(3))
                                        .ConfigureAwait(true);
            if (result != LiveLayoutResult.Applied)
            {
                Log.WriteRaw("WARN", $"live layout ({reason}): {result}");
                return false;
            }

            if (boundsChanged &&
                !await WaitForDesktopSizeAsync(expectedWidth, expectedHeight, TimeSpan.FromSeconds(5))
                    .ConfigureAwait(true))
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
        var target = ConfigLoader.ResolveLayout(cfg, LocalScreens.Capture());
        if (LiveLayout.SameLayout(target, Monitors))
        {
            Log.WriteRaw("DEBUG", $"live layout ({reason}): no layout change");
            return;
        }

        if (Session.CanChangeLayoutLive &&
            await TryApplyLayoutLiveAsync(target, reason).ConfigureAwait(true))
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

            var finished = await Task.WhenAny(completion.Task, Task.Delay(timeout))
                                     .ConfigureAwait(true);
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

        var local = LocalScreens.Capture();
        if (local.Count == 0)
            return;

        var target = ConfigLoader.ResolveLayout(Config, local);
        if (LiveLayout.SameLayout(target, Monitors))
            return;

        Log.WriteRaw("INFO", $"local displays changed: {target.Count} screen(s)");
        if (await TryApplyLayoutLiveAsync(target, "local displays").ConfigureAwait(true))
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
            if (state is not null && IsUsableState(state))
            {
                Interop.SetPixels(window, state.X, state.Y, state.Width, state.Height);
                if (state.Fullscreen)
                    window.ToggleFullscreen();
            }
            else
            {
                window.PlaceOnScreen();
            }
            window.SetAlwaysOnTop(state?.AlwaysOnTop == true);
            updated.Add(window);
        }

        for (var i = monitors.Count; i < previous.Count; i++)
            previous[i].Close();

        _windows = updated;
        Monitors = monitors.ToList();
        _pendingFullRestart = false;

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
        var borderColor =
            ConfigLoader.ParseColor(cfg.BorderColor, RgbColor.FromArgb(0xFFFF3B30)).ToMediaColor();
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
            MessageWindow.Info(window, "RabbitRDP",
                Loc.F("controller.monitorSizeOutOfRange",
                    width, height, MinMonitorSide, MaxMonitorSide));
            return;
        }

        var layout = Monitors
            .Select(m => new MonitorLayout(m.X, m.Y, m.Width, m.Height, m.Primary))
            .ToList();
        var current = layout[window.Index];
        if (current.Width == width && current.Height == height)
        {
            MessageWindow.Info(window, "RabbitRDP",
                Loc.F("controller.monitorAlreadySize", window.Index + 1, width, height));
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
            MessageWindow.Info(window, "RabbitRDP",
                Loc.F("controller.layoutTooLarge",
                    maxX, maxY, MaxVirtualDesktop, MaxVirtualDesktop));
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
            if (await TryApplyLayoutLiveAsync(normalized, "size sync").ConfigureAwait(true))
                return;
            Log.WriteRaw("WARN", $"monitor {window.Index + 1}: live size sync failed, asking to reconnect");
        }

        _pendingFullRestart = true;

        var reconnect = MessageWindow.Ask(window, "RabbitRDP",
            Loc.F("controller.resizeReconnectMessage", window.Index + 1, width, height),
            Loc.T("common.reconnect"));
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
        var cfg = Config;
        var quality = QualitySettings.FromProfile(cfg);
        var monitors = Monitors;

        Session = new WpfSession();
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

        _debugWindow = null;
        if (Root.DebugPreview)
            EnsureDebugWindow(show: false);
        if (_debugWindow is not null)
            Log.WriteRaw("INFO", "debug preview window created");

        var logLevel = Log.ParseLevel(cfg.LogLevel);
        if ((!string.IsNullOrEmpty(cfg.PasswordEncrypted) ||
             !string.IsNullOrEmpty(cfg.LegacyPassword)) &&
            string.IsNullOrEmpty(cfg.Password) &&
            !EnsureVaultUnlocked(null))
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

        Session.Start(cfg.Host, cfg.Port, cfg.Username, cfg.Password, cfg.Domain, monitors,
                      logLevel, quality, cfg.Microphone);

        ShowAll();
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

    /// <summary>
    /// Wires the shared certificate prompt to this application's window. The
    /// prompt is shown on the UI thread while the RDP thread waits for the answer.
    /// </summary>
    private void ConfigureCertificatePrompt()
    {
        CertificatePrompt.Post = action =>
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.HasShutdownStarted)
                return false;
            dispatcher.BeginInvoke(action);
            return true;
        };

        CertificatePrompt.Show = info =>
        {
            var window = new CertificateWindow(info);
            _certificateWindow = window;
            try
            {
                if (window.ShowDialog() != true)
                    return Task.FromResult(CertificateDecision.Reject);
                var decision = window.TrustOnce
                    ? CertificateDecision.TrustOnce
                    : CertificateDecision.Trust;
                return Task.FromResult(decision);
            }
            finally
            {
                _certificateWindow = null;
            }
        };

        CertificatePrompt.CloseOpen = () =>
        {
            var window = _certificateWindow;
            if (window is null)
                return;
            if (window.Dispatcher.CheckAccess())
                window.Close();
            else
                window.Dispatcher.BeginInvoke(window.Close);
        };

        WpfSession.CertificateConfirmation = CertificatePrompt.Ask;
    }

    private void OnStateChanged(int state, string info)
    {
        var detail = string.IsNullOrWhiteSpace(info) ? "" : $" ({info})";
        Log.WriteRaw(state == 2 ? "INFO" : "WARN", $"session state changed: {state}{detail}");
        if (state is 0 or 3)
            Disconnected?.Invoke();
    }

    public void ShowAll()
    {
        var saved = Config.WindowLayouts;
        for (var i = 0; i < _windows.Count; i++)
        {
            var w = _windows[i];
            w.Show();

            var state = saved is not null && i < saved.Count ? saved[i] : null;
            if (state is not null && IsUsableState(state))
            {
                Interop.SetPixels(w, state.X, state.Y, state.Width, state.Height);
                if (state.Fullscreen)
                    w.ToggleFullscreen();
                Log.WriteRaw("DEBUG", $"monitor {i + 1}: restored window {state.X},{state.Y} {state.Width}×{state.Height}"
                                       + (state.Fullscreen ? " (fullscreen)" : ""));
            }
            else
            {
                w.PlaceOnScreen();
            }

            w.SetAlwaysOnTop(state?.AlwaysOnTop == true);
        }
    }

    private static bool IsUsableState(WindowLayoutState state)
    {
        if (state.Width < 200 || state.Height < 150)
            return false;
        var vs = System.Windows.Forms.SystemInformation.VirtualScreen;
        var rect = new System.Drawing.Rectangle(state.X, state.Y, state.Width, state.Height);
        var overlap = System.Drawing.Rectangle.Intersect(
            rect, new System.Drawing.Rectangle(vs.X, vs.Y, vs.Width, vs.Height));
        return overlap.Width >= 120 && overlap.Height >= 80;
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
                var rect = w.WindowedRect;
                if (rect.Width > 0 && rect.Height > 0)
                {
                    state = new WindowLayoutState
                    {
                        X = rect.Left,
                        Y = rect.Top,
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

        _debugWindow.Visibility = Visibility.Visible;
        if (!_debugWindow.IsVisible)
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
        _debugWindow.Visibility = _debugWindow.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        if (_debugWindow.IsVisible)
            _debugWindow.Activate();
        Log.WriteRaw("DEBUG", $"debug preview visible={_debugWindow.IsVisible}");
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
        foreach (var w in _windows.Where(w => w.IsLoaded))
            w.ToggleFullscreen();
    }

    /// <summary>Persists the active profile into the machine list and writes config.json.</summary>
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

    /// <summary>Writes config.json without touching the active profile entry.</summary>
    public void SaveRoot()
    {
        try
        {
            ConfigLoader.Save(_configPath, Root);
            Hotkeys = HotkeyMap.FromConfig(Root);
            Log.WriteRaw("INFO", $"config saved: {_configPath}");
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"config save failed: {ex.Message}");
        }
    }

    /// <summary>Stops the session and closes the windows.</summary>
    public void Teardown(bool closeWindows, bool captureLayout = true)
    {
        Log.WriteRaw("INFO", "tearing down session");

        if (captureLayout)
        {
            // remember geometry before the windows go away
            _layoutSaveTimer.Stop();
            CaptureWindowLayouts();
            SaveRoot();
        }

        try
        {
            Session.Stop();
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"session stop failed: {ex.Message}");
        }

        foreach (var w in _windows.ToList())
            w.Close();
        _windows.Clear();

        _debugWindow?.Close();
        _debugWindow = null;
    }
}
