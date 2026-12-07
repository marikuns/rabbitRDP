using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace RabbitRDP;

/// <summary>Maps a physical screen point to the remote desktop (across all monitors).</summary>
internal delegate bool ScreenToDesktopMapper(int screenX, int screenY, out int x, out int y);

/// <summary>
/// Window showing one remote monitor. Same behaviour as the WinForms version,
/// but the framebuffer is a <see cref="WriteableBitmap"/> scaled by WPF
/// (GPU) instead of a GDI+ Bitmap drawn by GDI every frame.
///
/// Header (drag / double-click fullscreen / ⛶ / ✕) exists only in windowed
/// mode; in fullscreen the image fills the screen and the control bar is
/// summoned by hovering the top edge (client area).
/// </summary>
internal sealed partial class MonitorWindow : Window
{
    private const int HeaderPixels = 30;

    /// <summary>Set by <see cref="App"/> once the controller exists.</summary>
    internal static WpfAppController? Controller { get; set; }

    private readonly WpfSession _session;
    private Rect _remote; // remote monitor rect in desktop coords
    private int _index;
    private readonly string _profileName;
    private readonly Action? _toggleDebug;
    private readonly Action<MonitorWindow>? _toggleControlBar;
    private readonly Action<MonitorWindow>? _revealControlBar;
    private readonly Action? _reconnect;
    private readonly ScreenToDesktopMapper? _mapScreenToDesktop;
    private readonly WindowChrome? _chrome;
    private ControlBarSide _panelSide;
    private double _panelOffset;
    private bool _panelAlwaysVisible;

    private readonly DispatcherTimer _uiTimer;
    private bool _stretch;
    private bool _fullscreen;
    private bool _wasConnected;
    private int _maxFps = 60;
    private string _scalingQuality = "high";
    private Interop.RECT _savedRect;
    private long _lastFrameVersion = -1;
    private int _sessionState;
    private string _lastDisconnectInfo = "";
    private bool _topEdgeHoverAnnounced;

    private const int BitrateSampleCount = 60;
    private const double BitrateChartWidth = 170;
    private const double BitrateChartHeight = 28;
    private readonly List<double> _bitrateSamples = new();
    private bool _connectionInfoVisible;
    private DispatcherTimer? _connectionInfoTimer;
    private long _lastMetricsTick;
    private long _lastMetricsBytesReceived;
    private long _lastMetricsFrames;

    // remote cursor (shape received from the RDP server)
    private readonly Dictionary<CursorKey, Cursor> _cursorCache = new();
    private CursorUpdate? _cursorUpdate;
    private bool _remoteCursorEnabled = true;
    private bool _cursorOverImage;

    // identification overlay
    private bool _borderOverlay;
    private Color _borderColor = Color.FromRgb(0xFF, 0x3B, 0x30);
    private int _borderThickness = 3;
    private string _watermarkText = "";


    private static readonly Brush ConnectedBrush = new SolidColorBrush(Color.FromRgb(76, 217, 100));
    private static readonly Brush ConnectingBrush = new SolidColorBrush(Color.FromRgb(255, 204, 0));
    private static readonly Brush DisconnectedBrush = new SolidColorBrush(Color.FromRgb(255, 59, 48));
    private static readonly Brush CapabilityActiveBrush =
        new SolidColorBrush(Color.FromRgb(255, 255, 255));
    private static readonly Brush CapabilityNegotiatedBrush =
        new SolidColorBrush(Color.FromRgb(160, 160, 168));
    private static readonly Brush CapabilityInactiveBrush =
        new SolidColorBrush(Color.FromRgb(107, 107, 118));

    public MonitorWindow(WpfSession session, MonitorLayout monitor, int index, string profileName,
                         Action? toggleDebug = null, Action<MonitorWindow>? toggleControlBar = null,
                         bool stretch = false, Action<MonitorWindow>? revealControlBar = null,
                         Action? reconnect = null,
                         ScreenToDesktopMapper? mapScreenToDesktop = null,
                         ControlBarSide panelSide = ControlBarSide.Top, double panelOffset = 0.5,
                         bool panelAlwaysVisible = false)
    {
        InitializeComponent();

        _session = session;
        _remote = new Rect(monitor.X, monitor.Y, monitor.Width, monitor.Height);
        _index = index;
        _profileName = profileName;
        _toggleDebug = toggleDebug;
        _toggleControlBar = toggleControlBar;
        _revealControlBar = revealControlBar;
        _reconnect = reconnect;
        _mapScreenToDesktop = mapScreenToDesktop;
        _stretch = stretch;
        _panelSide = ConfigLoader.ParsePanelSide(ConfigLoader.ToConfigValue(panelSide));
        _panelOffset = ConfigLoader.NormalizePanelOffset(panelOffset);
        _panelAlwaysVisible = panelAlwaysVisible;
        _chrome = WindowChrome.GetWindowChrome(this);
        ControlBar.Attach(this);
        Loc.LanguageChanged += OnLanguageChanged;

        LocationChanged += (_, _) => LayoutChanged?.Invoke();
        SizeChanged += (_, _) => LayoutChanged?.Invoke();

        ApplyLocalizedTexts();

        MinimizeButton.Click += (_, _) => MinimizeWindow();
        FullscreenButton.Click += (_, _) => ToggleFullscreen();
        CloseButton.Click += (_, _) => Close();
        OverlayReconnectButton.Click += (_, _) => _reconnect?.Invoke();
        OverlayCloseButton.Click += (_, _) => Close();

        ImageHost.SizeChanged += (_, _) => UpdateImageLayout();
        ImageHost.MouseLeave += (_, _) =>
        {
            if (!_cursorOverImage)
                return;
            _cursorOverImage = false;
            ApplyCursor();
        };
        DpiChanged += (_, _) => UpdateImageLayout();

        // poll the session version at ~60 Hz; UpdateBitmap() pushes only dirty rects
        _uiTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _uiTimer.Tick += (_, _) => OnFrameAvailable();
        _uiTimer.Start();

        Loaded += (_, _) =>
        {
            UpdateImageLayout();
            Log.WriteRaw("INFO", $"monitor {_index + 1}: window shown, size {ActualWidth:F0}×{ActualHeight:F0}");
        };
        Closed += (_, _) =>
        {
            if (ReferenceEquals(_activeWindow, this))
                _activeWindow = null;
            Loc.LanguageChanged -= OnLanguageChanged;
            ReleaseAllKeys();
            _uiTimer.Stop();
            StopConnectionInfoTimer();
            session.DesktopResized -= OnDesktopResized;
            session.StateChanged -= OnSessionStateChanged;
            session.CursorChanged -= OnCursorChanged;
            session.CapabilitiesChanged -= OnCapabilitiesChanged;
            _cursorCache.Clear();
            Log.WriteRaw("INFO", $"monitor {_index + 1}: window closed");
        };

        session.DesktopResized += OnDesktopResized;
        session.StateChanged += OnSessionStateChanged;
        session.CursorChanged += OnCursorChanged;
        session.CapabilitiesChanged += OnCapabilitiesChanged;

        UpdateCapabilities();
    }

