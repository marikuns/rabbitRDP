using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace RabbitRDP;

/// <summary>
/// In-window control bar. Lives inside each <see cref="MonitorWindow"/> so it is
/// present on every monitor, moves/resizes with the window and is clipped by it.
/// The bar can be dragged inside the window, snaps to the nearest side on
/// release, and hides towards that side while leaving an always-visible tail.
/// </summary>
internal sealed partial class ControlBarView : UserControl
{
    private const double TailThickness = 10;
    private const double TailLength = 56;
    private const int HideDelayMs = 1200;
    private const double AnimationMs = 150;
    private const double PositionEpsilon = 0.0001;

    private readonly DispatcherTimer _autoHide;
    private DispatcherTimer? _animation;

    private MonitorWindow? _host;
    private ControlBarSide _side = ControlBarSide.Top;
    private double _offset = 0.5;

    private double _panelW = 100, _panelH = 40;
    private bool _initialized;
    private bool _shown;
    private bool _alwaysVisible;
    private bool _hostMinimized;
    private bool _dragging;

    private Point _dragStart;
    private double _dragLeft, _dragTop;
    private double _dragPanelH;

    public ControlBarView()
    {
        InitializeComponent();

        ConnectionsButton.Click += (_, _) =>
        {
            Retract();
            _host?.OpenConnections();
        };
        SettingsButton.Click += (_, _) =>
        {
            Retract();
            _host?.OpenSettings();
        };
        FullscreenButton.Click += (_, _) =>
        {
            Retract();
            _host?.ToggleFullscreen();
        };
        MinimizeButton.Click += (_, _) =>
        {
            ShowTail();
            if (_host is not null)
                _host.WindowState = WindowState.Minimized;
        };
        AlwaysOnTopButton.Click += (_, _) =>
        {
            _host?.ToggleAlwaysOnTop();
            UpdatePinState();
        };
        PanelAlwaysVisibleButton.Click += (_, _) => _host?.TogglePanelAlwaysVisible();
        FitButton.Click += (_, _) => _host?.ToggleFit();
        SizeToWindowButton.Click += (_, _) =>
        {
            Retract();
            _host?.SyncMonitorToWindow();
        };
        ConnectionInfoButton.Click += (_, _) => _host?.ToggleConnectionInfo();
        ReconnectButton.Click += (_, _) =>
        {
            Retract();
            _host?.Reconnect();
        };
        DisconnectButton.Click += (_, _) => _host?.Close();

        _autoHide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(HideDelayMs) };
        _autoHide.Tick += (_, _) =>
        {
            _autoHide.Stop();
            if (!_shown || _alwaysVisible)
                return;
            if (Panel.IsMouseOver || Tail.IsMouseOver)
            {
                StartAutoHide();
                return;
            }
            Retract();
        };

        Panel.MouseEnter += (_, _) => _autoHide.Stop();
        Panel.MouseLeave += (_, _) =>
        {
            if (_shown && !_dragging)
                StartAutoHide();
        };
        Tail.MouseEnter += (_, _) =>
        {
            _autoHide.Stop();
            if (!_shown)
                ShowPanel();
        };
        Tail.MouseLeave += (_, _) =>
        {
            if (_shown && !_dragging)
                StartAutoHide();
        };

        Loaded += (_, _) => Initialize();
        Loc.LanguageChanged += OnLanguageChanged;
        Unloaded += (_, _) => Loc.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged()
    {
        if (_host is not null)
            UpdatePinState();
    }

    /// <summary>True while the full panel is expanded (not just the tail).</summary>
    public bool IsShown => _shown;

    /// <summary>Binds the bar to its host window and restores the saved placement.</summary>
    public void Attach(MonitorWindow host)
    {
        _host = host;
        _side = host.PanelSide;
        _offset = host.PanelOffset;
        _alwaysVisible = host.IsPanelAlwaysVisible;
        host.SizeChanged += (_, _) => OnHostSizeChanged();
        host.StateChanged += (_, _) => OnHostStateChanged();
        host.Loaded += (_, _) => Initialize();
        if (host.IsLoaded)
            Initialize();
    }

    /// <summary>Expands the panel (no-op when already expanded).</summary>
    public void ShowPanel()
    {
        Initialize();
        if (!_initialized)
            return;
        if (_shown)
        {
            Reposition();
            return;
        }

        _shown = true;
        Reposition();
        var (shiftX, shiftY) = HiddenShift();
        PanelShift.X = shiftX;
        PanelShift.Y = shiftY;
        Panel.Visibility = Visibility.Visible;
        Panel.IsHitTestVisible = true;
        AnimateShift(0, 0, () =>
        {
            if (_shown)
                StartAutoHide();
        });
    }

