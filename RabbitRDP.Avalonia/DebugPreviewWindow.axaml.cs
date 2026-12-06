using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Rdp.Shared;
using Path = System.IO.Path;

namespace RabbitRDP.Avalonia;

/// <summary>
/// Debug window: thumbnail of the whole incoming desktop with the monitor
/// layout overlay and live counters. F9 dumps a PNG.
/// </summary>
public sealed partial class DebugPreviewWindow : Window
{
    private readonly IDebugPreviewSource _session;
    private readonly IReadOnlyList<MonitorLayout> _monitors;
    private readonly DispatcherTimer _timer;
    private double _scale = 1;
    private Rect _imageRect;
    private long _lastFrameVersion = -1;
    private int _lastDesktopWidth, _lastDesktopHeight;

    private static readonly Color[] MonitorColors =
    [
        Colors.Lime, Colors.DeepSkyBlue, Colors.Orange, Colors.Magenta,
        Colors.Yellow, Colors.Cyan, Colors.Red, Colors.White,
    ];

    /// <summary>Parameterless constructor for the XAML runtime loader.</summary>
    public DebugPreviewWindow()
        : this(new EmptySource(), Array.Empty<MonitorLayout>()) { }

    public DebugPreviewWindow(IDebugPreviewSource session, IReadOnlyList<MonitorLayout> monitors)
    {
        InitializeComponent();
        _session = session;
        _monitors = monitors;

        // a service window: no taskbar entry and no focus stealing when it appears
        ShowInTaskbar = false;
        ShowActivated = false;
        Opened += (_, _) => Platform.WindowPlacementService.MakeToolWindow(this, noActivate: false);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Closed += (_, _) => _timer.Stop();

        ImageHost.SizeChanged += (_, _) => UpdateLayoutGeometry();
        Loaded += (_, _) =>
        {
            PlaceBottomRight();
            UpdateLayoutGeometry();
        };
    }

    private void PlaceBottomRight()
    {
        var screen = Screens.Primary;
        if (screen is null)
            return;

        var scaling = screen.Scaling <= 0 ? 1 : screen.Scaling;
        var pixelWidth = (int)(Width * scaling);
        var pixelHeight = (int)(Height * scaling);
        var area = screen.WorkingArea;
        Position = new PixelPoint(
            Math.Max(area.X, area.Right - pixelWidth - 40),
            Math.Max(area.Y, area.Bottom - pixelHeight - 40));
    }

    private void Tick()
    {
        var dw = _session.DesktopWidth;
        var dh = _session.DesktopHeight;
        if (dw != _lastDesktopWidth || dh != _lastDesktopHeight)
        {
            _lastDesktopWidth = dw;
            _lastDesktopHeight = dh;
            UpdateLayoutGeometry();
        }

        var version = _session.Version;
        if (version != _lastFrameVersion)
        {
            _lastFrameVersion = version;
            var bitmap = _session.UpdatePreviewBitmap();
            if (bitmap is not null && !ReferenceEquals(Frame.Source, bitmap))
                Frame.Source = bitmap;
            // the WriteableBitmap instance is stable, so its pixels need an explicit repaint
            Frame.InvalidateVisual();
        }

        var age = DateTime.UtcNow - _session.LastFrameUtc;
        var ageText = age.TotalSeconds < 60 ? $"{age.TotalSeconds:F1}s ago" : "—";
        Stats.Text = $"desktop {_session.DesktopWidth}×{_session.DesktopHeight}   " +
                     $"frames {_session.FrameCount}   " +
                     $"last {ageText}   " +
                     $"state {(_session.IsConnected ? "connected" : "idle")}";
    }

    private void UpdateLayoutGeometry()
    {
        var hostW = ImageHost.Bounds.Width;
        var hostH = ImageHost.Bounds.Height;
        var dw = Math.Max(1, _session.DesktopWidth);
        var dh = Math.Max(1, _session.DesktopHeight);
        if (hostW < 16 || hostH < 16)
            return;

        var scale = Math.Min(hostW / dw, hostH / dh);
        var w = Math.Max(1, dw * scale);
        var h = Math.Max(1, dh * scale);
        _scale = scale;
        _imageRect = new Rect((hostW - w) / 2, (hostH - h) / 2, w, h);
        _lastDesktopWidth = _session.DesktopWidth;
        _lastDesktopHeight = _session.DesktopHeight;

        Canvas.SetLeft(Frame, _imageRect.X);
        Canvas.SetTop(Frame, _imageRect.Y);
        Frame.Width = _imageRect.Width;
        Frame.Height = _imageRect.Height;

        RedrawMonitorOverlay();
    }

    private void RedrawMonitorOverlay()
    {
        OverlayCanvas.Children.Clear();
        if (_imageRect.Width <= 0 || _imageRect.Height <= 0)
            return;

        for (var i = 0; i < _monitors.Count; i++)
        {
            var monitor = _monitors[i];
            var x = _imageRect.X + monitor.X * _scale;
            var y = _imageRect.Y + monitor.Y * _scale;
            var w = Math.Max(1, monitor.Width * _scale);
            var h = Math.Max(1, monitor.Height * _scale);
            var color = MonitorColors[i % MonitorColors.Length];
            var brush = new SolidColorBrush(color);

            var rect = new Rectangle
            {
                Width = w,
                Height = h,
                Stroke = brush,
                StrokeThickness = 2,
                Fill = Brushes.Transparent,
            };
            Canvas.SetLeft(rect, x);
            Canvas.SetTop(rect, y);
            OverlayCanvas.Children.Add(rect);

            var label = new TextBlock
            {
                Text = $"{i + 1}: {monitor.Width}×{monitor.Height} @{monitor.X},{monitor.Y}" +
                       (monitor.Primary ? " *" : ""),
                Foreground = brush,
                FontSize = 12,
                FontWeight = FontWeight.Bold,
            };
            Canvas.SetLeft(label, x + 4);
            Canvas.SetTop(label, y + 4);
            OverlayCanvas.Children.Add(label);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F9)
        {
            SaveSnapshot();
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    /// <summary>Dumps the whole desktop framebuffer to a PNG under logs\ (plus a raw dump).</summary>
    public void SaveSnapshot()
    {
        try
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "logs");
            Directory.CreateDirectory(dir);
            var stamp = DateTime.Now.ToString("HHmmss-fff");
            var rawPath = Path.Combine(dir, $"frame-{stamp}.raw");
            Native.srdp_request_dump(rawPath);
            Thread.Sleep(150);

            var path = Path.Combine(dir, $"frame-{stamp}.png");
            if (_session.SaveDesktopPng(path))
                Log.WriteRaw("INFO", $"frame dumped: {path} (raw: {rawPath})");
            else
                Log.WriteRaw("WARN", "frame dump skipped: no frames yet");
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"frame dump failed: {ex.Message}");
        }
    }

    private sealed class EmptySource : IDebugPreviewSource
    {
        public int DesktopWidth => 0;
        public int DesktopHeight => 0;
        public long Version => 0;
        public DateTime LastFrameUtc => DateTime.UtcNow;
        public long FrameCount => 0;
        public bool IsConnected => false;
        public IImage? UpdatePreviewBitmap() => null;
        public bool SaveDesktopPng(string path) => false;
    }
}
