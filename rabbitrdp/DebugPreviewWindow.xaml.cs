using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace RabbitRDP;

/// <summary>
/// Debug window: thumbnail of the whole incoming desktop with the monitor
/// layout overlay and live counters. Ctrl+Shift+F12 toggles it, F9 dumps a PNG.
/// </summary>
internal sealed partial class DebugPreviewWindow : Window
{
    private readonly WpfSession _session;
    private readonly IReadOnlyList<MonitorLayout> _monitors;
    private readonly DispatcherTimer _timer;
    private double _scale;
    private Rect _imageRect = Rect.Empty;
    private long _lastFrameVersion = -1;
    private int _lastDesktopWidth, _lastDesktopHeight;

    private static readonly Color[] MonitorColors =
    [
        Colors.Lime, Colors.DeepSkyBlue, Colors.Orange, Colors.Magenta,
        Colors.Yellow, Colors.Cyan, Colors.Red, Colors.White,
    ];

    public DebugPreviewWindow(WpfSession session, IReadOnlyList<MonitorLayout> monitors)
    {
        InitializeComponent();
        _session = session;
        _monitors = monitors;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Closed += (_, _) => _timer.Stop();

        Loaded += (_, _) =>
        {
            var screen = System.Windows.Forms.Screen.PrimaryScreen;
            if (screen is not null)
            {
                var wa = screen.WorkingArea;
                var px = Interop.GetRect(this);
                Interop.SetPixels(this, wa.Right - px.Width - 40, wa.Bottom - px.Height - 40,
                                  px.Width, px.Height);
            }
            UpdateLayoutGeometry();
        };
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
            var bmp = _session.UpdateBitmap();
            if (bmp is not null && !ReferenceEquals(Frame.Source, bmp))
                Frame.Source = bmp;
        }

        var age = DateTime.UtcNow - _session.LastFrameUtc;
        Stats.Text = $"desktop {_session.DesktopWidth}×{_session.DesktopHeight}   " +
                     $"frames {_session.FrameCount}   " +
                     $"last {(age.TotalSeconds < 60 ? $"{age.TotalSeconds:F1}s ago" : "—")}   " +
                     $"state {(_session.IsConnected ? "connected" : "idle")}";
    }

    private void ImageHost_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateLayoutGeometry();

    private void UpdateLayoutGeometry()
    {
        var hostW = ImageHost.ActualWidth;
        var hostH = ImageHost.ActualHeight;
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
        if (_imageRect.IsEmpty)
            return;

        for (var i = 0; i < _monitors.Count; i++)
        {
            var m = _monitors[i];
            var x = _imageRect.X + m.X * _scale;
            var y = _imageRect.Y + m.Y * _scale;
            var w = Math.Max(1, m.Width * _scale);
            var h = Math.Max(1, m.Height * _scale);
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
                Text = $"{i + 1}: {m.Width}×{m.Height} @{m.X},{m.Y}{(m.Primary ? " *" : "")}",
                Foreground = brush,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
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
            Thread.Sleep(150); // let the RDP thread write the raw dump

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
}