    /// <summary>Keeps the panel expanded while set, or restores auto-hide when cleared.</summary>
    public void SetAlwaysVisible(bool value)
    {
        Initialize();
        if (_alwaysVisible == value)
        {
            UpdatePinState();
            return;
        }

        _alwaysVisible = value;
        UpdatePinState();
        if (!_initialized)
            return;

        if (value)
        {
            _autoHide.Stop();
            ShowPanel();
        }
        else if (_shown)
        {
            StartAutoHide();
        }
    }

    /// <summary>Retracts the panel into the tail.</summary>
    public void Retract()
    {
        Initialize();
        if (!_initialized)
            return;
        if (!_shown)
        {
            ShowTail();
            return;
        }

        _shown = false;
        Tail.Visibility = Visibility.Visible;
        _autoHide.Stop();
        Panel.IsHitTestVisible = false;
        var (shiftX, shiftY) = HiddenShift();
        AnimateShift(shiftX, shiftY, () =>
        {
            if (_shown)
                return;
            Panel.Visibility = Visibility.Collapsed;
            PanelShift.X = 0;
            PanelShift.Y = 0;
        });
    }

    /// <summary>Fully collapses the panel to the tail (also after minimize).</summary>
    public void HideToTail() => Retract();

    /// <summary>Expands the panel only when it is docked to the top edge.</summary>
    public void RevealIfTopDocked()
    {
        if (_side == ControlBarSide.Top)
            ShowPanel();
    }

    /// <summary>Ctrl+F10 semantics for a single window.</summary>
    public void Toggle()
    {
        if (_shown)
            Retract();
        else
            ShowPanel();
    }

    // ------------------------------------------------------------------
    // init / host tracking

    private void Initialize()
    {
        if (_initialized || _host is null || !_host.IsLoaded)
            return;

        _initialized = true;
        ApplyOrientation();
        ApplyButtonSettings();
        UpdatePinState();
        Tail.Visibility = Visibility.Visible;
        if (_alwaysVisible)
            ShowPanel();
        else
            ShowTail();
    }

    private void OnHostSizeChanged()
    {
        if (!_initialized || _host is null || _host.WindowState == WindowState.Minimized)
            return;
        Reposition();
    }

    private void OnHostStateChanged()
    {
        if (!_initialized || _host is null)
            return;

        if (_host.WindowState == WindowState.Minimized)
        {
            _hostMinimized = true;
            ShowTail();
            return;
        }

        if (_hostMinimized)
        {
            _hostMinimized = false;
            if (_alwaysVisible)
                ShowPanel();
            else
                ShowTail();
        }
    }

    private void StartAutoHide()
    {
        if (_shown && !_alwaysVisible && !_dragging)
            _autoHide.Start();
    }

    private void ShowTail()
    {
        _shown = false;
        _autoHide.Stop();
        StopAnimation();
        Panel.Visibility = Visibility.Collapsed;
        Panel.IsHitTestVisible = false;
        PanelShift.X = 0;
        PanelShift.Y = 0;
        Tail.Visibility = Visibility.Visible;
        Reposition();
    }

    // ------------------------------------------------------------------
    // layout

    /// <summary>Rebuilds the panel from the global ordered button configuration.</summary>
    public void ApplyButtonSettings()
    {
        var settings = ControlBarButtonCatalog.Normalize(
            MonitorWindow.Controller?.Root.ControlBarButtons);

        PanelStack.Children.Clear();
        PanelStack.Children.Add(DragGrip);

        var visible = 0;
        foreach (var state in settings)
        {
            if (!state.Visible)
                continue;
            var button = FindButton(state.Id);
            if (button is null)
                continue;
            if (state.Id == ControlBarButtonCatalog.Disconnect && visible > 0)
                PanelStack.Children.Add(ButtonSeparator);
            PanelStack.Children.Add(button);
            visible++;
        }

        UpdatePanelSize();
        if (_initialized)
            Reposition();
    }

    private Button? FindButton(string id) => id switch
    {
        ControlBarButtonCatalog.Connections => ConnectionsButton,
        ControlBarButtonCatalog.Settings => SettingsButton,
        ControlBarButtonCatalog.Fullscreen => FullscreenButton,
        ControlBarButtonCatalog.Minimize => MinimizeButton,
        ControlBarButtonCatalog.AlwaysOnTop => AlwaysOnTopButton,
        ControlBarButtonCatalog.PanelAlwaysVisible => PanelAlwaysVisibleButton,
        ControlBarButtonCatalog.Fit => FitButton,
        ControlBarButtonCatalog.SizeToWindow => SizeToWindowButton,
        ControlBarButtonCatalog.ConnectionInfo => ConnectionInfoButton,
        ControlBarButtonCatalog.Reconnect => ReconnectButton,
        ControlBarButtonCatalog.Disconnect => DisconnectButton,
        _ => null,
    };

