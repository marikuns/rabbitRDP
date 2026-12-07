using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using RabbitRDP.Licensing;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RabbitRDP;

/// <summary>
/// One RDP session: owns the native shim connection and the full desktop
/// framebuffer.
///
/// Threading model (same contract as the WinForms session):
///  - the RDP thread only copies decoded pixels into a plain byte[] and records
///    dirty rectangles; no WPF/GDI+ objects are touched there;
///  - the UI thread calls <see cref="UpdateBitmap"/> from a DispatcherTimer,
///    which pushes the dirty rects into a single <see cref="WriteableBitmap"/>.
///    WPF renders that bitmap on the GPU, so scaling a 4480×1440 desktop is
///    cheap compared to GDI+ per-frame CPU blits.
/// </summary>
internal sealed class WpfSession : IDisposable, IFrameTarget
{
    private readonly FrameBuffer _frame = new();

    private WriteableBitmap? _bitmap;               // UI thread only

    private static readonly Native.FrameCb FrameCb = OnFrame;
    private static readonly Native.SizeCb SizeCb = OnSize;
    private static readonly Native.StateCb StateCb = OnState;
    private static readonly Native.LogCb LogCbDelegate = OnLog;
    private static readonly Native.CursorCb CursorCbDelegate = OnCursor;
    private static readonly Native.CertCb CertCbDelegate = OnCertificateChanged;
    private static readonly Native.CapabilitiesCb CapabilitiesCbDelegate = OnCapabilities;
    private static readonly Native.ClipboardTextCb ClipboardTextCbDelegate = OnClipboardText;
    private static readonly Native.DisplayResultCb DisplayResultCbDelegate = OnDisplayResult;

    private static WpfSession? _current;
    private volatile bool _connected;
    private int _state;
    private int _capabilities;
    private bool _profileAudio = true;
    private bool _profileMicrophone;
    private bool _profileClipboard = true;
    private bool _started;
    private long _lastArrivalTick = Environment.TickCount64;
    private long _pendingInputTick;
    private int _loggedFrames;
    private DispatcherTimer? _clipboardTimer;
    private string? _lastClipboardText;
    private bool _clipboardBusy;
    private TaskCompletionSource<LiveLayoutResult>? _layoutRequest;

    public event Action<int, int>? DesktopResized;
    public event Action<int, string>? StateChanged; // state, info
    public event Action<int, string>? LogReceived; // level, message
    /// <summary>Remote pointer shape/visibility changed. Raised on the RDP thread.</summary>
    public event Action<CursorUpdate>? CursorChanged;
    /// <summary>Negotiated capabilities changed. Raised on the RDP thread.</summary>
    public event Action<SessionCapabilities>? CapabilitiesChanged;
    /// <summary>Clipboard text arrived from the server. Raised on the RDP thread.</summary>
    public event Action<string>? ClipboardTextReceived;

    /// <summary>Current negotiated capability mask.</summary>
    public SessionCapabilities Capabilities =>
        (SessionCapabilities)Volatile.Read(ref _capabilities);

    /// <summary>Live snapshot used by the window chrome to resolve icon states.</summary>
    public SessionCapabilityState CapabilityState =>
        new(Capabilities, _profileAudio, _profileMicrophone, _profileClipboard, _connected);

    /// <summary>True when the session can change the monitor topology without reconnecting.</summary>
    public bool CanChangeLayoutLive =>
        _connected && (Capabilities & SessionCapabilities.DisplayControl) != 0;

    /// <summary>Latest network/graphics metrics; zeros when not connected.</summary>
    public ConnectionMetrics GetMetrics()
    {
        if (Native.srdp_metrics_get(out var m) == 0)
            return default;

        return new ConnectionMetrics(m.RttMs, m.RttBaseMs, m.BytesReceived, m.BytesSent,
                                     m.BandwidthKbps, m.UdpActive != 0, m.FramesTotal,
                                     m.BytesGraphics);
    }

    /// <summary>
    /// Asked on the RDP thread when the server certificate changed. The handler
    /// must marshal to the UI thread itself. Null keeps the native auto-accept.
    /// </summary>
    public static Func<CertificateInfo, CertificateDecision>? CertificateConfirmation { get; set; }

    public int DesktopWidth => _frame.Width;
    public int DesktopHeight => _frame.Height;
    public bool IsConnected => _connected;
    public bool IsConnecting => Volatile.Read(ref _state) == 1;