    /// <summary>Places the window on its local screen, centered, scaled to ~90% of the work area.</summary>
    public void PlaceOnScreen()
    {
        var screen = _index < System.Windows.Forms.Screen.AllScreens.Length
            ? System.Windows.Forms.Screen.AllScreens[_index]
            : System.Windows.Forms.Screen.PrimaryScreen!;
        var work = screen.WorkingArea;

        var scale = Math.Min(1.0, Math.Min(
            work.Width * 0.9 / _remote.Width,
            (work.Height - HeaderPixels) * 0.9 / _remote.Height));
        var width = Math.Max(420, (int)(_remote.Width * scale));
        var height = Math.Max(230, HeaderPixels + (int)(_remote.Height * scale));
        var x = work.X + Math.Max(0, (work.Width - width) / 2);
        var y = work.Y + Math.Max(0, (work.Height - height) / 2);

        Interop.SetPixels(this, x, y, width, height);
        Log.WriteRaw("DEBUG", $"monitor {_index + 1}: placed at {x},{y} {width}×{height}");
    }

    /// <summary>Index of this window in the session's monitor list.</summary>
    public int Index => _index;

    /// <summary>
    /// Points this window at another remote monitor slice without recreating it.
    /// Used by the live topology path after the server adopted a new layout.
    /// </summary>
    public void SetMonitor(MonitorLayout monitor, int index)
    {
        _remote = new Rect(monitor.X, monitor.Y, monitor.Width, monitor.Height);
        _index = index;
        UpdateImageLayout();
        ApplyLocalizedTexts();
        Log.WriteRaw("DEBUG",
            $"monitor {_index + 1}: slice updated to {monitor.Width}×{monitor.Height} at {monitor.X},{monitor.Y}");
    }

    /// <summary>Current control-bar dock side (persisted with the window layout).</summary>
    public ControlBarSide PanelSide => _panelSide;

    /// <summary>Current control-bar position along the docked side, 0..1.</summary>
    public double PanelOffset => _panelOffset;

    /// <summary>True while this window's control bar is pinned expanded.</summary>
    public bool IsPanelAlwaysVisible => _panelAlwaysVisible;

    /// <summary>Pins the control bar expanded or restores auto-hide (persisted with the window).</summary>
    public void SetPanelAlwaysVisible(bool value)
    {
        if (_panelAlwaysVisible == value)
            return;
        _panelAlwaysVisible = value;
        ControlBar.SetAlwaysVisible(value);
        Log.WriteRaw("DEBUG",
            $"monitor {_index + 1}: control bar always-visible={value}");
        LayoutChanged?.Invoke();
    }

    public void TogglePanelAlwaysVisible() => SetPanelAlwaysVisible(!_panelAlwaysVisible);

    /// <summary>Stores a new control-bar placement and schedules a config save.</summary>
    public void SetPanelPlacement(ControlBarSide side, double offset)
    {
        var normalizedSide = ConfigLoader.ParsePanelSide(ConfigLoader.ToConfigValue(side));
        var normalizedOffset = ConfigLoader.NormalizePanelOffset(offset);
        if (_panelSide == normalizedSide &&
            Math.Abs(_panelOffset - normalizedOffset) < 0.0001)
            return;

        _panelSide = normalizedSide;
        _panelOffset = normalizedOffset;
        Log.WriteRaw("DEBUG",
            $"monitor {_index + 1}: control bar dock={ConfigLoader.ToConfigValue(normalizedSide)} offset={normalizedOffset:F3}");
        LayoutChanged?.Invoke();
    }