    private void ApplyOrientation()
    {
        var vertical = _side is ControlBarSide.Left or ControlBarSide.Right;
        PanelStack.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        ButtonSeparator.Width = vertical ? 18 : 1;
        ButtonSeparator.Height = vertical ? 1 : 18;
        ButtonSeparator.Margin = vertical ? new Thickness(0, 4, 0, 4) : new Thickness(4, 0, 4, 0);
        ButtonSeparator.HorizontalAlignment = vertical
            ? HorizontalAlignment.Center
            : HorizontalAlignment.Stretch;
        DragGrip.Height = vertical ? 20 : 32;
        UpdatePanelSize();
    }

    private void UpdatePanelSize()
    {
        // measure the natural size for the current orientation and pin it,
        // so Canvas positioning and hit testing use stable numbers
        Panel.Width = double.NaN;
        Panel.Height = double.NaN;
        var wasVisible = Panel.Visibility == Visibility.Visible;
        Panel.Visibility = Visibility.Visible;
        Panel.InvalidateMeasure();
        Panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var desired = Panel.DesiredSize;
        Panel.Visibility = wasVisible ? Visibility.Visible : Visibility.Collapsed;

        _panelW = Math.Max(48, desired.Width);
        _panelH = Math.Max(24, desired.Height);
        Panel.Width = _panelW;
        Panel.Height = _panelH;
    }

    private void Reposition()
    {
        if (!_initialized)
            return;

        var width = Layer.ActualWidth;
        var height = Layer.ActualHeight;
        if (width <= 0 || height <= 0)
            return;

        var travelX = Math.Max(0, width - _panelW);
        var travelY = Math.Max(0, height - _panelH);
        var x = Math.Clamp(_offset * travelX, 0, travelX);
        var y = Math.Clamp(_offset * travelY, 0, travelY);

        double panelX, panelY;
        switch (_side)
        {
            case ControlBarSide.Bottom:
                panelX = x;
                panelY = height - _panelH;
                break;
            case ControlBarSide.Left:
                panelX = 0;
                panelY = y;
                break;
            case ControlBarSide.Right:
                panelX = width - _panelW;
                panelY = y;
                break;
            default:
                panelX = x;
                panelY = 0;
                break;
        }

        Canvas.SetLeft(Panel, panelX);
        Canvas.SetTop(Panel, panelY);
        PositionTail(panelX, panelY, width, height);
    }

    private void PositionTail(double panelX, double panelY, double width, double height)
    {
        var (tailW, tailH) = _side is ControlBarSide.Top or ControlBarSide.Bottom
            ? (TailLength, TailThickness)
            : (TailThickness, TailLength);
        Tail.Width = tailW;
        Tail.Height = tailH;

        double x, y;
        switch (_side)
        {
            case ControlBarSide.Bottom:
                x = panelX + (_panelW - tailW) / 2;
                y = panelY + _panelH - tailH;
                break;
            case ControlBarSide.Left:
                x = panelX;
                y = panelY + (_panelH - tailH) / 2;
                break;
            case ControlBarSide.Right:
                x = panelX + _panelW - tailW;
                y = panelY + (_panelH - tailH) / 2;
                break;
            default:
                x = panelX + (_panelW - tailW) / 2;
                y = panelY;
                break;
        }

        x = Math.Clamp(x, 0, Math.Max(0, width - tailW));
        y = Math.Clamp(y, 0, Math.Max(0, height - tailH));
        Canvas.SetLeft(Tail, x);
        Canvas.SetTop(Tail, y);
    }

    private (double X, double Y) HiddenShift() => _side switch
    {
        ControlBarSide.Bottom => (0, _panelH),
        ControlBarSide.Left => (-_panelW, 0),
        ControlBarSide.Right => (_panelW, 0),
        _ => (0, -_panelH),
    };

    private void AnimateShift(double targetX, double targetY, Action? done)
    {
        StopAnimation();
        var fromX = PanelShift.X;
        var fromY = PanelShift.Y;
        if (Math.Abs(fromX - targetX) < 0.5 && Math.Abs(fromY - targetY) < 0.5)
        {
            PanelShift.X = targetX;
            PanelShift.Y = targetY;
            done?.Invoke();
            return;
        }

        var start = DateTime.UtcNow;
        var animation = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        animation.Tick += (_, _) =>
        {
            var t = Math.Clamp((DateTime.UtcNow - start).TotalMilliseconds / AnimationMs, 0, 1);
            var eased = 1 - Math.Pow(1 - t, 3);
            PanelShift.X = fromX + (targetX - fromX) * eased;
            PanelShift.Y = fromY + (targetY - fromY) * eased;

            if (t >= 1)
            {
                animation.Stop();
                if (ReferenceEquals(_animation, animation))
                    _animation = null;
                PanelShift.X = targetX;
                PanelShift.Y = targetY;
                done?.Invoke();
            }
        };
        _animation = animation;
        animation.Start();
    }