    /// <summary>Monotonically increasing frame counter, incremented for every received update.</summary>
    public long Version => _frame.Version;
    public long FrameCount => _frame.Version;
    public DateTime LastFrameUtc => _frame.LastFrameUtc;

    public void Start(string host, int port, string username, string password, string domain,
                      IReadOnlyList<MonitorLayout> monitors, int logLevel, QualitySettings quality,
                      bool enableMicrophone = false)
    {
        _current = this;
        _profileAudio = quality.Audio;
        _profileMicrophone = enableMicrophone;
        _profileClipboard = quality.Clipboard;
        Interlocked.Exchange(ref _capabilities, 0);

        var mons = new int[monitors.Count * 6];
        for (var i = 0; i < monitors.Count; i++)
        {
            var m = monitors[i];
            mons[i * 6 + 0] = m.X;
            mons[i * 6 + 1] = m.Y;
            mons[i * 6 + 2] = m.Width;
            mons[i * 6 + 3] = m.Height;
            mons[i * 6 + 4] = m.Primary ? 1 : 0;
            mons[i * 6 + 5] = i;
        }

        var cfg = new Native.SrdpConfig
        {
            Host = host,
            Port = port,
            Username = username,
            Password = password,
            Domain = domain,
            MonitorCount = monitors.Count,
            Monitors = Marshal.AllocHGlobal(mons.Length * 4),
            LogLevel = Math.Clamp(logLevel, 0, 5),
            EnableAudio = quality.Audio ? 1 : 0,
            EnableClipboard = quality.Clipboard ? 1 : 0,
            EnableUdp = quality.Udp ? 1 : 0,
            FrameAck = Math.Clamp(quality.FrameAck, 0, 16),
            EnableGfx = quality.GfxMode != 0 ? 1 : 0,
            EnableMicrophone = enableMicrophone ? 1 : 0,
            ColorDepth = quality.ColorDepth == 16 ? 16 : 32,
            GfxMode = Math.Clamp(quality.GfxMode, 0, 3),
            DisableWallpaper = quality.DisableWallpaper ? 1 : 0,
            DisableFullWindowDrag = quality.DisableFullWindowDrag ? 1 : 0,
            DisableMenuAnims = quality.DisableMenuAnims ? 1 : 0,
            DisableThemes = quality.DisableThemes ? 1 : 0,
            AllowFontSmoothing = quality.FontSmoothing ? 1 : 0,
            AllowDesktopComposition = quality.DesktopComposition ? 1 : 0,
            ConnectionType = quality.ConnectionType,
            NetworkAutoDetect = quality.NetworkAutoDetect ? 1 : 0,
            User = nint.Zero,
            OnFrame = FrameCb,
            OnSize = SizeCb,
            OnState = StateCb,
            OnLog = LogCbDelegate,
            OnCursor = CursorCbDelegate,
            OnCertificateChanged = CertCbDelegate,
            OnCapabilities = CapabilitiesCbDelegate,
            OnClipboardText = ClipboardTextCbDelegate,
            EnableLiveLayout = 1,
            OnDisplayResult = DisplayResultCbDelegate,
        };
        Marshal.Copy(mons, 0, cfg.Monitors, mons.Length);

        ClipboardTextReceived -= OnClipboardTextReceived;
        if (_profileClipboard)
            ClipboardTextReceived += OnClipboardTextReceived;
        var rc = Native.srdp_start(in cfg);
        Marshal.FreeHGlobal(cfg.Monitors);
        if (rc != 0)
        {
            ClipboardTextReceived -= OnClipboardTextReceived;
            throw new InvalidOperationException($"srdp_start failed: {rc}");
        }
        _started = true;
        StartClipboardSync();
    }

    public void Stop()
    {
        if (!_started)
            return;
        StopClipboardSync();
        _started = false;
        CancelLayoutRequest();
        CertificatePrompt.Cancel();
        Native.srdp_stop();
        Interlocked.Exchange(ref _capabilities, 0);
        _current = null;
    }

