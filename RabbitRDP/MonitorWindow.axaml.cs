using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentIcons.Avalonia;
using RabbitRDP;
using Rdp.Shared;
using SkiaSharp;
using RabbitRDP.Localization;

namespace RabbitRDP;

/// <summary>Maps a physical screen point to the remote desktop (across all monitors).</summary>
internal delegate bool ScreenToDesktopMapper(PixelPoint screen, out int x, out int y);

/// <summary>
/// Window showing one remote monitor. The shared <see cref="FrameBuffer"/> is
/// pushed into a WriteableBitmap; each window crops its own slice of the desktop.
/// </summary>
public sealed partial class MonitorWindow : Window
{
    private const int HeaderPixels = 30;
    private const double ResizeBorder = 6;

    /// <summary>Set by the app once the controller exists.</summary>
    internal static AppController? Controller { get; set; }

    private readonly RdpSession _session;
    private PixelRect _remote; // remote monitor rect in desktop coords
    private int _index;
    private readonly string _profileName;
    private int _lastDisconnectState;
    private string _lastDisconnectInfo = "";    private readonly Action? _toggleDebug;
    private readonly Action<MonitorWindow>? _toggleControlBar;
    private readonly Action<MonitorWindow>? _revealControlBar;
    private readonly Action? _reconnect;
    private readonly ScreenToDesktopMapper? _mapScreenToDesktop;

    private readonly DispatcherTimer _uiTimer;
    private bool _stretch;
    private bool _fullscreen;
    private bool _windowShown;
    private bool _closing;
    private bool _wasConnected;
    private bool _autoReconnectSubscribed;
    private bool _autoReconnectOverlayShown;
    private int _maxFps = 60;
    private string _scalingQuality = "high";
    private Rect _lastImageRect;
    private BitmapInterpolationMode _lastInterpolation = BitmapInterpolationMode.Unspecified;
    private WindowPixels _savedPixels;
    private PixelRect? _pendingPixels;
    private bool _pendingFullscreen;
    private bool _syncingFullscreenState;
    private bool _fullscreenReapplyScheduled;
    private long _lastFrameVersion = -1;
    private WriteableBitmap? _lastBitmap;
    private int _sourceWidth = -1, _sourceHeight = -1;
    private int _sessionState;
    private bool _topEdgeHoverAnnounced;

    private const int BitrateSampleCount = 60;
    private const double BitrateChartWidth = 170;
    private const double BitrateChartHeight = 28;
    private Win32Properties.CustomWndProcHookCallback? _wndProcHook;
    private readonly List<double> _bitrateSamples = new();
    private bool _connectionInfoVisible;
    private DispatcherTimer? _connectionInfoTimer;
    private long _lastMetricsTick;
    private long _lastMetricsBytesReceived;
    private long _lastMetricsFrames;

    // remote cursor (shape received from the RDP server)
    private readonly Dictionary<CursorKey, CursorCacheEntry> _cursorCache = new();
    private CursorUpdate? _cursorUpdate;
    private bool _remoteCursorEnabled = true;
    private bool _cursorOverImage;

    // identification overlay
    private bool _borderOverlay;
    private RgbColor _borderColor = RgbColor.FromArgb(0xFFFF3B30);
    private int _borderThickness = 3;
    private string _watermarkText = "";

    private static readonly IBrush ConnectedBrush = new SolidColorBrush(Color.FromRgb(76, 217, 100));
    private static readonly IBrush ConnectingBrush = new SolidColorBrush(Color.FromRgb(255, 204, 0));
    private static readonly IBrush DisconnectedBrush = new SolidColorBrush(Color.FromRgb(255, 59, 48));
    private static readonly IBrush CapabilityActiveBrush =
        new SolidColorBrush(Color.FromRgb(255, 255, 255));
    private static readonly IBrush CapabilityNegotiatedBrush =
        new SolidColorBrush(Color.FromRgb(160, 160, 168));
    private static readonly IBrush CapabilityInactiveBrush =
        new SolidColorBrush(Color.FromRgb(107, 107, 118));

    private static readonly Cursor ArrowCursor = new(StandardCursorType.Arrow);
    private static readonly Cursor HiddenCursor = new(StandardCursorType.None);

    /// <summary>Constructor required by the Avalonia XAML loader.</summary>
    public MonitorWindow()
        : this(new RdpSession(), new MonitorLayout(), 0, "RabbitRDP") { }