    /// <summary>Visible image area of this window in physical pixels.</summary>
    public (int Width, int Height) GetVisibleImageSizePixels()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = (int)Math.Round(ImageHost.ActualWidth * dpi.DpiScaleX);
        var height = (int)Math.Round(ImageHost.ActualHeight * dpi.DpiScaleY);
        return (Math.Max(0, width), Math.Max(0, height));
    }

    // ------------------------------------------------------------------
    // layout

    private Rect GetImageRect()
    {
        var hostW = ImageHost.ActualWidth;
        var hostH = ImageHost.ActualHeight;
        if (hostW <= 0 || hostH <= 0 || _remote.Width <= 0 || _remote.Height <= 0)
            return Rect.Empty;

        if (_stretch)
            return new Rect(0, 0, hostW, hostH);

        var scale = Math.Min(hostW / _remote.Width, hostH / _remote.Height);
        var w = Math.Max(1, _remote.Width * scale);
        var h = Math.Max(1, _remote.Height * scale);
        return new Rect((hostW - w) / 2, (hostH - h) / 2, w, h);
    }

    private void UpdateImageLayout()
    {
        var rect = GetImageRect();
        if (rect.IsEmpty)
            return;

        Canvas.SetLeft(Frame, rect.X);
        Canvas.SetTop(Frame, rect.Y);
        Frame.Width = rect.Width;
        Frame.Height = rect.Height;

        // show only this monitor's slice of the whole-desktop bitmap
        FrameBrush.ViewboxUnits = BrushMappingMode.Absolute;
        FrameBrush.Viewbox = _remote;
        FrameBrush.Stretch = Stretch.Fill;

        var th = Math.Clamp(_borderThickness, 1, 16);
        Canvas.SetLeft(OverlayBorder, rect.X);
        Canvas.SetTop(OverlayBorder, rect.Y);
        OverlayBorder.Width = rect.Width;
        OverlayBorder.Height = rect.Height;
        OverlayBorder.BorderThickness = new Thickness(th);
        OverlayBorder.BorderBrush = new SolidColorBrush(_borderColor);

        Canvas.SetLeft(Watermark, rect.X + th + 4);
        Canvas.SetTop(Watermark, rect.Y + th + 4);

        ApplyCursor();
    }

    // ------------------------------------------------------------------
    // remote cursor

    /// <summary>Enables/disables applying remote pointer shapes to the image area.</summary>
    public void SetRemoteCursor(bool enabled)
    {
        _remoteCursorEnabled = enabled;
        ApplyCursor();
    }

    private void OnCursorChanged(CursorUpdate update)
    {
        // native callback runs on the RDP thread; hand the immutable update to WPF
        if (Dispatcher.HasShutdownStarted)
            return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _cursorUpdate = update;
            ApplyCursor();
        }), DispatcherPriority.Render);
    }

    private void ApplyCursor()
    {
        if (!_remoteCursorEnabled || !_cursorOverImage || _cursorUpdate is not { } update)
        {
            SetImageCursor(Cursors.Arrow);
            return;
        }

        switch (update.Kind)
        {
            case CursorKind.Hidden:
                SetImageCursor(Cursors.None);
                return;
            case CursorKind.Default:
                SetImageCursor(Cursors.Arrow);
                return;
            case CursorKind.Bitmap when update.Bgra is not null && update.Width > 0 && update.Height > 0:
                break;
            default:
                SetImageCursor(Cursors.Arrow);
                return;
        }

        var rect = GetImageRect();
        if (rect.IsEmpty)
        {
            SetImageCursor(Cursors.Arrow);
            return;
        }

        // the image is shown at rect.Width DIPs for _remote.Width remote pixels;
        // cursor resources are physical pixels, so include the current DPI
        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = rect.Width * dpi.DpiScaleX / Math.Max(1, _remote.Width);
        var scaleY = rect.Height * dpi.DpiScaleY / Math.Max(1, _remote.Height);

        var key = new CursorKey(update.Hash, update.Width, update.Height, update.HotX, update.HotY,
                                (int)Math.Round(scaleX * 1000), (int)Math.Round(scaleY * 1000));
        if (!_cursorCache.TryGetValue(key, out var cursor))
        {
            cursor = CursorFactory.Create(update.Bgra!, update.Width, update.Height,
                                          update.HotX, update.HotY, scaleX, scaleY)
                     ?? Cursors.Arrow;
            // HICON-backed cursors are finalised by WPF; keep the cache small so
            // a long session with many shapes cannot grow without bound
            if (_cursorCache.Count >= 64)
                _cursorCache.Clear();
            _cursorCache[key] = cursor;
        }

        SetImageCursor(cursor);
    }

    private void SetImageCursor(Cursor cursor)
    {
        if (!ReferenceEquals(ImageHost.Cursor, cursor))
            ImageHost.Cursor = cursor;
        // Frame is the element directly under the mouse over the picture; set it
        // explicitly so the cursor does not depend on property inheritance
        if (!ReferenceEquals(Frame.Cursor, cursor))
            Frame.Cursor = cursor;
    }

    private readonly record struct CursorKey(ulong Hash, int Width, int Height, int HotX, int HotY,
                                             int ScaleX, int ScaleY);

    // ------------------------------------------------------------------
    // frame pump

    private void OnFrameAvailable()
    {
        var version = _session.Version;
        if (version == _lastFrameVersion)
            return;
        _lastFrameVersion = version;

        var bitmap = _session.UpdateBitmap();
        if (bitmap is null)
            return;
        if (!ReferenceEquals(FrameBrush.ImageSource, bitmap))
            FrameBrush.ImageSource = bitmap;
    }

    private void OnDesktopResized(int width, int height)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _lastFrameVersion = -1;
            UpdateImageLayout();
            Log.WriteRaw("DEBUG", $"monitor {_index + 1}: desktop resized to {width}×{height}");
        });
    }

    private void OnSessionStateChanged(int state, string info)
    {
        _sessionState = state;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (state == 2)
            {
                _wasConnected = true;
                OverlayReconnectButton.IsEnabled = true;
                HideDisconnected();
            }
            else if (state == 1)
            {
                // soft reconnect: keep the last frame, show progress if the overlay is open
                OverlayReconnectButton.IsEnabled = false;
                if (DisconnectedOverlay.Visibility == Visibility.Visible)
                    ShowReconnectingText();
            }
            else
            {
                OverlayReconnectButton.IsEnabled = true;
                _cursorUpdate = null;
                ApplyCursor();
                ShowDisconnected(state, info);
            }
            UpdateStateDot();
            UpdateCapabilities();
            if (_connectionInfoVisible)
                ResetConnectionInfo();
        }));
    }

    /// <summary>Toggles the per-window connection info overlay.</summary>
    public void ToggleConnectionInfo() => SetConnectionInfoVisible(!_connectionInfoVisible);

    /// <summary>Shows or hides the per-window connection info overlay.</summary>
    public void SetConnectionInfoVisible(bool visible)
    {
        _connectionInfoVisible = visible;
        ConnectionInfoOverlay.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible)
        {
            StopConnectionInfoTimer();
            return;
        }

        ResetConnectionInfo();
        _connectionInfoTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _connectionInfoTimer.Tick += OnConnectionInfoTick;
        _connectionInfoTimer.Start();
    }

    private void ResetConnectionInfo()
    {
        _bitrateSamples.Clear();
        var metrics = _session.GetMetrics();
        _lastMetricsTick = Environment.TickCount64;
        _lastMetricsBytesReceived = metrics.EffectiveBytesReceived;
        _lastMetricsFrames = metrics.FramesTotal;
        ConnectionInfoLine.Text =
            $"ping: {PingText(metrics)}, fps: 0, UDP: {(metrics.UdpActive ? "on" : "off")}, " +
            $"live layout: {LiveLayoutText}";
        BitrateText.Text = BitrateUnits.Format(0, BitrateUnits.ForAverage(0));
        BitrateMaxText.Text = "max --";
        BitrateLine.Points = new PointCollection
        {
            new Point(0, BitrateChartHeight - 1),
            new Point(BitrateChartWidth, BitrateChartHeight - 1),
        };
    }

    private void StopConnectionInfoTimer()
    {
        if (_connectionInfoTimer is null)
            return;
        _connectionInfoTimer.Stop();
        _connectionInfoTimer.Tick -= OnConnectionInfoTick;
        _connectionInfoTimer = null;
    }

    private void OnConnectionInfoTick(object? sender, EventArgs e) => UpdateConnectionInfo();

    private void UpdateConnectionInfo()
    {
        var now = Environment.TickCount64;
        var metrics = _session.GetMetrics();
        var elapsed = _lastMetricsTick == 0
            ? 1.0
            : Math.Max(0.001, (now - _lastMetricsTick) / 1000.0);
        var framesDelta = Math.Max(0, metrics.FramesTotal - _lastMetricsFrames);
        var received = metrics.EffectiveBytesReceived;
        var bytesDelta = Math.Max(0, received - _lastMetricsBytesReceived);

        _lastMetricsTick = now;
        _lastMetricsFrames = metrics.FramesTotal;
        _lastMetricsBytesReceived = received;

        var fps = (int)Math.Round(framesDelta / elapsed);
        var mbps = bytesDelta * 8.0 / 1_000_000.0 / elapsed;
        ConnectionInfoLine.Text =
            $"ping: {PingText(metrics)}, fps: {fps}, UDP: {(metrics.UdpActive ? "on" : "off")}, " +
            $"live layout: {LiveLayoutText}";

        _bitrateSamples.Add(mbps);
        if (_bitrateSamples.Count > BitrateSampleCount)
            _bitrateSamples.RemoveAt(0);

        var average = _bitrateSamples.Count > 0 ? _bitrateSamples.Average() : 0;
        var scale = BitrateUnits.ForAverage(average);
        BitrateText.Text = BitrateUnits.Format(mbps, scale);
        UpdateBitrateChart(scale);
    }

    private static string PingText(ConnectionMetrics metrics) =>
        metrics.RttMs > 0 ? metrics.RttMs.ToString() : "--";

    private string LiveLayoutText => _session.CanChangeLayoutLive ? "on" : "off";

    private void UpdateBitrateChart(BitrateScale scale)
    {
        if (_bitrateSamples.Count == 0)
            return;

        var max = Math.Max(1e-9, _bitrateSamples.Max());
        var points = new PointCollection();
        if (_bitrateSamples.Count == 1)
        {
            var y = BitrateChartHeight - 1 -
                    _bitrateSamples[0] / max * (BitrateChartHeight - 2);
            points.Add(new Point(0, y));
            points.Add(new Point(BitrateChartWidth, y));
        }
        else
        {
            for (var i = 0; i < _bitrateSamples.Count; i++)
            {
                var x = i * BitrateChartWidth / (_bitrateSamples.Count - 1);
                var y = BitrateChartHeight - 1 -
                        _bitrateSamples[i] / max * (BitrateChartHeight - 2);
                points.Add(new Point(x, y));
            }
        }

        BitrateLine.Points = points;
        BitrateMaxText.Text = $"max {BitrateUnits.Format(max, scale)}";
    }

    private void OnCapabilitiesChanged(SessionCapabilities capabilities)
    {
        if (Dispatcher.HasShutdownStarted)
            return;
        Dispatcher.BeginInvoke(new Action(UpdateCapabilities));
    }

    private void UpdateCapabilities()
    {
        var state = _session.CapabilityState;
        ApplyCapability(AudioPlaybackIcon,
                        state.Resolve(SessionCapabilities.AudioPlayback),
                        "monitor.capability.audioPlayback");
        ApplyCapability(AudioCaptureIcon,
                        state.Resolve(SessionCapabilities.AudioCapture),
                        "monitor.capability.audioCapture");
        ApplyCapability(ClipboardIcon,
                        state.Resolve(SessionCapabilities.Clipboard),
                        "monitor.capability.clipboard");
        ApplyCapability(PrintersIcon,
                        state.Resolve(SessionCapabilities.Printers),
                        "monitor.capability.printers");
    }

    private static void ApplyCapability(TextBlock icon, CapabilityStatus status, string nameKey)
    {
        var active = status == CapabilityStatus.Available;
        var negotiated = status == CapabilityStatus.Negotiated;
        icon.Foreground = active ? CapabilityActiveBrush
            : negotiated ? CapabilityNegotiatedBrush
            : CapabilityInactiveBrush;
        icon.Opacity = active ? 1.0 : negotiated ? 0.7 : 0.45;

        var statusKey = status switch
        {
            CapabilityStatus.Available => "monitor.capability.available",
            CapabilityStatus.Negotiated => "monitor.capability.negotiated",
            CapabilityStatus.DisabledByProfile => "monitor.capability.disabledByProfile",
            CapabilityStatus.UnsupportedByServer => "monitor.capability.unsupported",
            CapabilityStatus.Pending => "monitor.capability.pending",
            CapabilityStatus.NotImplemented => "monitor.capability.notImplemented",
            _ => "monitor.capability.pending",
        };
        icon.ToolTip = Loc.F(statusKey, Loc.T(nameKey));
    }

    private void OnLanguageChanged()
    {
        if (Dispatcher.HasShutdownStarted)
            return;
        Dispatcher.BeginInvoke(new Action(ApplyLocalizedTexts));
    }

    private void ApplyLocalizedTexts()
    {
        Title = Loc.F("monitor.title", _profileName, _index + 1);
        TitleText.Text = Loc.F("monitor.titleText", _profileName, _index + 1,
            (int)_remote.Width, (int)_remote.Height);
        UpdateCapabilities();

        if (DisconnectedOverlay.Visibility != Visibility.Visible)
            return;
        if (_sessionState == 1)
            ShowReconnectingText();
        else
            ApplyDisconnectedText(_sessionState);
    }

    private void ShowReconnectingText()
    {
        DisconnectedTitle.Text = Loc.T("monitor.reconnectingTitle");
        DisconnectedMessage.Text = Loc.T("monitor.reconnectingMessage");
    }

    private void UpdateStateDot() => StateDot.Fill = _sessionState switch
    {
        2 => ConnectedBrush,   // connected
        1 => ConnectingBrush,  // connecting
        _ => DisconnectedBrush,
    };

    private void ShowDisconnected(int state, string info)
    {
        _lastDisconnectInfo = info?.Trim() ?? "";
        ApplyDisconnectedText(state);
        DisconnectedOverlay.Visibility = Visibility.Visible;
        ControlBar.HideToTail();
        Log.WriteRaw("INFO",
            $"monitor {_index + 1}: disconnected overlay shown ({DisconnectedTitle.Text})" +
            (string.IsNullOrWhiteSpace(_lastDisconnectInfo) ? "" : $" reason='{_lastDisconnectInfo}'"));
    }

    private void ApplyDisconnectedText(int state)
    {
        var reason = _lastDisconnectInfo;
        string title;
        string message;

        if (Contains(reason, "another user") || Contains(reason, "other connection") ||
            Contains(reason, "another connection") || Contains(reason, "другой пользователь"))
        {
            title = Loc.T("monitor.lost.anotherUserTitle");
            message = Loc.T("monitor.lost.anotherUserMessage");
        }
        else if (Contains(reason, "idle timeout") || Contains(reason, "тайм-аут"))
        {
            title = Loc.T("monitor.lost.idleTitle");
            message = Loc.T("monitor.lost.idleMessage");
        }
        else if (Contains(reason, "logoff") || Contains(reason, "log off") ||
                 Contains(reason, "заверш"))
        {
            title = Loc.T("monitor.lost.logoffTitle");
            message = Loc.T("monitor.lost.logoffMessage");
        }
        else if (Contains(reason, "out of memory") || Contains(reason, "driver") ||
                 Contains(reason, "crash") || Contains(reason, "not ready"))
        {
            title = Loc.T("monitor.lost.serverErrorTitle");
            message = Loc.T("monitor.lost.serverErrorMessage");
        }
        else if (Contains(reason, "denied") || Contains(reason, "privileges") ||
                 Contains(reason, "not allowed"))
        {
            title = Loc.T("monitor.lost.deniedTitle");
            message = Loc.T("monitor.lost.deniedMessage");
        }
        else if (!_wasConnected)
        {
            title = Loc.T("monitor.lost.connectFailedTitle");
            message = string.IsNullOrWhiteSpace(reason)
                ? Loc.T("monitor.lost.connectFailedMessage")
                : reason;
        }
        else
        {
            title = state == 3
                ? Loc.T("monitor.lost.lostTitle")
                : Loc.T("monitor.lost.endedTitle");
            message = string.IsNullOrWhiteSpace(reason)
                ? Loc.T("monitor.lost.lostMessage")
                : reason;
        }

        DisconnectedTitle.Text = title;
        DisconnectedMessage.Text = message;
    }

    private void HideDisconnected()
    {
        DisconnectedOverlay.Visibility = Visibility.Collapsed;
    }

    private static bool Contains(string text, string value) =>
        text.Contains(value, StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------
    // fullscreen

    public void ToggleFullscreen()
    {
        if (!_fullscreen)
        {
            _savedRect = Interop.GetRect(this);
            var screen = System.Windows.Forms.Screen.FromHandle(Interop.Handle(this));

            // no edge resizing in fullscreen
            ResizeMode = ResizeMode.NoResize;
            if (_chrome is not null)
                _chrome.ResizeBorderThickness = new Thickness(0);

            Interop.SetPixels(this, screen.Bounds.X, screen.Bounds.Y,
                              screen.Bounds.Width, screen.Bounds.Height);
            _fullscreen = true;
        }
        else
        {
            ResizeMode = ResizeMode.CanResize;
            if (_chrome is not null)
                _chrome.ResizeBorderThickness = new Thickness(6);

            if (_savedRect.Width > 0 && _savedRect.Height > 0)
                Interop.SetPixels(this, _savedRect.Left, _savedRect.Top,
                                  _savedRect.Width, _savedRect.Height);
            _fullscreen = false;
        }

        HeaderRow.Height = _fullscreen ? new GridLength(0) : new GridLength(HeaderPixels);
        Header.Visibility = _fullscreen ? Visibility.Collapsed : Visibility.Visible;
        UpdateImageLayout();
        Log.WriteRaw("DEBUG", $"monitor {_index + 1}: fullscreen={_fullscreen}");
        LayoutChanged?.Invoke();
    }

    public bool IsFullscreen => _fullscreen;

    /// <summary>Raised when the window is moved/resized/fullscreened (for layout persistence).</summary>
    public event Action? LayoutChanged;

    /// <summary>Window rectangle in device pixels; in fullscreen returns the windowed one.</summary>
    public Interop.RECT WindowedRect => _fullscreen ? _savedRect : Interop.GetRect(this);

    // ------------------------------------------------------------------
    // live settings

    public void SetFitMode(bool stretch)
    {
        _stretch = stretch;
        UpdateImageLayout();
    }

    /// <summary>Applies the client-side FPS cap and bitmap scaling quality (no reconnect).</summary>
    public void SetRendering(int maxFps, string scalingQuality)
    {
        _maxFps = Math.Clamp(maxFps, 10, 120);
        _uiTimer.Interval = TimeSpan.FromMilliseconds(1000.0 / _maxFps);

        _scalingQuality = QualitySettings.NormalizeScaling(scalingQuality);
        var mode = _scalingQuality switch
        {
            "nearest" => BitmapScalingMode.NearestNeighbor,
            "low" => BitmapScalingMode.LowQuality,
            _ => BitmapScalingMode.HighQuality,
        };
        RenderOptions.SetBitmapScalingMode(Frame, mode);
        Log.WriteRaw("DEBUG",
            $"monitor {_index + 1}: rendering fps={_maxFps} scaling={_scalingQuality}");
    }

    /// <summary>True when this window is pinned above other applications.</summary>
    public bool IsAlwaysOnTop => Topmost;

    /// <summary>Pins/unpins this monitor window independently of the others.</summary>
    public void SetAlwaysOnTop(bool value)
    {
        if (Topmost == value)
            return;
        Topmost = value;
        Log.WriteRaw("DEBUG", $"monitor {_index + 1}: always-on-top={value}");
        LayoutChanged?.Invoke();
    }

    public void ToggleAlwaysOnTop() => SetAlwaysOnTop(!Topmost);

    /// <summary>Opens the saved-machine manager from the in-window control bar.</summary>
    public void OpenConnections()
    {
        if (Controller is not null)
            ConnectionsWindow.ShowSingle(Controller);
    }

    /// <summary>Opens the settings window from the in-window control bar.</summary>
    public void OpenSettings()
    {
        if (Controller is not null)
            SettingsWindow.ShowSingle(Controller);
    }

    /// <summary>Requests a reconnect (soft when possible) from the control bar.</summary>
    public void Reconnect() => _reconnect?.Invoke();

    /// <summary>Toggles contain/stretch from the control bar.</summary>
    public void ToggleFit()
    {
        if (Controller is null)
            return;
        var cfg = Controller.Config;
        var stretch = !string.Equals(cfg.FitMode, "stretch", StringComparison.OrdinalIgnoreCase);
        cfg.FitMode = stretch ? "stretch" : "contain";
        Controller.ApplyLive(cfg);
    }

    /// <summary>Makes the remote monitor equal to this window's visible image area.</summary>
    public void SyncMonitorToWindow() => Controller?.SyncMonitorToWindow(this);

    /// <summary>Expands this window's control bar.</summary>
    public void ShowControlBar() => ControlBar.ShowPanel();

    /// <summary>Minimizes only this monitor window (hotkey action).</summary>
    public void MinimizeWindow()
    {
        ControlBar.HideToTail();
        WindowState = WindowState.Minimized;
    }

    /// <summary>Retracts this window's control bar into its tail.</summary>
    public void HideControlBar() => ControlBar.HideToTail();

    /// <summary>Toggles this window's control bar.</summary>
    public void ToggleControlBar() => ControlBar.Toggle();

    /// <summary>Expands the control bar when it is docked to the top edge.</summary>
    public void RevealControlBar() => ControlBar.RevealIfTopDocked();

    /// <summary>True while this window's control bar is expanded.</summary>
    public bool IsControlBarShown => ControlBar.IsShown;

    /// <summary>Reapplies the global control-bar button order/visibility.</summary>
    public void RefreshControlBarButtons() => ControlBar.ApplyButtonSettings();

    public void SetOverlay(bool enabled, Color color, int thickness, string watermark)
    {
        _borderOverlay = enabled;
        _borderColor = color;
        _borderThickness = Math.Clamp(thickness, 1, 16);
        _watermarkText = watermark ?? "";

        OverlayBorder.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        OverlayBorder.BorderBrush = new SolidColorBrush(_borderColor);

        UpdateWatermark();
        UpdateImageLayout();
    }

    private void UpdateWatermark()
    {
        var text = _watermarkText.Trim();
        if (text.Length == 0)
        {
            Watermark.Visibility = Visibility.Collapsed;
            return;
        }

        WatermarkText.Text = text;
        WatermarkText.Foreground = new SolidColorBrush(TextColorFor(_borderColor));
        Watermark.Background = new SolidColorBrush(Color.FromArgb(170, _borderColor.R, _borderColor.G, _borderColor.B));
        Watermark.Visibility = Visibility.Visible;
    }

    private static Color TextColorFor(Color c)
    {
        var lum = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
        return lum > 140 ? Colors.Black : Colors.White;
    }

    // ------------------------------------------------------------------
    // header: drag / double-click / top-edge hover

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleFullscreen();
            return;
        }
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { /* drag interrupted */ }
        }
    }

    private void Header_MouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(Header);
        if (p.Y <= 2 && !_topEdgeHoverAnnounced)
        {
            _topEdgeHoverAnnounced = true;
            (_revealControlBar ?? _toggleControlBar)?.Invoke(this);
        }
        else if (p.Y > 8)
        {
            _topEdgeHoverAnnounced = false;
        }
    }

    // ------------------------------------------------------------------
    // input: mouse

    private Point ToDesktopPoint(Point p)
    {
        var rect = GetImageRect();
        if (rect.IsEmpty)
            return new Point(_remote.X, _remote.Y);

        // clamp inside the image (letterbox margins map to the edge)
        var x = Math.Clamp(p.X, rect.Left, rect.Right - 1);
        var y = Math.Clamp(p.Y, rect.Top, rect.Bottom - 1);
        var rx = (int)((x - rect.X) * _remote.Width / rect.Width);
        var ry = (int)((y - rect.Y) * _remote.Height / rect.Height);
        rx = Math.Clamp(rx, 0, (int)_remote.Width - 1);
        ry = Math.Clamp(ry, 0, (int)_remote.Height - 1);
        return new Point(_remote.X + rx, _remote.Y + ry);
    }

    /// <summary>
    /// Maps a physical screen point to this monitor's remote slice. Returns the
    /// squared distance to the image (0 when inside), so the controller can pick
    /// the window under the cursor or the nearest one while dragging.
    /// </summary>
    internal (double Distance, int X, int Y) MapScreenPointToDesktop(int screenX, int screenY)
    {
        var rect = GetImageRect();
        if (rect.IsEmpty)
            return (double.MaxValue, (int)_remote.X, (int)_remote.Y);

        // ImageHost origin is in physical pixels; convert the cursor to DIPs
        var origin = ImageHost.PointToScreen(new Point(0, 0));
        var dpi = VisualTreeHelper.GetDpi(ImageHost);
        var hostX = (screenX - origin.X) / dpi.DpiScaleX;
        var hostY = (screenY - origin.Y) / dpi.DpiScaleY;

        var dx = hostX < rect.Left ? rect.Left - hostX
               : hostX > rect.Right ? hostX - rect.Right
               : 0;
        var dy = hostY < rect.Top ? rect.Top - hostY
               : hostY > rect.Bottom ? hostY - rect.Bottom
               : 0;
        var distance = dx * dx + dy * dy;

        var clampedX = Math.Clamp(hostX, rect.Left, rect.Right - 0.001);
        var clampedY = Math.Clamp(hostY, rect.Top, rect.Bottom - 0.001);
        var rx = (int)((clampedX - rect.X) * _remote.Width / rect.Width);
        var ry = (int)((clampedY - rect.Y) * _remote.Height / rect.Height);
        rx = Math.Clamp(rx, 0, Math.Max(0, (int)_remote.Width - 1));
        ry = Math.Clamp(ry, 0, Math.Max(0, (int)_remote.Height - 1));
        return (distance, (int)_remote.X + rx, (int)_remote.Y + ry);
    }

    private void ImageHost_MouseMove(object sender, MouseEventArgs e)
    {
        // while a remote button is held, map the global cursor across all monitor
        // windows so the remote window can be dragged to another monitor
        var dragging = e.LeftButton == MouseButtonState.Pressed ||
                       e.RightButton == MouseButtonState.Pressed ||
                       e.MiddleButton == MouseButtonState.Pressed;
        if (dragging && _mapScreenToDesktop is not null)
        {
            var cursor = System.Windows.Forms.Cursor.Position;
            if (_mapScreenToDesktop(cursor.X, cursor.Y, out var mx, out var my))
            {
                _session.SendMouse(PtrFlags.Move, mx, my);
                return;
            }
        }

        var host = e.GetPosition(ImageHost);

        // only the picture area shows the remote cursor; letterbox margins keep the arrow
        var imageRect = GetImageRect();
        var inside = !imageRect.IsEmpty && imageRect.Contains(host);
        if (inside != _cursorOverImage)
        {
            _cursorOverImage = inside;
            ApplyCursor();
        }

        if (_fullscreen)
        {
            // no header in fullscreen: the top edge belongs to the image
            if (host.Y <= 2 && !_topEdgeHoverAnnounced)
            {
                _topEdgeHoverAnnounced = true;
                (_revealControlBar ?? _toggleControlBar)?.Invoke(this);
            }
            else if (host.Y > 8)
            {
                _topEdgeHoverAnnounced = false;
            }
        }

        var p = ToDesktopPoint(host);
        _session.SendMouse(PtrFlags.Move, (int)p.X, (int)p.Y);
    }

    private void ImageHost_MouseDown(object sender, MouseButtonEventArgs e)
    {
        ImageHost.Focus();
        ImageHost.CaptureMouse();

        if (!_cursorOverImage)
        {
            _cursorOverImage = true;
            ApplyCursor();
        }

        var button = e.ChangedButton switch
        {
            MouseButton.Left => PtrFlags.LeftButton,
            MouseButton.Right => PtrFlags.RightButton,
            MouseButton.Middle => PtrFlags.MiddleButton,
            _ => (ushort)0,
        };
        if (button == 0)
            return;

        var p = ToDesktopPoint(e.GetPosition(ImageHost));
        _session.SendMouse((ushort)(PtrFlags.Down | button), (int)p.X, (int)p.Y);
        e.Handled = true;
    }

    private void ImageHost_MouseUp(object sender, MouseButtonEventArgs e)
    {
        ImageHost.ReleaseMouseCapture();

        var point = ToDesktopPoint(e.GetPosition(ImageHost));
        if (_mapScreenToDesktop is not null)
        {
            var cursor = System.Windows.Forms.Cursor.Position;
            if (_mapScreenToDesktop(cursor.X, cursor.Y, out var mx, out var my))
                point = new Point(mx, my);
        }

        ushort flags = e.ChangedButton switch
        {
            MouseButton.Left => PtrFlags.LeftButton,
            MouseButton.Right => PtrFlags.RightButton,
            MouseButton.Middle => PtrFlags.MiddleButton,
            _ => 0,
        };
        if (flags != 0)
            _session.SendMouse(flags, (int)point.X, (int)point.Y);
        e.Handled = true;
    }

    private void ImageHost_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        var p = ToDesktopPoint(e.GetPosition(ImageHost));
        var horizontal = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var delta = Math.Sign(e.Delta) * 120; // one wheel notch

        // RDP encoding: low 8 bits = magnitude, WHEEL_NEGATIVE bit for negative
        ushort flags = horizontal ? PtrFlags.HWheel : PtrFlags.Wheel;
        if (delta < 0)
        {
            flags |= PtrFlags.WheelNegative;
            delta = 0x100 + delta;
        }
        flags |= (ushort)(delta & 0xFF);

        _session.SendMouse(flags, (int)p.X, (int)p.Y);
        e.Handled = true;
    }

    // ------------------------------------------------------------------
    // input: keyboard

    private const uint VkF4 = 0x73;
    private const uint VkEnd = 0x23;
    private const uint VkControl = 0x11;
    private const uint VkMenu = 0x12;

    private int _activeHotkeyVk;
    private string? _activeHotkeyAction;
    private readonly HashSet<int> _pressedKeys = new();
    private static readonly bool TraceKeys =
        Environment.GetEnvironmentVariable("RABBITRDP_TRACE_KEYS") == "1";

    private static MonitorWindow? _activeWindow;

    /// <summary>The monitor window that currently owns the keyboard (null if a dialog is focused).</summary>
    public static MonitorWindow? ActiveWindow => _activeWindow;

    protected override void OnActivated(EventArgs e)
    {
        _activeWindow = this;
        base.OnActivated(e);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        if (ReferenceEquals(_activeWindow, this))
            _activeWindow = null;
        ReleaseAllKeys();
        base.OnDeactivated(e);
    }

    /// <summary>
    /// Called from the low-level hook for every key while this window is active.
    /// Returns true when the key was consumed locally (hook suppresses it).
    /// </summary>
    internal bool HandleKey(uint vk, uint scan, bool extended, bool down)
    {
        var ctrl = KeyboardHook.ControlDown ||
                   KeyboardHook.IsKeyDown(0x11) ||
                   KeyboardHook.IsKeyDown(0xA2) ||
                   KeyboardHook.IsKeyDown(0xA3);
        var alt = KeyboardHook.AltDown ||
                  KeyboardHook.IsKeyDown(0x12) ||
                  KeyboardHook.IsKeyDown(0xA4) ||
                  KeyboardHook.IsKeyDown(0xA5);
        var shift = KeyboardHook.ShiftDown ||
                    KeyboardHook.IsKeyDown(0x10) ||
                    KeyboardHook.IsKeyDown(0xA0) ||
                    KeyboardHook.IsKeyDown(0xA1);
        var win = KeyboardHook.WinDown ||
                  KeyboardHook.IsKeyDown(0x5B) ||
                  KeyboardHook.IsKeyDown(0x5C);

        if (TryHandleHotkey((int)vk, ctrl, alt, shift, win, down))
            return true;

        // RDP's replacement for the local Secure Attention Sequence
        if (ctrl && alt && vk == VkEnd)
        {
            if (down)
                SendCtrlAltDelete();
            return true;
        }

        // keep Alt+F4 local (standard way to close the client window)
        if (alt && vk == VkF4)
        {
            if (down)
                RunLocal("Alt+F4 close", Close);
            return true;
        }

        if (scan == 0)
            return false;
        ForwardKey(vk, scan, extended, down);
        return true;
    }

    /// <summary>Matches a key event against the current hotkey map and runs the action.</summary>
    private bool TryHandleHotkey(int vk, bool ctrl, bool alt, bool shift, bool win, bool down)
    {
        var map = Controller?.Hotkeys;
        if (map is null)
            return false;

        if (down)
        {
            if (_activeHotkeyAction is not null && vk == _activeHotkeyVk)
                return true;

            var action = map.Match(vk, ctrl, alt, shift, win);
            if (action is null)
                return false;

            _activeHotkeyAction = action;
            _activeHotkeyVk = vk;
            ExecuteHotkey(action);
            return true;
        }

        if (_activeHotkeyAction is not null && vk == _activeHotkeyVk)
        {
            _activeHotkeyAction = null;
            _activeHotkeyVk = 0;
            return true;
        }

        return false;
    }

    private void ExecuteHotkey(string action)
    {
        switch (action)
        {
            case HotkeyCatalog.ToggleControlBar:
                RunLocal("hotkey control bar", () => _toggleControlBar?.Invoke(this));
                break;
            case HotkeyCatalog.ToggleFullscreen:
                RunLocal("hotkey fullscreen", ToggleFullscreen);
                break;
            case HotkeyCatalog.MinimizeWindow:
                RunLocal("hotkey minimize window", MinimizeWindow);
                break;
            case HotkeyCatalog.ToggleDebugPreview:
                RunLocal("hotkey debug preview", () => _toggleDebug?.Invoke());
                break;
        }
    }

    /// <summary>Runs a local action outside the low-level hook callback.</summary>
    private void RunLocal(string description, Action action)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            Log.WriteRaw("DEBUG", $"local shortcut: {description}");
            action();
        }), System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>Forwards one hardware scan code to the remote session.</summary>
    internal void ForwardKey(uint vk, uint scan, bool extended, bool down)
    {
        if (scan == 0)
            return;

        // Windows keys are always E0-prefixed; force the bit in case the hook
        // reports them without LLKHF_EXTENDED.
        if (vk is 0x5B or 0x5C or 0x5D or 0xA3 or 0xA5)
            extended = true;

        // Right Shift is scan 0x36 without the E0 prefix. The low-level hook
        // reports it as extended, which the server decodes as numpad divide,
        // so right shift would stop working. Force it back to non-extended.
        if (vk == 0xA1 || scan == 0x36)
            extended = false;

        var key = (int)(scan & 0xFF) | (extended ? 0x100 : 0);
        var repeat = false;
        if (down)
            repeat = !_pressedKeys.Add(key);
        else
            _pressedKeys.Remove(key);

        var flags = (ushort)((down ? KbdFlags.Down : KbdFlags.Release) |
                             (repeat ? KbdFlags.Repeat : 0) |
                             (extended ? KbdFlags.Extended : 0));
        _session.SendKeyboard(flags, (ushort)scan);

        if (TraceKeys)
        {
            // opt-in diagnostics; never do I/O inside the low-level hook
            Dispatcher.BeginInvoke(new Action(() =>
                Log.WriteRaw("DEBUG", $"key vk=0x{vk:X2} scan=0x{scan:X2} ext={extended} down={down} flags=0x{flags:X4}")),
                System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    /// <summary>Sends releases for everything we forwarded (prevents stuck keys on focus loss).</summary>
    private void ReleaseAllKeys()
    {
        _activeHotkeyAction = null;
        _activeHotkeyVk = 0;
        foreach (var key in _pressedKeys)
        {
            var scan = (ushort)(key & 0xFF);
            var extended = (key & 0x100) != 0;
            _session.SendKeyboard((ushort)(KbdFlags.Release | (extended ? KbdFlags.Extended : 0)), scan);
        }
        _pressedKeys.Clear();
    }

    private void SendCtrlAltDelete()
    {
        // Ctrl and Alt are already held (and forwarded) on the remote side,
        // so only Delete has to be injected here.
        _session.SendKeyboard(KbdFlags.Down | KbdFlags.Extended, 0x53);
        _session.SendKeyboard(KbdFlags.Release | KbdFlags.Extended, 0x53);
    }

    // fallback path used only when the low-level hook could not be installed
    private static readonly HashSet<Key> ExtendedKeys =
    [
        Key.Up, Key.Down, Key.Left, Key.Right,
        Key.Insert, Key.Delete, Key.Home, Key.End,
        Key.PageUp, Key.PageDown,
        Key.RightCtrl, Key.RightAlt, Key.LWin, Key.RWin,
        Key.Divide, Key.Enter,
    ];

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (KeyboardHook.IsInstalled)
            return;

        base.OnPreviewKeyDown(e);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var win = (Keyboard.Modifiers & ModifierKeys.Windows) != 0;
        var vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk != 0 && TryHandleHotkey(vk, ctrl, alt, shift, win, down: true))
        {
            e.Handled = true;
            return;
        }

        SendKey(e, down: true);
        e.Handled = true;
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        if (KeyboardHook.IsInstalled)
            return;
        base.OnPreviewKeyUp(e);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var win = (Keyboard.Modifiers & ModifierKeys.Windows) != 0;
        var vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk != 0 && TryHandleHotkey(vk, ctrl, alt, shift, win, down: false))
        {
            e.Handled = true;
            return;
        }

        SendKey(e, down: false);
        e.Handled = true;
    }

    private void SendKey(KeyEventArgs e, bool down)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0)
            return;

        var vsc = Interop.MapVirtualKeyToScan((uint)vk);
        if (vsc == 0)
            return;

        var flags = down ? KbdFlags.Down : KbdFlags.Release;
        if (ExtendedKeys.Contains(key))
            flags |= KbdFlags.Extended;

        _session.SendKeyboard(flags, vsc);
    }
}