    private void StopAnimation()
    {
        _animation?.Stop();
        _animation = null;
    }

    // ------------------------------------------------------------------
    // drag / snap

    private void Panel_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_shown || _host is null || e.ChangedButton != MouseButton.Left)
            return;

        _dragStart = e.GetPosition(Layer);
        _dragLeft = Canvas.GetLeft(Panel);
        _dragTop = Canvas.GetTop(Panel);
        _dragPanelH = _panelH;
        if (double.IsNaN(_dragLeft))
            _dragLeft = 0;
        if (double.IsNaN(_dragTop))
            _dragTop = 0;
        _dragging = true;
        _autoHide.Stop();
        Panel.CaptureMouse();
        e.Handled = true;
    }

    private void Panel_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging)
            return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndDrag();
            return;
        }

        var point = e.GetPosition(Layer);
        var x = _dragLeft + (point.X - _dragStart.X);
        var y = _dragTop + (point.Y - _dragStart.Y);
        x = Math.Clamp(x, 0, Math.Max(0, Layer.ActualWidth - _panelW));
        y = Math.Clamp(y, 0, Math.Max(0, Layer.ActualHeight - _panelH));
        Canvas.SetLeft(Panel, x);
        Canvas.SetTop(Panel, y);
        e.Handled = true;
    }

    private void Panel_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging)
            return;
        EndDrag();
        e.Handled = true;
    }

    private void EndDrag()
    {
        _dragging = false;
        if (Panel.IsMouseCaptured)
            Panel.ReleaseMouseCapture();
        if (_host is null)
            return;

        var width = Layer.ActualWidth;
        var height = Layer.ActualHeight;
        if (width <= 0 || height <= 0)
            return;

        var left = Canvas.GetLeft(Panel);
        var top = Canvas.GetTop(Panel);
        if (double.IsNaN(left))
            left = 0;
        if (double.IsNaN(top))
            top = 0;

        var dTop = Math.Abs(top);
        var dBottom = Math.Abs(height - (top + _panelH));
        var dLeft = Math.Abs(left);
        var dRight = Math.Abs(width - (left + _panelW));
        var nearest = Math.Min(Math.Min(dTop, dBottom), Math.Min(dLeft, dRight));

        var side = nearest == dTop ? ControlBarSide.Top
                 : nearest == dBottom ? ControlBarSide.Bottom
                 : nearest == dLeft ? ControlBarSide.Left
                 : ControlBarSide.Right;

        var dropCenterY = top + _dragPanelH / 2.0;
        _side = side;
        ApplyOrientation();

        double offset;
        if (side is ControlBarSide.Top or ControlBarSide.Bottom)
        {
            var travel = Math.Max(1, width - _panelW);
            offset = left / travel;
        }
        else
        {
            var travel = Math.Max(1, height - _panelH);
            offset = (dropCenterY - _panelH / 2.0) / travel;
        }

        _offset = ConfigLoader.NormalizePanelOffset(offset);
        if (Math.Abs(_offset - _host.PanelOffset) > PositionEpsilon || _side != _host.PanelSide)
            _host.SetPanelPlacement(_side, _offset);

        Reposition();
        StartAutoHide();
    }

    // ------------------------------------------------------------------
    // button state

    private void UpdatePinState()
    {
        var pinned = _host?.IsAlwaysOnTop == true;
        AlwaysOnTopButton.IsEnabled = _host is not null;
        SizeToWindowButton.IsEnabled = _host is not null;
        AlwaysOnTopButton.Content = pinned ? "\uE840" : "\uE718";
        AlwaysOnTopButton.ToolTip = pinned
            ? Loc.T("controlbar.unpin")
            : Loc.T("controlbar.pin");
        AlwaysOnTopButton.Foreground = (Brush)FindResource(pinned ? "Accent" : "Muted");

        var alwaysVisible = _host?.IsPanelAlwaysVisible ?? _alwaysVisible;
        PanelAlwaysVisibleButton.IsEnabled = _host is not null;
        PanelAlwaysVisibleButton.Content = alwaysVisible ? "\uE7B3" : "\uE890";
        PanelAlwaysVisibleButton.ToolTip = alwaysVisible
            ? Loc.T("controlbar.panelUnkeep")
            : Loc.T("controlbar.panelKeep");
        PanelAlwaysVisibleButton.Foreground =
            (Brush)FindResource(alwaysVisible ? "Accent" : "Muted");
    }
}