    internal MonitorWindow(RdpSession session, MonitorLayout monitor, int index, string profileName,
                         Action? toggleDebug = null, Action<MonitorWindow>? toggleControlBar = null,
                         bool stretch = false, Action<MonitorWindow>? revealControlBar = null,
                         Action? reconnect = null,
                         ScreenToDesktopMapper? mapScreenToDesktop = null,
                         ControlBarSide panelSide = ControlBarSide.Top, double panelOffset = 0.5,
                         bool panelAlwaysVisible = false)
    {
        InitializeComponent();

        _session = session;
        _remote = new PixelRect(monitor.X, monitor.Y, monitor.Width, monitor.Height);
        _index = index;
        _profileName = profileName;
        _toggleDebug = toggleDebug;
        _toggleControlBar = toggleControlBar;
        _revealControlBar = revealControlBar;
        _reconnect = reconnect;
        _mapScreenToDesktop = mapScreenToDesktop;
        _stretch = stretch;
        PanelSide = ConfigLoader.ParsePanelSide(ConfigLoader.ToConfigValue(panelSide));
        PanelOffset = ConfigLoader.NormalizePanelOffset(panelOffset);
        IsPanelAlwaysVisible = panelAlwaysVisible;
        ControlBar.Attach(this);

        // persist window geometry after a move/resize (debounced by the controller)
        PositionChanged += (_, _) => LayoutChanged?.Invoke();
        Resized += (_, _) => LayoutChanged?.Invoke();

        Title = Loc.F("{0} — монитор {1}", profileName, index + 1);
        TitleText.Text = Loc.F("{0}  ·  монитор {1}  ({2}×{3})", profileName, index + 1,
            monitor.Width, monitor.Height);
        Loc.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => Loc.LanguageChanged -= OnLanguageChanged;

        MinimizeButton.Click += (_, _) => MinimizeWindow();
        FullscreenButton.Click += (_, _) => ToggleFullscreen();
        CloseButton.Click += (_, _) => Close();
        OverlayReconnectButton.Click += (_, _) => _reconnect?.Invoke();
        OverlayCancelAutoReconnectButton.Click += (_, _) =>
            Controller?.CancelAutoReconnect("overlay button");
        OverlayCloseButton.Click += (_, _) => Close();

        var autoReconnect = Controller?.AutoReconnect;
        if (autoReconnect is not null)
        {
            autoReconnect.Changed += OnAutoReconnectChanged;
            _autoReconnectSubscribed = true;
        }

        ImageHost.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty)
                UpdateImageLayout();
        };
        ImageHost.PointerExited += (_, e) =>
        {
            // While a remote button is held the pointer may leave the host
            // (cross-monitor drag) and Avalonia drops the pointer-over element.
            // Keep the last remote shape until the button is released.
            if (!_cursorOverImage || e.Pointer.Captured is not null)
                return;
            _cursorOverImage = false;
            ApplyCursor();
        };

        // poll the session version at ~60 Hz; UpdateBitmap() pushes only dirty rects
        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _uiTimer.Tick += (_, _) => OnFrameAvailable();

        Loaded += (_, _) =>
        {
            _windowShown = true;
            if (OperatingSystem.IsWindows() && _wndProcHook is null)
            {
                _wndProcHook = OnWin32WndProc;
                Win32Properties.AddWndProcHookCallback(this, _wndProcHook);
            }
            // apply the saved geometry once more: on X11 the window manager may
            // have reparented the window after the first request
            if (_pendingPixels is { } pending)
            {
                _pendingPixels = null;
                ApplyPixels(pending);
            }
            UpdateImageLayout();
            _uiTimer.Start();
            // let the window finish its first layout pass before switching states
            Dispatcher.UIThread.Post(ApplyPendingFullscreen, DispatcherPriority.Background);
            Log.WriteRaw("INFO", $"monitor {_index + 1}: window shown, size {ClientSize.Width:F0}×{ClientSize.Height:F0}");
        };
        Closed += (_, _) =>
        {
            _closing = true;
            if (_wndProcHook is not null)
            {
                Win32Properties.RemoveWndProcHookCallback(this, _wndProcHook);
                _wndProcHook = null;
            }
            if (ReferenceEquals(_activeWindow, this))
                _activeWindow = null;
            ReleaseAllKeys();
            _uiTimer.Stop();
            StopConnectionInfoTimer();
            PropertyChanged -= OnWindowPropertyChanged;
            if (_autoReconnectSubscribed)
            {
                var autoReconnect = Controller?.AutoReconnect;
                if (autoReconnect is not null)
                    autoReconnect.Changed -= OnAutoReconnectChanged;
                _autoReconnectSubscribed = false;
            }
            session.DesktopResized -= OnDesktopResized;
            session.StateChanged -= OnSessionStateChanged;
            session.CursorChanged -= OnCursorChanged;
            session.CapabilitiesChanged -= OnCapabilitiesChanged;
            foreach (var entry in _cursorCache.Values)
                entry.Dispose();
            _cursorCache.Clear();
            Log.WriteRaw("INFO", $"monitor {_index + 1}: window closed");
        };

        session.DesktopResized += OnDesktopResized;
        session.StateChanged += OnSessionStateChanged;
        session.CursorChanged += OnCursorChanged;
        session.CapabilitiesChanged += OnCapabilitiesChanged;

        PropertyChanged += OnWindowPropertyChanged;

        UpdateCapabilities();

        Activated += (_, _) =>
        {
            _activeWindow = this;
            Platform.GlobalKeyboardHook.SetActive(true);
        };
        Deactivated += (_, _) =>
        {
            if (ReferenceEquals(_activeWindow, this))
                _activeWindow = null;
            ReleaseAllKeys();
            // another monitor may activate in the same focus transition
            Dispatcher.UIThread.Post(() =>
                Platform.GlobalKeyboardHook.SetActive(_activeWindow is not null));
        };

        AddHandler(PointerPressedEvent, OnChromePointerPressed, RoutingStrategies.Tunnel);
    }

    /// <summary>True once the window is attached to the visual tree.</summary>
    public bool IsWindowShown => _windowShown;

    /// <summary>Places the window on its local screen, centered, scaled to ~90% of the work area.</summary>
    public void PlaceOnScreen()
    {
        var screens = Screens.All;
        var screen = _index < screens.Count ? screens[_index] : Screens.Primary;
        if (screen is null)
            return;

        var work = screen.WorkingArea;
        var scale = screen.Scaling <= 0 ? 1 : screen.Scaling;
        var scaleFactor = Math.Min(1.0, Math.Min(
            work.Width * 0.9 / _remote.Width,
            (work.Height - HeaderPixels * scale) * 0.9 / _remote.Height));
        var width = Math.Max(420, (int)(_remote.Width * scaleFactor));
        var height = Math.Max(230, (int)(HeaderPixels * scale + _remote.Height * scaleFactor));
        var x = work.X + Math.Max(0, (work.Width - width) / 2);
        var y = work.Y + Math.Max(0, (work.Height - height) / 2);

        SetWindowPixels(x, y, width, height);
        Log.WriteRaw("DEBUG", $"monitor {_index + 1}: placed at {x},{y} {width}×{height}");
    }

    /// <summary>Index of this window in the session's monitor list.</summary>
    public int Index => _index;

    /// <summary>Title shown in the window switcher.</summary>
    public string DisplayTitle => Loc.F("{0} — монитор {1}", _profileName, _index + 1);

    /// <summary>Current remote frame slice; used as the window-switcher preview.</summary>
    public IImage? PreviewSource => Frame.Source;

    /// <summary>
    /// Points this window at another remote monitor slice without recreating it.
    /// Used by the live topology path after the server adopted a new layout.
    /// </summary>
    public void SetMonitor(MonitorLayout monitor, int index)
    {
        _remote = new PixelRect(monitor.X, monitor.Y, monitor.Width, monitor.Height);
        _index = index;
        Title = Loc.F("{0} — монитор {1}", _profileName, _index + 1);
        TitleText.Text = Loc.F("{0}  ·  монитор {1}  ({2}×{3})", _profileName, _index + 1,
            monitor.Width, monitor.Height);
        UpdateImageLayout();
        Log.WriteRaw("DEBUG",
            $"monitor {_index + 1}: slice updated to {monitor.Width}×{monitor.Height} at {monitor.X},{monitor.Y}");
    }

    /// <summary>Current control-bar dock side (persisted with the window layout).</summary>
    public ControlBarSide PanelSide { get; private set; }

    /// <summary>Current control-bar position along the docked side, 0..1.</summary>
    public double PanelOffset { get; private set; }

    /// <summary>True while this window's control bar is pinned expanded.</summary>
    public bool IsPanelAlwaysVisible { get; private set; }

    /// <summary>Pins the control bar expanded or restores auto-hide (persisted with the window).</summary>
    public void SetPanelAlwaysVisible(bool value)
    {
        if (IsPanelAlwaysVisible == value)
            return;
        IsPanelAlwaysVisible = value;
        ControlBar.SetAlwaysVisible(value);
        Log.WriteRaw("DEBUG",
            $"monitor {_index + 1}: control bar always-visible={value}");
        LayoutChanged?.Invoke();
    }

    public void TogglePanelAlwaysVisible() => SetPanelAlwaysVisible(!IsPanelAlwaysVisible);

    /// <summary>Stores a new control-bar placement and schedules a config save.</summary>
    public void SetPanelPlacement(ControlBarSide side, double offset)
    {
        var normalizedSide = ConfigLoader.ParsePanelSide(ConfigLoader.ToConfigValue(side));
        var normalizedOffset = ConfigLoader.NormalizePanelOffset(offset);
        if (PanelSide == normalizedSide &&
            Math.Abs(PanelOffset - normalizedOffset) < 0.0001)
            return;

        PanelSide = normalizedSide;
        PanelOffset = normalizedOffset;
        Log.WriteRaw("DEBUG",
            $"monitor {_index + 1}: control bar dock={ConfigLoader.ToConfigValue(normalizedSide)} offset={normalizedOffset:F3}");
        LayoutChanged?.Invoke();
    }

    /// <summary>Visible image area of this window in physical pixels.</summary>
    public (int Width, int Height) GetVisibleImageSizePixels()
    {
        var dpi = RenderScale;
        var width = (int)Math.Round(ImageHost.Bounds.Width * dpi);
        var height = (int)Math.Round(ImageHost.Bounds.Height * dpi);
        return (Math.Max(0, width), Math.Max(0, height));
    }

    private double RenderScale => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;

    // ------------------------------------------------------------------
    // window placement

    /// <summary>Sets the window rectangle in physical pixels.</summary>
    public void SetWindowPixels(int x, int y, int width, int height)
    {
        var pixels = new PixelRect(x, y, width, height);
        if (!_windowShown)
            _pendingPixels = pixels;
        ApplyPixels(pixels);
    }

    private void ApplyPixels(PixelRect pixels)
    {
        if (Platform.WindowPlacementService.TryPlace(this, pixels))
            return;

        // Wayland and other backends have no absolute placement; do the best we can.
        var scaling = RenderScale;
        if (scaling <= 0)
            scaling = 1;
        Position = new PixelPoint(pixels.X, pixels.Y);
        Width = Math.Max(1, pixels.Width / scaling);
        Height = Math.Max(1, pixels.Height / scaling);
    }

    /// <summary>Window rectangle in device pixels; in fullscreen returns the windowed one.</summary>
    public WindowPixels WindowedPixels => _fullscreen ? _savedPixels : CurrentPixels();

    private WindowPixels CurrentPixels()
    {
        if (Platform.WindowPlacementService.TryGetBounds(this, out var native))
            return new WindowPixels(native.X, native.Y, native.Width, native.Height);

        var scaling = RenderScale;
        if (scaling <= 0)
            scaling = 1;
        return new WindowPixels(Position.X, Position.Y,
                                (int)Math.Round(ClientSize.Width * scaling),
                                (int)Math.Round(ClientSize.Height * scaling));
    }

    // ------------------------------------------------------------------
    // layout

    private Rect GetImageRect()
    {
        var hostW = ImageHost.Bounds.Width;
        var hostH = ImageHost.Bounds.Height;
        if (hostW <= 0 || hostH <= 0 || _remote.Width <= 0 || _remote.Height <= 0)
            return default;

        if (_stretch)
            return new Rect(0, 0, hostW, hostH);

        var scale = Math.Min(hostW / _remote.Width, hostH / _remote.Height);
        var w = Math.Max(1, _remote.Width * scale);
        var h = Math.Max(1, _remote.Height * scale);
        return SnapToPixels(new Rect((hostW - w) / 2, (hostH - h) / 2, w, h));
    }

    /// <summary>
    /// Aligns the image rectangle to whole physical pixels. Fractional offsets
    /// force Skia to resample the bitmap even at 1:1 and make the picture soft.
    /// </summary>
    private Rect SnapToPixels(Rect rect)
    {
        var dpi = RenderScale;
        if (dpi <= 0)
            return rect;

        var x = Math.Round(rect.X * dpi) / dpi;
        var y = Math.Round(rect.Y * dpi) / dpi;
        var w = Math.Max(1 / dpi, Math.Round(rect.Width * dpi) / dpi);
        var h = Math.Max(1 / dpi, Math.Round(rect.Height * dpi) / dpi);
        return new Rect(x, y, w, h);
    }

    private void UpdateImageLayout()
    {
        var rect = GetImageRect();
        if (rect.Width <= 0 || rect.Height <= 0)
            return;

        Canvas.SetLeft(Frame, rect.X);
        Canvas.SetTop(Frame, rect.Y);
        Frame.Width = rect.Width;
        Frame.Height = rect.Height;

        var th = Math.Clamp(_borderThickness, 1, 16);
        Canvas.SetLeft(OverlayBorder, rect.X);
        Canvas.SetTop(OverlayBorder, rect.Y);
        OverlayBorder.Width = rect.Width;
        OverlayBorder.Height = rect.Height;
        OverlayBorder.BorderThickness = new Thickness(th);
        OverlayBorder.BorderBrush = new SolidColorBrush(ToColor(_borderColor));

        Canvas.SetLeft(Watermark, rect.X + th + 4);
        Canvas.SetTop(Watermark, rect.Y + th + 4);

        ApplyInterpolation(rect);
        ApplyCursor();

        if (rect != _lastImageRect)
        {
            _lastImageRect = rect;
            var dpi = RenderScale;
            var scale = rect.Width * dpi / Math.Max(1, _remote.Width);
            Log.WriteRaw("DEBUG",
                $"monitor {_index + 1}: image {rect.Width:F0}x{rect.Height:F0} dip, " +
                $"remote {_remote.Width}x{_remote.Height}, scale {scale:F3}, " +
                $"interpolation={_lastInterpolation}");
        }
    }

    /// <summary>
    /// Picks the sharpest sensible filter: no resampling at 1:1, bilinear while
    /// upscaling (Skia's Mitchell is too soft for RDP text) and mipmapped
    /// bilinear while downscaling. Skia's bicubic (<c>HighQuality</c>) rings on
    /// ClearType text, which shows up as coloured halos around glyphs.
    /// </summary>
    private void ApplyInterpolation(Rect rect)
    {
        var dpi = RenderScale;
        var scale = rect.Width * dpi / Math.Max(1, _remote.Width);
        var mode = _scalingQuality switch
        {
            "nearest" => BitmapInterpolationMode.None,
            "low" => BitmapInterpolationMode.LowQuality,
            _ => Math.Abs(scale - 1) < 0.01
                ? BitmapInterpolationMode.None
                : scale > 1
                    ? BitmapInterpolationMode.LowQuality
                    : BitmapInterpolationMode.MediumQuality,
        };

        if (mode == _lastInterpolation)
            return;

        _lastInterpolation = mode;
        RenderOptions.SetBitmapInterpolationMode(Frame, mode);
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
        // native callback runs on the RDP thread; hand the immutable update to the UI
        if (_closing)
            return;
        Dispatcher.UIThread.Post(() =>
        {
            if (_closing)
                return;
            _cursorUpdate = update;
            ApplyCursor();
        }, DispatcherPriority.Render);
    }

    private void ApplyCursor()
    {
        if (!_remoteCursorEnabled || !_cursorOverImage || _cursorUpdate is not { } update)
        {
            SetImageCursor(StandardCursorType.Arrow);
            return;
        }

        switch (update.Kind)
        {
            case CursorKind.Hidden:
                SetImageCursor(StandardCursorType.None);
                return;
            case CursorKind.Default:
                SetImageCursor(StandardCursorType.Arrow);
                return;
            case CursorKind.Bitmap when update.Bgra is not null && update.Width > 0 && update.Height > 0:
                break;
            default:
                SetImageCursor(StandardCursorType.Arrow);
                return;
        }

        var rect = GetImageRect();
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            SetImageCursor(StandardCursorType.Arrow);
            return;
        }

        // the image is shown at rect.Width DIPs for _remote.Width remote pixels;
        // cursor resources are physical pixels, so include the current DPI
        var dpi = RenderScale;
        var scaleX = rect.Width * dpi / Math.Max(1, _remote.Width);
        var scaleY = rect.Height * dpi / Math.Max(1, _remote.Height);

        var key = new CursorKey(update.Hash, update.Width, update.Height, update.HotX, update.HotY,
                                (int)Math.Round(scaleX * 1000), (int)Math.Round(scaleY * 1000));
        if (!_cursorCache.TryGetValue(key, out var entry))
        {
            entry = CursorFactory.Create(update.Bgra!, update.Width, update.Height,
                                         update.HotX, update.HotY, scaleX, scaleY);
            if (entry is null)
            {
                SetImageCursor(StandardCursorType.Arrow);
                return;
            }
            // cursor resources are finalised by the platform; keep the cache small
            if (_cursorCache.Count >= 64)
            {
                foreach (var old in _cursorCache.Values)
                    old.Dispose();
                _cursorCache.Clear();
            }
            _cursorCache[key] = entry;
        }

        SetImageCursor(entry.Cursor);
    }

    private void SetImageCursor(StandardCursorType type) =>
        SetImageCursor(type == StandardCursorType.None ? HiddenCursor : ArrowCursor);

    private void SetImageCursor(Cursor cursor)
    {
        if (!ReferenceEquals(ImageHost.Cursor, cursor))
            ImageHost.Cursor = cursor;
        // Frame is the element directly under the mouse over the picture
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

        if (!ReferenceEquals(bitmap, _lastBitmap))
        {
            _lastBitmap = bitmap;
            _sourceWidth = bitmap.PixelSize.Width;
            _sourceHeight = bitmap.PixelSize.Height;
            UpdateFrameSource();
        }

        // Avalonia does not invalidate an Image when the pixels behind the same
        // WriteableBitmap change; without this the window only updates on resize.
        Frame.InvalidateVisual();
    }

    private void UpdateFrameSource()
    {
        if (_lastBitmap is null)
        {
            Frame.Source = null;
            return;
        }

        var x = Math.Clamp(_remote.X, 0, Math.Max(0, _sourceWidth - 1));
        var y = Math.Clamp(_remote.Y, 0, Math.Max(0, _sourceHeight - 1));
        var w = Math.Min(_remote.Width, Math.Max(1, _sourceWidth - x));
        var h = Math.Min(_remote.Height, Math.Max(1, _sourceHeight - y));
        Frame.Source = new CroppedBitmap(_lastBitmap, new PixelRect(x, y, w, h));
    }

    private void OnDesktopResized(int width, int height)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_closing)
                return;
            _lastFrameVersion = -1;
            _lastBitmap = null;
            UpdateFrameSource();
            UpdateImageLayout();
            Log.WriteRaw("DEBUG", $"monitor {_index + 1}: desktop resized to {width}×{height}");
        });
    }

    private void OnSessionStateChanged(int state, string info)
    {
        _sessionState = state;
        Dispatcher.UIThread.Post(() =>
        {
            if (_closing)
                return;
            if (state == 2)
            {
                _wasConnected = true;
                _lastDisconnectState = 0;
                _lastDisconnectInfo = "";
                _autoReconnectOverlayShown = false;
                OverlayReconnectButton.IsEnabled = true;
                OverlayCancelAutoReconnectButton.IsVisible = false;
                HideDisconnected();
            }
            else if (CurrentAutoReconnectSnapshot().Active)
            {
                if (!string.IsNullOrWhiteSpace(info))
                {
                    _lastDisconnectInfo = info.Trim();
                    _lastDisconnectState = state;
                }
                else if ((state is 0 or 3) &&
                         !(state == 0 && _lastDisconnectState == 3))
                {
                    _lastDisconnectState = state;
                }
                ShowAutoReconnect(CurrentAutoReconnectSnapshot());
            }
            else if (state == 1)
            {
                // soft reconnect: keep the last frame, show progress if the overlay is open
                OverlayReconnectButton.IsEnabled = false;
                OverlayCancelAutoReconnectButton.IsVisible = false;
                if (DisconnectedOverlay.IsVisible)
                {
                    DisconnectedTitle.Text = Loc.T("Переподключение…");
                    DisconnectedMessage.Text =
                        Loc.T("Восстанавливаем соединение с текущими настройками.");
                }
            }
            else
            {
                OverlayReconnectButton.IsEnabled = true;
                OverlayCancelAutoReconnectButton.IsVisible = false;
                _cursorUpdate = null;
                ApplyCursor();
                ShowDisconnected(state, info);
            }
            UpdateStateDot();
            UpdateCapabilities();
            if (_connectionInfoVisible)
                ResetConnectionInfo();
        });
    }

    private AutoReconnectSnapshot CurrentAutoReconnectSnapshot() =>
        Controller?.AutoReconnect.Snapshot ?? AutoReconnectSnapshot.Inactive;

    private void OnAutoReconnectChanged()
    {
        if (Dispatcher.UIThread.CheckAccess())
            ApplyAutoReconnectOverlay();
        else
            Dispatcher.UIThread.Post(ApplyAutoReconnectOverlay);
    }

    private void ApplyAutoReconnectOverlay()
    {
        if (_closing)
            return;

        var snapshot = CurrentAutoReconnectSnapshot();
        if (snapshot.Active)
        {
            ShowAutoReconnect(snapshot);
            return;
        }

        if (DisconnectedOverlay.IsVisible && !_session.IsConnected)
        {
            OverlayReconnectButton.IsEnabled = true;
            OverlayCancelAutoReconnectButton.IsVisible = false;
            ShowDisconnected(_lastDisconnectState, _lastDisconnectInfo);
        }
    }

    private void ShowAutoReconnect(AutoReconnectSnapshot snapshot)
    {
        DisconnectedTitle.Text = Loc.T("Переподключение…");
        DisconnectedMessage.Text = Loc.F("Попытка {0} · осталось {1} с",
            Math.Max(1, snapshot.Attempt), snapshot.RemainingSeconds);
        OverlayReconnectButton.IsEnabled = false;
        OverlayCancelAutoReconnectButton.IsVisible = true;
        DisconnectedOverlay.IsVisible = true;
        ControlBar.HideToTail();
        if (!_autoReconnectOverlayShown)
        {
            _autoReconnectOverlayShown = true;
            Log.WriteRaw("INFO", $"monitor {_index + 1}: auto-reconnect overlay shown");
        }
    }

    /// <summary>Toggles the per-window connection info overlay.</summary>
    public void ToggleConnectionInfo() => SetConnectionInfoVisible(!_connectionInfoVisible);

    /// <summary>Shows or hides the per-window connection info overlay.</summary>
    public void SetConnectionInfoVisible(bool visible)
    {
        _connectionInfoVisible = visible;
        ConnectionInfoOverlay.IsVisible = visible;
        if (!visible)
        {
            StopConnectionInfoTimer();
            return;
        }

        ResetConnectionInfo();
        _connectionInfoTimer = new DispatcherTimer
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
        BitrateLine.Points = new List<Point>
        {
            new(0, BitrateChartHeight - 1),
            new(BitrateChartWidth, BitrateChartHeight - 1),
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
        var points = new List<Point>();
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
        if (_closing)
            return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!_closing)
                UpdateCapabilities();
        }, DispatcherPriority.Background);
    }

    private void UpdateCapabilities()
    {
        var state = _session.CapabilityState;
        ApplyCapability(AudioPlaybackIcon, state.Resolve(SessionCapabilities.AudioPlayback), Loc.T("Звук"));
        ApplyCapability(AudioCaptureIcon, state.Resolve(SessionCapabilities.AudioCapture),
                        Loc.T("Микрофон"));
        ApplyCapability(ClipboardIcon, state.Resolve(SessionCapabilities.Clipboard),
                        Loc.T("Буфер обмена"));
        ApplyCapability(PrintersIcon, state.Resolve(SessionCapabilities.Printers), Loc.T("Принтеры"));
    }

    private static void ApplyCapability(SymbolIcon icon, CapabilityStatus status, string name)
    {
        var active = status == CapabilityStatus.Available;
        var negotiated = status == CapabilityStatus.Negotiated;
        icon.Foreground = active ? CapabilityActiveBrush
            : negotiated ? CapabilityNegotiatedBrush
            : CapabilityInactiveBrush;
        icon.Opacity = active ? 1.0 : negotiated ? 0.7 : 0.45;
        ToolTip.SetTip(icon, status switch
        {
            CapabilityStatus.Available => Loc.F("{0}: доступно", name),
            CapabilityStatus.Negotiated => Loc.F("{0}: канал готов, обмен ещё не проверен", name),
            CapabilityStatus.DisabledByProfile => Loc.F("{0}: отключено в профиле", name),
            CapabilityStatus.UnsupportedByServer => Loc.F("{0}: сервер не поддерживает", name),
            CapabilityStatus.Pending => Loc.F("{0}: ожидание подключения", name),
            CapabilityStatus.NotImplemented => Loc.F("{0}: не реализовано в клиенте", name),
            _ => name,
        });
    }

    private void UpdateStateDot() => StateDot.Fill = _sessionState switch
    {
        2 => ConnectedBrush,   // connected
        1 => ConnectingBrush,  // connecting
        _ => DisconnectedBrush,
    };

    private void OnLanguageChanged() => Dispatcher.UIThread.Post(() =>
    {
        Title = Loc.F("{0} — монитор {1}", _profileName, _index + 1);
        TitleText.Text = Loc.F("{0}  ·  монитор {1}  ({2}×{3})", _profileName, _index + 1,
            _remote.Width, _remote.Height);
        if (DisconnectedOverlay.IsVisible)
        {
            var snapshot = CurrentAutoReconnectSnapshot();
            if (snapshot.Active)
                ShowAutoReconnect(snapshot);
            else
                ShowDisconnected(_lastDisconnectState, _lastDisconnectInfo);
        }
    });

    private void ShowDisconnected(int state, string info)
    {
        var incoming = info?.Trim() ?? "";
        // Keep the last real reason across an internal srdp_stop() that reports
        // DISCONNECTED without info (e.g. after cancelling an auto-reconnect).
        if (incoming.Length > 0 || string.IsNullOrWhiteSpace(_lastDisconnectInfo))
        {
            _lastDisconnectInfo = incoming;
        }
        var effectiveState = state == 0 && incoming.Length == 0
            ? _lastDisconnectState
            : state;
        _lastDisconnectState = effectiveState;

        var reason = _lastDisconnectInfo;
        var kind = DisconnectReasonClassifier.Classify(effectiveState, reason, _wasConnected);
        string title;
        string message;

        switch (kind)
        {
            case DisconnectReasonKind.AnotherUser:
                title = Loc.T("Подключился другой пользователь");
                message = Loc.T("Сеанс был перехвачен другим подключением. Можно переподключиться или закрыть окно.");
                break;
            case DisconnectReasonKind.IdleTimeout:
                title = Loc.T("Сессия завершена по тайм-ауту");
                message = Loc.T("Сервер завершил сеанс из-за неактивности. Можно переподключиться.");
                break;
            case DisconnectReasonKind.Logoff:
                title = Loc.T("Сеанс завершён");
                message = Loc.T("Пользователь или сервер завершил сеанс. Можно подключиться заново.");
                break;
            case DisconnectReasonKind.ServerError:
                title = Loc.T("Ошибка на стороне сервера");
                message = Loc.T("Сервер не смог продолжить сеанс. Подробности в логе; можно попробовать переподключиться.");
                break;
            case DisconnectReasonKind.AccessDenied:
                title = Loc.T("Доступ запрещён");
                message = Loc.T("Сервер отклонил подключение. Проверьте права учётной записи и политики RDP.");
                break;
            case DisconnectReasonKind.ConnectFailed:
                title = Loc.T("Не удалось подключиться");
                message = string.IsNullOrWhiteSpace(reason)
                    ? Loc.T("Проверьте сеть, адрес и учётные данные.")
                    : reason;
                break;
            default:
                title = effectiveState == 3 ? Loc.T("Соединение разорвано") : Loc.T("Сессия завершена");
                message = string.IsNullOrWhiteSpace(reason)
                    ? Loc.T("Соединение с удалённой машиной потеряно.")
                    : reason;
                break;
        }

        _autoReconnectOverlayShown = false;
        DisconnectedTitle.Text = title;
        DisconnectedMessage.Text = message;
        DisconnectedOverlay.IsVisible = true;
        ControlBar.HideToTail();
        Log.WriteRaw("INFO",
            $"monitor {_index + 1}: disconnected overlay shown ({title})" +
            (string.IsNullOrWhiteSpace(reason) ? "" : $" reason='{reason}'"));
    }

    private void HideDisconnected() => DisconnectedOverlay.IsVisible = false;

    // ------------------------------------------------------------------
    // fullscreen

    /// <summary>Restores a saved layout and fullscreen flag without recapturing geometry.</summary>
    public void RestoreLayout(int x, int y, int width, int height, bool fullscreen)
    {
        _savedPixels = new WindowPixels(x, y, width, height);
        var windowed = new PixelRect(x, y, width, height);
        _pendingPixels = windowed;
        ApplyPixels(windowed);

        _pendingFullscreen = fullscreen;
        if (_windowShown)
            Dispatcher.UIThread.Post(ApplyPendingFullscreen, DispatcherPriority.Background);

        Log.WriteRaw("DEBUG",
            $"monitor {_index + 1}: restore layout {x},{y} {width}×{height} " +
            $"fullscreen={fullscreen} shown={_windowShown} state={WindowState}");
    }

    public void ToggleFullscreen()
    {
        if (!_fullscreen)
        {
            _savedPixels = CurrentPixels();
            SetFullscreenState(true);
        }
        else
        {
            SetFullscreenState(false);
        }
    }

    /// <summary>
    /// The platform can drop WindowState.FullScreen when the window is
    /// minimized/restored or restored from the taskbar. Keep fullscreen sticky
    /// until the user explicitly toggles it off.
    /// </summary>
    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != WindowStateProperty || !_fullscreen || _syncingFullscreenState ||
            _closing)
            return;

        var state = WindowState;
        if (state is WindowState.Minimized or WindowState.FullScreen)
            return;

        if (_fullscreenReapplyScheduled)
            return;

        _fullscreenReapplyScheduled = true;
        Log.WriteRaw("DEBUG",
            $"monitor {_index + 1}: external window state {state} while fullscreen; reapplying");
        Dispatcher.UIThread.Post(() =>
        {
            _fullscreenReapplyScheduled = false;
            if (_closing || !_fullscreen || WindowState == WindowState.Minimized ||
                WindowState == WindowState.FullScreen)
                return;

            _syncingFullscreenState = true;
            try
            {
                WindowState = WindowState.FullScreen;
            }
            finally
            {
                _syncingFullscreenState = false;
            }
        }, DispatcherPriority.Background);
    }

    private void ApplyPendingFullscreen()
    {
        if (!_pendingFullscreen)
            return;
        _pendingFullscreen = false;
        if (!_fullscreen)
            SetFullscreenState(true);
    }

    private void SetFullscreenState(bool fullscreen)
    {
        _fullscreen = fullscreen;
        Log.WriteRaw("DEBUG",
            $"monitor {_index + 1}: set fullscreen={fullscreen}, before state={WindowState}");
        if (fullscreen)
        {
            WindowState = WindowState.FullScreen;
            Header.IsVisible = false;
            RootGrid.RowDefinitions[0].Height = new GridLength(0);
        }
        else
        {
            WindowState = WindowState.Normal;
            Header.IsVisible = true;
            RootGrid.RowDefinitions[0].Height = new GridLength(HeaderPixels);
            if (_savedPixels.Width > 0 && _savedPixels.Height > 0)
            {
                SetWindowPixels(_savedPixels.X, _savedPixels.Y, _savedPixels.Width, _savedPixels.Height);
                // the compositor may still apply the fullscreen->normal transition
                // after this call; reapply once the state change has settled
                var saved = _savedPixels;
                Dispatcher.UIThread.Post(() =>
                {
                    if (!_fullscreen)
                        SetWindowPixels(saved.X, saved.Y, saved.Width, saved.Height);
                }, DispatcherPriority.Background);
            }
        }

        UpdateImageLayout();
        Log.WriteRaw("DEBUG",
            $"monitor {_index + 1}: fullscreen={_fullscreen}, state={WindowState}, " +
            $"client={ClientSize.Width:F0}×{ClientSize.Height:F0}");
        LayoutChanged?.Invoke();
    }

    public bool IsFullscreen => _fullscreen;

    /// <summary>Restores this window after the switcher selected it, preserving fullscreen.</summary>
    public void RestoreFromMinimize()
    {
        if (!IsVisible)
            Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;

        if (_fullscreen && WindowState != WindowState.FullScreen)
        {
            _syncingFullscreenState = true;
            try
            {
                WindowState = WindowState.FullScreen;
            }
            finally
            {
                _syncingFullscreenState = false;
            }
        }

        Activate();
    }

    /// <summary>Raised when the window is moved/resized/fullscreened (for layout persistence).</summary>
    public event Action? LayoutChanged;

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
        var rect = GetImageRect();
        if (rect.Width > 0 && rect.Height > 0)
            ApplyInterpolation(rect);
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
        if (Controller is null)
            return;
        SettingsWindow.ShowSingle(Controller, this, Controller.Config);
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
        if (_closing || WindowState == WindowState.Minimized)
            return;
        ControlBar.HideToTail();
        if (_fullscreen)
            PrepareFullscreenForMinimize();
        WindowState = WindowState.Minimized;
    }

    /// <summary>
    /// Avalonia exits WindowState.FullScreen before minimizing and restores the
    /// old windowed rect, so the taskbar snapshot shows a windowed-size preview.
    /// Flatten fullscreen into a normal window covering the monitor first, then
    /// minimize; the sticky fullscreen logic restores the state afterwards.
    /// </summary>
    private void PrepareFullscreenForMinimize()
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen is null)
            return;

        var bounds = screen.Bounds;
        _syncingFullscreenState = true;
        try
        {
            WindowState = WindowState.Normal;
            SetWindowPixels(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }
        finally
        {
            _syncingFullscreenState = false;
        }

        Log.WriteRaw("DEBUG",
            $"monitor {_index + 1}: flattened fullscreen to " +
            $"{bounds.Width}×{bounds.Height} at {bounds.X},{bounds.Y} for minimize");
    }

    /// <summary>Intercepts a system minimize so fullscreen keeps full-monitor geometry.</summary>
    private nint OnWin32WndProc(nint hWnd, uint msg, nint wParam, nint lParam, ref bool handled)
    {
        const uint WM_SYSCOMMAND = 0x0112;
        const long SC_MINIMIZE = 0xF020;

        if (msg == WM_SYSCOMMAND && (wParam.ToInt64() & 0xFFF0) == SC_MINIMIZE && _fullscreen)
        {
            handled = true;
            Dispatcher.UIThread.Post(MinimizeWindow, DispatcherPriority.Send);
        }

        return 0;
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

    public void SetOverlay(bool enabled, RgbColor color, int thickness, string watermark)
    {
        _borderOverlay = enabled;
        _borderColor = color;
        _borderThickness = Math.Clamp(thickness, 1, 16);
        _watermarkText = watermark ?? "";

        OverlayBorder.IsVisible = enabled;
        OverlayBorder.BorderBrush = new SolidColorBrush(ToColor(_borderColor));

        UpdateWatermark();
        UpdateImageLayout();
    }

    private void UpdateWatermark()
    {
        var text = _watermarkText.Trim();
        if (text.Length == 0)
        {
            Watermark.IsVisible = false;
            return;
        }

        WatermarkText.Text = text;
        WatermarkText.Foreground = new SolidColorBrush(TextColorFor(_borderColor));
        Watermark.Background = new SolidColorBrush(
            Color.FromArgb(170, _borderColor.R, _borderColor.G, _borderColor.B));
        Watermark.IsVisible = true;
    }

    private static Color ToColor(RgbColor c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    private static Color TextColorFor(RgbColor c)
    {
        var lum = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
        return lum > 140 ? Colors.Black : Colors.White;
    }

    // ------------------------------------------------------------------
    // header: drag / double-click / top-edge hover

    private void Header_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(Header).Properties.IsLeftButtonPressed == false)
            return;

        if (e.ClickCount == 2)
        {
            ToggleFullscreen();
            e.Handled = true;
            return;
        }

        if (!_fullscreen)
        {
            try
            {
                BeginMoveDrag(e);
            }
            catch
            {
                // the platform may reject drags (e.g. a tiling compositor)
            }
            e.Handled = true;
        }
    }

    private void Header_PointerMoved(object? sender, PointerEventArgs e)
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
    // window edge resizing (borderless window)

    private void OnChromePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_fullscreen || e.GetCurrentPoint(this).Properties.IsLeftButtonPressed == false)
            return;

        var p = e.GetPosition(this);
        var w = ClientSize.Width;
        var h = ClientSize.Height;
        var left = p.X <= ResizeBorder;
        var right = p.X >= w - ResizeBorder;
        var top = p.Y <= ResizeBorder;
        var bottom = p.Y >= h - ResizeBorder;

        WindowEdge? edge = (left, top, right, bottom) switch
        {
            (true, true, _, _) => WindowEdge.NorthWest,
            (_, true, true, _) => WindowEdge.NorthEast,
            (true, _, _, true) => WindowEdge.SouthWest,
            (_, _, true, true) => WindowEdge.SouthEast,
            (true, _, _, _) => WindowEdge.West,
            (_, _, true, _) => WindowEdge.East,
            (_, true, _, _) => WindowEdge.North,
            (_, _, _, true) => WindowEdge.South,
            _ => null,
        };

        if (edge is { } value)
        {
            try
            {
                BeginResizeDrag(value, e);
            }
            catch
            {
                // resizing is best-effort on compositors without edge dragging
            }
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------
    // input: mouse

    private Point ToDesktopPoint(Point p)
    {
        var rect = GetImageRect();
        if (rect.Width <= 0 || rect.Height <= 0)
            return new Point(_remote.X, _remote.Y);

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
    internal (double Distance, int X, int Y) MapScreenPointToDesktop(PixelPoint screen)
    {
        var rect = GetImageRect();
        if (rect.Width <= 0 || rect.Height <= 0)
            return (double.MaxValue, _remote.X, _remote.Y);

        var origin = ImageHost.PointToScreen(new Point(0, 0));
        var dpi = RenderScale;
        var hostX = (screen.X - origin.X) / dpi;
        var hostY = (screen.Y - origin.Y) / dpi;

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
        return (distance, _remote.X + rx, _remote.Y + ry);
    }

    private void ImageHost_PointerMoved(object? sender, PointerEventArgs e)
    {
        var point = e.GetCurrentPoint(ImageHost);
        var dragging = point.Properties.IsLeftButtonPressed ||
                       point.Properties.IsRightButtonPressed ||
                       point.Properties.IsMiddleButtonPressed;

        // while a remote button is held, map the global cursor across all monitor
        // windows so the remote window can be dragged to another monitor
        if (dragging && _mapScreenToDesktop is not null)
        {
            var hostPos = e.GetPosition(ImageHost);
            var screen = ImageHost.PointToScreen(hostPos);
            if (_mapScreenToDesktop(screen, out var mx, out var my))
            {
                _session.SendMouse(PtrFlags.Move, mx, my);
                return;
            }
        }

        var host = e.GetPosition(ImageHost);

        // only the picture area shows the remote cursor; letterbox margins keep the arrow
        var imageRect = GetImageRect();
        var inside = imageRect.Width > 0 && imageRect.Contains(host);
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

    private void ImageHost_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        Focus();

        // Avalonia 11.3 takes the cursor from the pointer-over element. While
        // the capture is held by a parent, the element under the pointer is no
        // longer reported as pointer-over (GetEffectivePointerOverElement
        // returns null), so remote cursor updates stop until the button is
        // released. Capturing the element the pointer is actually over keeps
        // the pointer-over element valid during drag and drop.
        e.Pointer.Capture(e.Source as IInputElement ?? ImageHost);

        if (!_cursorOverImage)
        {
            _cursorOverImage = true;
            ApplyCursor();
        }

        var kind = e.GetCurrentPoint(ImageHost).Properties.PointerUpdateKind;
        var button = kind switch
        {
            PointerUpdateKind.LeftButtonPressed => PtrFlags.LeftButton,
            PointerUpdateKind.RightButtonPressed => PtrFlags.RightButton,
            PointerUpdateKind.MiddleButtonPressed => PtrFlags.MiddleButton,
            _ => (ushort)0,
        };
        if (button == 0)
            return;

        var p = ToDesktopPoint(e.GetPosition(ImageHost));
        _session.SendMouse((ushort)(PtrFlags.Down | button), (int)p.X, (int)p.Y);
        e.Handled = true;
    }

    private void ImageHost_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        e.Pointer.Capture(null);

        // restore the local cursor according to where the button was released
        var hostPoint = e.GetPosition(ImageHost);
        var imageRect = GetImageRect();
        var inside = imageRect.Width > 0 && imageRect.Contains(hostPoint);
        if (inside != _cursorOverImage)
        {
            _cursorOverImage = inside;
            ApplyCursor();
        }

        var point = ToDesktopPoint(e.GetPosition(ImageHost));
        if (_mapScreenToDesktop is not null)
        {
            var hostPos = e.GetPosition(ImageHost);
            var screen = ImageHost.PointToScreen(hostPos);
            if (_mapScreenToDesktop(screen, out var mx, out var my))
                point = new Point(mx, my);
        }

        var kind = e.GetCurrentPoint(ImageHost).Properties.PointerUpdateKind;
        ushort flags = kind switch
        {
            PointerUpdateKind.LeftButtonReleased => PtrFlags.LeftButton,
            PointerUpdateKind.RightButtonReleased => PtrFlags.RightButton,
            PointerUpdateKind.MiddleButtonReleased => PtrFlags.MiddleButton,
            _ => (ushort)0,
        };
        if (flags != 0)
            _session.SendMouse(flags, (int)point.X, (int)point.Y);
        e.Handled = true;
    }

    private void ImageHost_PointerWheel(object? sender, PointerWheelEventArgs e)
    {
        var p = ToDesktopPoint(e.GetPosition(ImageHost));
        var horizontal = e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.Delta.X != 0;
        var sign = horizontal
            ? Math.Sign(e.Delta.X == 0 ? e.Delta.Y : e.Delta.X)
            : Math.Sign(e.Delta.Y);
        var delta = sign * 120; // one wheel notch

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

    private int _activeHotkeyVk;
    private string? _activeHotkeyAction;
    private readonly HashSet<int> _pressedKeys = new();
    private readonly object _keySync = new();
    private static readonly bool TraceKeys =
        Environment.GetEnvironmentVariable("RABBITRDP_TRACE_KEYS") == "1";

    private static MonitorWindow? _activeWindow;

    /// <summary>The monitor window that currently owns the keyboard (null if a dialog is focused).</summary>
    public static MonitorWindow? ActiveWindow => _activeWindow;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        // the Windows hook already receives every key and forwards it
        if (Platform.GlobalKeyboardHook.CapturesAllKeys)
            return;

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var win = e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        var vk = HotkeyKeyMap.FromKey(e.Key);
        if (vk != 0 && TryHandleHotkey(vk, ctrl, alt, shift, win, down: true))
        {
            e.Handled = true;
            return;
        }

        // RDP's replacement for the local Secure Attention Sequence
        if (ctrl && alt && e.Key == Key.End)
        {
            SendCtrlAltDelete();
            e.Handled = true;
            return;
        }

        // keep Alt+F4 local (standard way to close the client window)
        if (alt && e.Key == Key.F4)
        {
            RunLocal("Alt+F4 close", Close);
            e.Handled = true;
            return;
        }

        if (ForwardKey(e.PhysicalKey, down: true))
            e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);

        if (Platform.GlobalKeyboardHook.CapturesAllKeys)
            return;

        var vk = HotkeyKeyMap.FromKey(e.Key);
        if (vk != 0 && TryHandleHotkey(
                vk,
                e.KeyModifiers.HasFlag(KeyModifiers.Control),
                e.KeyModifiers.HasFlag(KeyModifiers.Alt),
                e.KeyModifiers.HasFlag(KeyModifiers.Shift),
                e.KeyModifiers.HasFlag(KeyModifiers.Meta),
                down: false))
        {
            e.Handled = true;
            return;
        }

        if (ForwardKey(e.PhysicalKey, down: false))
            e.Handled = true;
    }

    /// <summary>Runs a local action outside the key handler.</summary>
    private void RunLocal(string description, Action action) =>
        Dispatcher.UIThread.Post(() =>
        {
            Log.WriteRaw("DEBUG", $"local shortcut: {description}");
            action();
        }, DispatcherPriority.Input);

    /// <summary>
    /// Handles one key from the platform hook. Returns true when the key was
    /// consumed (forwarded or handled as a local shortcut).
    /// </summary>
    internal bool HandleKey(uint vk, ushort scan, bool extended, bool down,
                            bool ctrl, bool alt, bool shift, bool win)
    {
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

        // Windows keys are always E0-prefixed; force the bit when the hook
        // reports them without the extended flag.
        if (vk is 0x5B or 0x5C or 0x5D or 0xA3 or 0xA5)
            extended = true;

        // Right Shift is scan 0x36 without the E0 prefix. The low-level hook
        // reports it as extended, which the server decodes as numpad divide,
        // so right shift would stop working. Force it back to non-extended.
        if (vk == 0xA1 || scan == 0x36)
            extended = false;

        ForwardScan(scan, extended, down);
        return true;
    }

    /// <summary>Matches a key event against the current hotkey map and runs the action.</summary>
    private bool TryHandleHotkey(int vk, bool ctrl, bool alt, bool shift, bool win, bool down)
    {
        if (Controller?.HandleGlobalHotkey((uint)vk, ctrl, alt, shift, win, down) == true)
            return true;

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

    /// <summary>Forwards an already decoded scan code (used by X11 grabs).</summary>
    internal void HandleScanKey(ushort scan, bool extended, bool down)
    {
        if (scan != 0)
            ForwardScan(scan, extended, down);
    }

    /// <summary>Forwards one hardware scan code to the remote session.</summary>
    internal bool ForwardKey(PhysicalKey physicalKey, bool down)
    {
        if (!KeyMap.TryMap(physicalKey, out var scan, out var extended) || scan == 0)
            return false;

        ForwardScan(scan, extended, down);
        return true;
    }

    private void ForwardScan(ushort scan, bool extended, bool down)
    {
        var key = (int)(scan & 0xFF) | (extended ? 0x100 : 0);
        var repeat = false;
        lock (_keySync)
        {
            if (down)
                repeat = !_pressedKeys.Add(key);
            else
                _pressedKeys.Remove(key);
        }

        var flags = (ushort)((down ? KbdFlags.Down : KbdFlags.Release) |
                             (repeat ? KbdFlags.Repeat : 0) |
                             (extended ? KbdFlags.Extended : 0));
        _session.SendKeyboard(flags, scan);

        if (TraceKeys)
        {
            Dispatcher.UIThread.Post(() =>
                Log.WriteRaw("DEBUG",
                    $"key scan=0x{scan:X2} ext={extended} down={down} flags=0x{flags:X4}"),
                DispatcherPriority.Background);
        }
    }

    /// <summary>Sends releases for everything we forwarded (prevents stuck keys on focus loss).</summary>
    private void ReleaseAllKeys()
    {
        _activeHotkeyAction = null;
        _activeHotkeyVk = 0;
        lock (_keySync)
        {
            foreach (var key in _pressedKeys)
            {
                var scan = (ushort)(key & 0xFF);
                var extended = (key & 0x100) != 0;
                _session.SendKeyboard((ushort)(KbdFlags.Release | (extended ? KbdFlags.Extended : 0)), scan);
            }
            _pressedKeys.Clear();
        }
    }

    /// <summary>
    /// Injects a predefined combination into the session. Needed on Wayland,
    /// where a global keyboard hook cannot capture Win/Alt+Tab.
    /// </summary>
    public void SendCombo(RemoteCombo combo)
    {
        switch (combo)
        {
            case RemoteCombo.Win:
                SendScan(0x5B, extended: true, down: true);
                SendScan(0x5B, extended: true, down: false);
                break;

            case RemoteCombo.AltTab:
                SendScan(0x38, extended: false, down: true);  // Alt
                SendScan(0x0F, extended: false, down: true);  // Tab
                SendScan(0x0F, extended: false, down: false);
                SendScan(0x38, extended: false, down: false);
                break;

            case RemoteCombo.CtrlEsc:
                SendScan(0x1D, extended: false, down: true);  // Ctrl
                SendScan(0x01, extended: false, down: true);  // Esc
                SendScan(0x01, extended: false, down: false);
                SendScan(0x1D, extended: false, down: false);
                break;

            case RemoteCombo.CtrlAltDelete:
                SendScan(0x1D, extended: false, down: true);  // Ctrl
                SendScan(0x38, extended: false, down: true);  // Alt
                SendScan(0x53, extended: true, down: true);   // Delete
                SendScan(0x53, extended: true, down: false);
                SendScan(0x38, extended: false, down: false);
                SendScan(0x1D, extended: false, down: false);
                break;
        }
    }

    private void SendScan(ushort scan, bool extended, bool down) =>
        _session.SendKeyboard(
            (ushort)((down ? KbdFlags.Down : KbdFlags.Release) |
                     (extended ? KbdFlags.Extended : 0)), scan);

    private void SendCtrlAltDelete()
    {
        // Ctrl and Alt are already held (and forwarded) on the remote side,
        // so only Delete has to be injected here.
        _session.SendKeyboard(KbdFlags.Down | KbdFlags.Extended, 0x53);
        _session.SendKeyboard(KbdFlags.Release | KbdFlags.Extended, 0x53);
    }

    // ------------------------------------------------------------------
    // cursor factory

    private sealed class CursorCacheEntry : IDisposable
    {
        public CursorCacheEntry(Cursor cursor, Bitmap bitmap)
        {
            Cursor = cursor;
            Bitmap = bitmap;
        }

        public Cursor Cursor { get; }
        public Bitmap Bitmap { get; }

        public void Dispose()
        {
            Cursor.Dispose();
            Bitmap.Dispose();
        }
    }

    private static class CursorFactory
    {
        public static CursorCacheEntry? Create(byte[] bgra, int width, int height,
                                               int hotX, int hotY, double scaleX, double scaleY)
        {
            try
            {
                var sw = Math.Max(1, (int)Math.Round(width * scaleX));
                var sh = Math.Max(1, (int)Math.Round(height * scaleY));
                var scaled = Resize(bgra, width, height, sw, sh);

                var bitmap = new WriteableBitmap(new PixelSize(sw, sh), new Vector(96, 96),
                                                 PixelFormat.Bgra8888, AlphaFormat.Unpremul);
                using (var fb = bitmap.Lock())
                {
                    for (var row = 0; row < sh; row++)
                        Marshal.Copy(scaled, row * sw * 4,
                                     fb.Address + row * fb.RowBytes, sw * 4);
                }

                var hx = Math.Clamp((int)Math.Round(hotX * scaleX), 0, sw - 1);
                var hy = Math.Clamp((int)Math.Round(hotY * scaleY), 0, sh - 1);
                return new CursorCacheEntry(new Cursor(bitmap, new PixelPoint(hx, hy)), bitmap);
            }
            catch (Exception ex)
            {
                Log.WriteRaw("WARN", $"cursor create failed: {ex.Message}");
                return null;
            }
        }

        private static byte[] Resize(byte[] bgra, int width, int height, int targetW, int targetH)
        {
            if (width == targetW && height == targetH)
                return bgra;

            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            using var source = new SKBitmap(info);
            Marshal.Copy(bgra, 0, source.GetPixels(), bgra.Length);

            using var resized = source.Resize(
                new SKImageInfo(targetW, targetH, SKColorType.Bgra8888, SKAlphaType.Unpremul),
                SKFilterQuality.High);
            if (resized is null)
                return bgra;

            var result = new byte[targetW * targetH * 4];
            Marshal.Copy(resized.GetPixels(), result, 0, result.Length);
            return result;
        }
    }
}

/// <summary>Window rectangle in device pixels.</summary>
public readonly record struct WindowPixels(int X, int Y, int Width, int Height);