    /// <summary>
    /// Asks the server to adopt a new monitor layout without reconnecting.
    /// Returns <see cref="LiveLayoutResult.Unsupported"/> when the session
    /// cannot do it; the caller is expected to fall back to a full restart.
    /// </summary>
    public async Task<LiveLayoutResult> ApplyLayoutAsync(IReadOnlyList<MonitorLayout> monitors,
                                                         TimeSpan timeout)
    {
        if (!CanChangeLayoutLive)
            return LiveLayoutResult.Unsupported;
        if (monitors.Count == 0 || monitors.Count > LiveLayout.MaxMonitors)
            return LiveLayoutResult.Rejected;
        if (!LiveLayout.IsValid(monitors, out _))
            return LiveLayoutResult.Rejected;

        var previous = Volatile.Read(ref _layoutRequest);
        if (previous is not null)
            return LiveLayoutResult.Busy;

        var request = new TaskCompletionSource<LiveLayoutResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _layoutRequest, request, null) is not null)
            return LiveLayoutResult.Busy;

        var data = LiveLayout.ToNative(monitors);
        var handle = Marshal.AllocHGlobal(data.Length * sizeof(int));
        try
        {
            Marshal.Copy(data, 0, handle, data.Length);
            var rc = Native.srdp_set_monitors(handle, monitors.Count);
            if (rc == Native.ErrUnsupported)
            {
                Interlocked.CompareExchange(ref _layoutRequest, null, request);
                return LiveLayoutResult.Unsupported;
            }
            if (rc == Native.ErrBusy)
            {
                Interlocked.CompareExchange(ref _layoutRequest, null, request);
                return LiveLayoutResult.Busy;
            }
            if (rc != Native.Ok)
            {
                Interlocked.CompareExchange(ref _layoutRequest, null, request);
                Log.WriteRaw("WARN", $"live layout: queue rejected (rc={rc})");
                return LiveLayoutResult.Rejected;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(handle);
        }

        try
        {
            return await request.Task.WaitAsync(timeout).ConfigureAwait(true);
        }
        catch (TimeoutException)
        {
            Interlocked.CompareExchange(ref _layoutRequest, null, request);
            Native.srdp_set_monitors(nint.Zero, 0);
            Log.WriteRaw("WARN",
                $"live layout: no result after {timeout.TotalMilliseconds:F0} ms");
            return LiveLayoutResult.Rejected;
        }
    }

    private void CancelLayoutRequest()
    {
        var request = Interlocked.Exchange(ref _layoutRequest, null);
        request?.TrySetResult(LiveLayoutResult.Unsupported);
    }

    /// <summary>
    /// Soft reconnect: keeps the native context and uses the RDP auto-reconnect
    /// cookie, so the server preserves the display topology and window layout.
    /// Returns false when a full stop/start is required.
    /// </summary>
    public bool TrySoftReconnect()
    {
        if (!_started || !_connected)
            return false;

        var rc = Native.srdp_reconnect();
        if (rc == Native.Ok || rc == Native.ErrBusy)
            return true;

        Log.WriteRaw("DEBUG", $"soft reconnect unavailable (rc={rc})");
        return false;
    }

    public void SendMouse(ushort flags, int x, int y)
    {
        if (!_connected)
            return;
        NoteInputSent();
        Native.srdp_mouse(flags, (ushort)Math.Clamp(x, 0, short.MaxValue),
                          (ushort)Math.Clamp(y, 0, short.MaxValue));
    }

    public void SendKeyboard(ushort flags, ushort scanCode)
    {
        if (!_connected)
            return;
        NoteInputSent();
        Native.srdp_keyboard(flags, (byte)scanCode);
    }

    private void NoteInputSent()
    {
        Interlocked.CompareExchange(ref _pendingInputTick, Environment.TickCount64, 0);
    }

    public void Dispose() => Stop();

    // ------------------------------------------------------------------
    // UI thread: push the raw framebuffer into the WriteableBitmap

    /// <summary>
    /// Applies queued dirty rects to the shared bitmap and returns it.
    /// Returns null until the desktop size is known. UI thread only.
    /// </summary>
    public WriteableBitmap? UpdateBitmap()
    {
        _frame.Update(this);
        return _frame.Width > 0 ? _bitmap : null;
    }

    void IFrameTarget.Resize(int width, int height) =>
        _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);

    void IFrameTarget.WriteDirty(byte[] pixels, int stride, DirtyRect rect)
    {
        var bitmap = _bitmap;
        if (bitmap is null || rect.IsEmpty)
            return;

        // source stride stays the full desktop width, offset points at the rect origin
        bitmap.WritePixels(new Int32Rect(rect.X, rect.Y, rect.Width, rect.Height),
                           pixels, stride, rect.Y * stride + rect.X * 4);
    }

    /// <summary>Saves the current desktop framebuffer as PNG (UI thread).</summary>
    public bool SaveDesktopPng(string path) =>
        _frame.ReadPixels((pixels, w, h) =>
        {
            using var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly,
                                    System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            try
            {
                unsafe
                {
                    fixed (byte* src = pixels)
                    {
                        for (var row = 0; row < h; row++)
                            Buffer.MemoryCopy(src + (long)row * w * 4,
                                              (byte*)data.Scan0 + (long)row * data.Stride,
                                              data.Stride, w * 4);
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
            bmp.Save(path, ImageFormat.Png);
            return true;
        });

    // ------------------------------------------------------------------
    // native callbacks (RDP thread) — plain memory only

    private static void OnFrame(nint user, nint buffer, int stride, int x, int y, int w, int h)
    {
        try
        {
            var session = _current;
            if (session is null || buffer == nint.Zero)
                return;
            session.CopyFrame(buffer, stride, x, y, w, h);
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"OnFrame failed: {ex.Message}");
        }
    }

    private static void OnSize(nint user, int width, int height)
    {
        try
        {
            var session = _current;
            if (session is null)
                return;
            session.SetSize(width, height);
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"OnSize failed: {ex.Message}");
        }
    }

    private static void OnState(nint user, int state, string info)
    {
        try
        {
            var session = _current;
            if (session is null)
                return;
            session._connected = state == 2;
            Volatile.Write(ref session._state, state);
            session.StateChanged?.Invoke(state, info ?? "");
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"OnState failed: {ex.Message}");
        }
    }

    private static void OnLog(nint user, int level, string message)
    {
        try
        {
            var session = _current;
            if (session is null)
                return;
            session.LogReceived?.Invoke(level, message ?? "");
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"OnLog failed: {ex.Message}");
        }
    }

    private static void OnCursor(nint user, int kind, int width, int height, int hotX, int hotY,
                                 nint bgra)
    {
        try
        {
            var session = _current;
            if (session is null)
                return;

            byte[]? data = null;
            var hash = 0UL;
            if (kind == CursorKind.Bitmap && bgra != nint.Zero && width > 0 && height > 0)
            {
                var length = checked(width * height * 4);
                data = new byte[length];
                Marshal.Copy(bgra, data, 0, length);
                hash = CursorHash.Compute(data);
            }

            session.CursorChanged?.Invoke(
                new CursorUpdate(kind, width, height, hotX, hotY, hash, data));
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"OnCursor failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Native callback (RDP thread). Delegates the decision to the UI supplied
    /// handler; without one the certificate is accepted, as before.
    /// </summary>
    private static void OnCapabilities(nint user, int capabilities)
    {
        try
        {
            var session = _current;
            if (session is null)
                return;

            Volatile.Write(ref session._capabilities, capabilities);
            Log.WriteRaw("INFO", $"session capabilities: 0x{capabilities:X}");
            session.CapabilitiesChanged?.Invoke((SessionCapabilities)capabilities);
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"OnCapabilities failed: {ex.Message}");
        }
    }

    private static void OnClipboardText(nint user, nint utf16, int bytes)
    {
        try
        {
            var session = _current;
            if (session is null || utf16 == nint.Zero || bytes < 2)
                return;

            var data = new byte[bytes];
            Marshal.Copy(utf16, data, 0, bytes);
            var text = Encoding.Unicode.GetString(data).TrimEnd('\0');
            if (text.Length > 0)
                session.ClipboardTextReceived?.Invoke(text);
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"OnClipboardText failed: {ex.Message}");
        }
    }

    private static void OnDisplayResult(nint user, int result, int width, int height)
    {
        try
        {
            var session = _current;
            session?.CompleteLayoutRequest(result, width, height);
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"OnDisplayResult failed: {ex.Message}");
        }
    }

    private void CompleteLayoutRequest(int result, int width, int height)
    {
        var request = Interlocked.Exchange(ref _layoutRequest, null);
        if (request is null)
            return;

        var mapped = result switch
        {
            Native.Ok => LiveLayoutResult.Applied,
            Native.ErrUnsupported => LiveLayoutResult.Unsupported,
            Native.ErrBusy => LiveLayoutResult.Busy,
            _ => LiveLayoutResult.Rejected,
        };
        Log.WriteRaw(mapped == LiveLayoutResult.Applied ? "INFO" : "WARN",
            $"live layout: result={mapped} rc={result} desktop={width}x{height}");
        request.TrySetResult(mapped);
    }

    /// <summary>Advertises local clipboard text to the session (UTF-16LE on the wire).</summary>
    public void PublishClipboardText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            Native.srdp_clipboard_set_text(nint.Zero, 0);
            return;
        }

        var bytes = Encoding.Unicode.GetBytes(text + "\0");
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            Native.srdp_clipboard_set_text(handle.AddrOfPinnedObject(), bytes.Length);
        }
        finally
        {
            handle.Free();
        }
    }

    private void StartClipboardSync()
    {
        if (!_profileClipboard)
            return;

        if (_clipboardTimer is not null)
        {
            _clipboardTimer.Stop();
            _clipboardTimer.Tick -= OnClipboardTimerTick;
        }

        _lastClipboardText = null;
        _clipboardTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _clipboardTimer.Tick += OnClipboardTimerTick;
        _clipboardTimer.Start();
    }

    private void StopClipboardSync()
    {
        if (_clipboardTimer is not null)
        {
            _clipboardTimer.Stop();
            _clipboardTimer.Tick -= OnClipboardTimerTick;
            _clipboardTimer = null;
        }

        ClipboardTextReceived -= OnClipboardTextReceived;
        _clipboardBusy = false;
    }

    private void OnClipboardTimerTick(object? sender, EventArgs e)
    {
        if (_clipboardBusy || !_started)
            return;

        _clipboardBusy = true;
        try
        {
            string? text = null;
            if (Clipboard.ContainsText())
                text = Clipboard.GetText();

            if (string.Equals(text, _lastClipboardText, StringComparison.Ordinal))
                return;

            _lastClipboardText = text;
            PublishClipboardText(text);
        }
        catch (Exception ex)
        {
            Log.WriteRaw("DEBUG", $"clipboard poll failed: {ex.Message}");
        }
        finally
        {
            _clipboardBusy = false;
        }
    }

    private void OnClipboardTextReceived(string text)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
            return;

        dispatcher.BeginInvoke(new Action(() =>
        {
            if (string.Equals(text, _lastClipboardText, StringComparison.Ordinal))
                return;

            try
            {
                Clipboard.SetText(text);
                _lastClipboardText = text;
            }
            catch (Exception ex)
            {
                Log.WriteRaw("DEBUG", $"clipboard set failed: {ex.Message}");
            }
        }));
    }

    private static int OnCertificateChanged(nint user, string host, int port, string subject,
                                            string issuer, string fingerprint, string oldSubject,
                                            string oldIssuer, string oldFingerprint)
    {
        var handler = CertificateConfirmation;
        if (handler is null)
            return (int)CertificateDecision.Trust;

        try
        {
            var info = new CertificateInfo(host ?? "", port, subject ?? "", issuer ?? "",
                                           fingerprint ?? "", oldSubject ?? "", oldIssuer ?? "",
                                           oldFingerprint ?? "");
            return (int)handler(info);
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"certificate confirmation failed: {ex.Message}");
            return (int)CertificateDecision.Reject;
        }
    }

    private void SetSize(int width, int height)
    {
        if (width <= 0 || height <= 0)
            return;
        if (width == _frame.Width && height == _frame.Height)
            return;

        _frame.SetSize(width, height);
        DesktopResized?.Invoke(width, height);
    }

    internal void CopyFrame(nint buffer, int stride, int x, int y, int w, int h)
    {
        var copied = _frame.CopyFrame(buffer, stride, x, y, w, h);
        if (copied is not { } rect)
            return;

        if (Interlocked.Increment(ref _loggedFrames) <= 20)
            Log.WriteRaw("DEBUG", $"frame rect={x},{y} {w}x{h} stride={stride} desktop={_frame.Width}x{_frame.Height} copy={rect.Width}x{rect.Height}");

        var now = Environment.TickCount64;
        var inputTick = Interlocked.Exchange(ref _pendingInputTick, 0);
        if (inputTick != 0)
        {
            var latency = now - inputTick;
            if (latency > 200)
                Log.WriteRaw("WARN", $"input->frame latency {latency} ms (rect {rect.X},{rect.Y} {rect.Width}x{rect.Height})");
            else
                Log.WriteRaw("DEBUG", $"input->frame latency {latency} ms");
        }

        var gap = now - _lastArrivalTick;
        _lastArrivalTick = now;
        if (gap > 2000)
            Log.WriteRaw("WARN", $"frame gap {gap} ms (next rect {rect.X},{rect.Y} {rect.Width}x{rect.Height})");
    }
}
