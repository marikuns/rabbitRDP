using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using RabbitRDP.Licensing;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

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
internal sealed class WpfSession : IDisposable
{
    private readonly object _sync = new();

    private byte[] _pixels = new byte[4];
    private int _desktopWidth;
    private int _desktopHeight;

    private WriteableBitmap? _bitmap;               // UI thread only
    private readonly List<Int32Rect> _pending = new();

    private static readonly Native.FrameCb FrameCb = OnFrame;
    private static readonly Native.SizeCb SizeCb = OnSize;
    private static readonly Native.StateCb StateCb = OnState;
    private static readonly Native.LogCb LogCbDelegate = OnLog;
    private static readonly Native.CursorCb CursorCbDelegate = OnCursor;
    private static readonly Native.CertCb CertCbDelegate = OnCertificateChanged;

    private static WpfSession? _current;
    private volatile bool _connected;
    private int _state;
    private bool _started;
    private long _frameCount;
    private long _lastFrameTicksUtc = DateTime.UtcNow.Ticks;
    private long _lastArrivalTick = Environment.TickCount64;
    private long _pendingInputTick;
    private int _loggedFrames;

    public event Action<int, int>? DesktopResized;
    public event Action<int, string>? StateChanged; // state, info
    public event Action<int, string>? LogReceived; // level, message
    /// <summary>Remote pointer shape/visibility changed. Raised on the RDP thread.</summary>
    public event Action<CursorUpdate>? CursorChanged;

    /// <summary>
    /// Asked on the RDP thread when the server certificate changed. The handler
    /// must marshal to the UI thread itself. Null keeps the native auto-accept.
    /// </summary>
    public static Func<CertificateInfo, CertificateDecision>? CertificateConfirmation { get; set; }

    public int DesktopWidth => Volatile.Read(ref _desktopWidth);
    public int DesktopHeight => Volatile.Read(ref _desktopHeight);
    public bool IsConnected => _connected;
    public bool IsConnecting => Volatile.Read(ref _state) == 1;

    /// <summary>Monotonically increasing frame counter, incremented for every received update.</summary>
    public long Version => Volatile.Read(ref _frameCount);
    public long FrameCount => Volatile.Read(ref _frameCount);
    public DateTime LastFrameUtc => new(Volatile.Read(ref _lastFrameTicksUtc), DateTimeKind.Utc);

    public void Start(string host, int port, string username, string password, string domain,
                      IReadOnlyList<MonitorLayout> monitors, int logLevel, QualitySettings quality,
                      bool enableMicrophone = false)
    {
        _current = this;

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
        };
        Marshal.Copy(mons, 0, cfg.Monitors, mons.Length);

        var rc = Native.srdp_start(in cfg);
        Marshal.FreeHGlobal(cfg.Monitors);
        if (rc != 0)
            throw new InvalidOperationException($"srdp_start failed: {rc}");
        _started = true;
    }

    public void Stop()
    {
        if (!_started)
            return;
        _started = false;
        CertificatePrompt.Cancel();
        Native.srdp_stop();
        _current = null;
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
        lock (_sync)
        {
            var w = _desktopWidth;
            var h = _desktopHeight;
            if (w <= 0 || h <= 0)
                return null;

            if (_bitmap is null || _bitmap.PixelWidth != w || _bitmap.PixelHeight != h)
            {
                _bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
                _pending.Clear();
                _bitmap.WritePixels(new Int32Rect(0, 0, w, h), _pixels, w * 4, 0);
                return _bitmap;
            }

            if (_pending.Count == 0)
                return _bitmap;

            long area = 0;
            foreach (var r in _pending)
                area += (long)r.Width * r.Height;

            if (_pending.Count > 200)
                Log.WriteRaw("WARN", $"render backlog: {_pending.Count} dirty rects pending");

            // many/large rects: one full copy is cheaper than N WritePixels calls
            if (_pending.Count > 24 || area > (long)w * h / 2)
            {
                _pending.Clear();
                _bitmap.WritePixels(new Int32Rect(0, 0, w, h), _pixels, w * 4, 0);
                return _bitmap;
            }

            foreach (var rect in _pending)
            {
                var clipped = Clip(rect, w, h);
                if (clipped.Width > 0 && clipped.Height > 0)
                {
                    // source stride stays the full desktop width, offset points at the rect origin
                    _bitmap.WritePixels(clipped, _pixels, w * 4, clipped.Y * w * 4 + clipped.X * 4);
                }
            }
            _pending.Clear();
            return _bitmap;
        }
    }

    private static Int32Rect Clip(Int32Rect r, int width, int height)
    {
        var x0 = Math.Max(0, r.X);
        var y0 = Math.Max(0, r.Y);
        var x1 = Math.Min(width, r.X + r.Width);
        var y1 = Math.Min(height, r.Y + r.Height);
        return x1 <= x0 || y1 <= y0 ? Int32Rect.Empty : new Int32Rect(x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>Saves the current desktop framebuffer as PNG (UI thread).</summary>
    public bool SaveDesktopPng(string path)
    {
        lock (_sync)
        {
            var w = _desktopWidth;
            var h = _desktopHeight;
            if (w <= 0 || h <= 0)
                return false;

            using var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly,
                                    System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            try
            {
                unsafe
                {
                    fixed (byte* src = _pixels)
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
        }
    }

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

        lock (_sync)
        {
            if (width == _desktopWidth && height == _desktopHeight)
                return;

            var oldW = _desktopWidth;
            var oldH = _desktopHeight;
            var newPixels = new byte[(long)width * height * 4];
            if (oldW > 0 && oldH > 0 && _pixels.Length > 0)
            {
                // preserve the overlapping top-left area
                var copyW = Math.Min(oldW, width);
                var copyH = Math.Min(oldH, height);
                for (var row = 0; row < copyH; row++)
                    Buffer.BlockCopy(_pixels, row * oldW * 4, newPixels, row * width * 4, copyW * 4);
            }

            _pixels = newPixels;
            Volatile.Write(ref _desktopWidth, width);
            Volatile.Write(ref _desktopHeight, height);
            _pending.Clear();
            _pending.Add(new Int32Rect(0, 0, width, height));
        }
        DesktopResized?.Invoke(width, height);
    }

    internal unsafe void CopyFrame(nint buffer, int stride, int x, int y, int w, int h)
    {
        if (w <= 0 || h <= 0 || stride <= 0 || buffer == nint.Zero)
            return;

        lock (_sync)
        {
            var dw = _desktopWidth;
            var dh = _desktopHeight;

            // desktop grew beyond our buffer: reallocate preserving content
            if (x + w > dw || y + h > dh)
            {
                var nw = Math.Max(dw, x + w);
                var nh = Math.Max(dh, y + h);
                var grown = new byte[(long)nw * nh * 4];
                for (var row = 0; row < dh; row++)
                    Buffer.BlockCopy(_pixels, row * dw * 4, grown, row * nw * 4, dw * 4);
                _pixels = grown;
                dw = nw;
                dh = nh;
                Volatile.Write(ref _desktopWidth, dw);
                Volatile.Write(ref _desktopHeight, dh);
                Task.Run(() => DesktopResized?.Invoke(dw, dh));
            }

            // clamp to the buffer
            var x0 = Math.Max(0, x);
            var y0 = Math.Max(0, y);
            var x1 = Math.Min(dw, x + w);
            var y1 = Math.Min(dh, y + h);
            if (x1 <= x0 || y1 <= y0)
                return;

            var copyW = x1 - x0;
            var copyH = y1 - y0;
            var rowBytes = Math.Min(copyW * 4, stride);

            if (Interlocked.Increment(ref _loggedFrames) <= 20)
                Log.WriteRaw("DEBUG", $"frame rect={x},{y} {w}x{h} stride={stride} desktop={dw}x{dh} copy={copyW}x{copyH} rowBytes={rowBytes}");

            fixed (byte* dstBase = _pixels)
            {
                var dst = dstBase + (long)y0 * dw * 4 + (long)x0 * 4;
                var srcBase = (byte*)buffer;
                // the source buffer holds the WHOLE desktop, so the region
                // offset is absolute (y0/x0), not relative to the rect origin
                var srcOffset = (long)y0 * stride + (long)x0 * 4;
                for (var row = 0; row < copyH; row++)
                    NativeBuffer.Memcpy(dst + row * dw * 4, srcBase + srcOffset + (long)row * stride,
                                        rowBytes);
            }

            _pending.Add(new Int32Rect(x0, y0, copyW, copyH));
            // pathological backlog (window hidden/minimised for a long time): collapse to full repaint
            if (_pending.Count > 4096)
            {
                _pending.Clear();
                _pending.Add(new Int32Rect(0, 0, dw, dh));
            }
            Interlocked.Increment(ref _frameCount);
            Volatile.Write(ref _lastFrameTicksUtc, DateTime.UtcNow.Ticks);

            var now = Environment.TickCount64;
            var inputTick = Interlocked.Exchange(ref _pendingInputTick, 0);
            if (inputTick != 0)
            {
                var latency = now - inputTick;
                if (latency > 200)
                    Log.WriteRaw("WARN", $"input->frame latency {latency} ms (rect {x0},{y0} {copyW}x{copyH})");
                else
                    Log.WriteRaw("DEBUG", $"input->frame latency {latency} ms");
            }

            var gap = now - _lastArrivalTick;
            _lastArrivalTick = now;
            if (gap > 2000)
                Log.WriteRaw("WARN", $"frame gap {gap} ms (next rect {x0},{y0} {copyW}x{copyH})");
        }
    }
}

internal static class NativeBuffer
{
    [DllImport("msvcrt.dll", EntryPoint = "memcpy",
        CallingConvention = CallingConvention.Cdecl)]
    public static unsafe extern void Memcpy(byte* dst, byte* src, int count);
}
