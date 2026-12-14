using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using RabbitRDP.Licensing;
using Rdp.Shared;
using SkiaSharp;

namespace RabbitRDP;

/// <summary>
/// One RDP session: owns the native shim connection and the shared
/// <see cref="FrameBuffer"/>. The RDP thread only copies decoded pixels into
/// plain memory and records dirty rectangles; the UI thread pushes them into a
/// WriteableBitmap.
/// </summary>
internal sealed class RdpSession : IDisposable, IDebugPreviewSource, IFrameTarget
{
    private readonly FrameBuffer _frame = new();

    private WriteableBitmap? _bitmap; // UI thread only

    private static readonly Native.FrameCb FrameCb = OnFrame;
    private static readonly Native.SizeCb SizeCb = OnSize;
    private static readonly Native.StateCb StateCb = OnState;
    private static readonly Native.LogCb LogCbDelegate = OnLog;
    private static readonly Native.CursorCb CursorCbDelegate = OnCursor;
    private static readonly Native.CertCb CertCbDelegate = OnCertificateChanged;
    private static readonly Native.CapabilitiesCb CapabilitiesCbDelegate = OnCapabilities;
    private static readonly Native.ClipboardTextCb ClipboardTextCbDelegate = OnClipboardText;
    private static readonly Native.DisplayResultCb DisplayResultCbDelegate = OnDisplayResult;

    private static RdpSession? _current;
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

    private sealed record ConnectArgs(
        string Host, int Port, string Username, string Password, string Domain,
        MonitorLayout[] Monitors, int LogLevel, QualitySettings Quality, bool EnableMicrophone);

    private ConnectArgs? _connectArgs;

    public event Action<int, int>? DesktopResized;
    public event Action<int, string>? StateChanged;
    public event Action<int, string>? LogReceived;
    public event Action<CursorUpdate>? CursorChanged;
    /// <summary>Negotiated capabilities changed. Raised on the RDP thread.</summary>
    public event Action<SessionCapabilities>? CapabilitiesChanged;
    /// <summary>Clipboard text arrived from the server. Raised on the RDP thread.</summary>
    public event Action<string>? ClipboardTextReceived;

    /// <summary>Local clipboard used for text redirection (set by the app).</summary>
    public IClipboard? Clipboard { get; set; }

    public static Func<CertificateInfo, CertificateDecision>? CertificateConfirmation { get; set; }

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

    public int DesktopWidth => _frame.Width;
    public int DesktopHeight => _frame.Height;
    public bool IsConnected => _connected;
    public bool IsConnecting => Volatile.Read(ref _state) == 1;

    public long Version => _frame.Version;
    public long FrameCount => _frame.Version;
    public DateTime LastFrameUtc => _frame.LastFrameUtc;

    public void Start(string host, int port, string username, string password, string domain,
                      IReadOnlyList<MonitorLayout> monitors, int logLevel, QualitySettings quality,
                      bool enableMicrophone = false)
    {
        var copy = new MonitorLayout[monitors.Count];
        for (var i = 0; i < monitors.Count; i++)
        {
            var m = monitors[i];
            copy[i] = new MonitorLayout(m.X, m.Y, m.Width, m.Height, m.Primary);
        }

        _connectArgs = new ConnectArgs(host, port, username, password, domain, copy,
                                       logLevel, quality, enableMicrophone);
        StartNative(_connectArgs);
    }

    private void StartNative(ConnectArgs args)
    {
        _current = this;
        _profileAudio = args.Quality.Audio;
        _profileMicrophone = args.EnableMicrophone;
        _profileClipboard = args.Quality.Clipboard;
        _connected = false;
        Volatile.Write(ref _state, 0);
        Interlocked.Exchange(ref _capabilities, 0);

        var monitors = args.Monitors;
        var mons = new int[monitors.Length * 6];
        for (var i = 0; i < monitors.Length; i++)
        {
            var m = monitors[i];
            mons[i * 6 + 0] = m.X;
            mons[i * 6 + 1] = m.Y;
            mons[i * 6 + 2] = m.Width;
            mons[i * 6 + 3] = m.Height;
            mons[i * 6 + 4] = m.Primary ? 1 : 0;
            mons[i * 6 + 5] = i;
        }

        var quality = args.Quality;
        var cfg = new Native.SrdpConfig
        {
            Host = args.Host,
            Port = args.Port,
            Username = args.Username,
            Password = args.Password,
            Domain = args.Domain,
            MonitorCount = monitors.Length,
            Monitors = Marshal.AllocHGlobal(mons.Length * 4),
            LogLevel = Math.Clamp(args.LogLevel, 0, 5),
            EnableAudio = quality.Audio ? 1 : 0,
            EnableClipboard = quality.Clipboard ? 1 : 0,
            EnableUdp = quality.Udp ? 1 : 0,
            FrameAck = Math.Clamp(quality.FrameAck, 0, 16),
            EnableGfx = quality.GfxMode != 0 ? 1 : 0,
            EnableMicrophone = args.EnableMicrophone ? 1 : 0,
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

    /// <summary>
    /// Restarts the native connection in place using the last start arguments.
    /// Local windows and their geometry stay alive because the same session
    /// object is reused; only the native connection is recreated.
    /// </summary>
    public bool RestartConnection()
    {
        var args = _connectArgs;
        if (args is null)
            return false;

        StopClipboardSync();
        CancelLayoutRequest();
        CertificatePrompt.Cancel();
        if (_started)
        {
            _started = false;
            Native.srdp_stop();
        }

        _connected = false;
        Volatile.Write(ref _state, 0);
        Interlocked.Exchange(ref _capabilities, 0);
        _lastClipboardText = null;
        _current = this;

        try
        {
            StartNative(args);
            return true;
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"in-place reconnect failed: {ex.Message}");
            return false;
        }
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

        if (Volatile.Read(ref _layoutRequest) is not null)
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

    private void NoteInputSent() =>
        Interlocked.CompareExchange(ref _pendingInputTick, Environment.TickCount64, 0);

    public void Dispose() => Stop();

    // ------------------------------------------------------------------
    // UI thread: push the shared framebuffer into the WriteableBitmap

    public WriteableBitmap? UpdateBitmap()
    {
        _frame.Update(this);
        return _bitmap;
    }

    void IFrameTarget.Resize(int width, int height) =>
        _bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
                                      PixelFormat.Bgra8888, AlphaFormat.Opaque);

    unsafe void IFrameTarget.WriteDirty(byte[] pixels, int stride, DirtyRect rect)
    {
        var bitmap = _bitmap;
        if (bitmap is null || rect.IsEmpty)
            return;

        using var fb = bitmap.Lock();
        var rowBytes = rect.Width * 4;
        fixed (byte* src = pixels)
        {
            var srcBase = src + (long)rect.Y * stride + (long)rect.X * 4;
            var dstBase = (byte*)fb.Address + (long)rect.Y * fb.RowBytes + (long)rect.X * 4;
            for (var row = 0; row < rect.Height; row++)
                Buffer.MemoryCopy(srcBase + (long)row * stride,
                                  dstBase + (long)row * fb.RowBytes,
                                  rowBytes, rowBytes);
        }
    }

    IImage? IDebugPreviewSource.UpdatePreviewBitmap() => UpdateBitmap();

    public bool SaveDesktopPng(string path) =>
        _frame.ReadPixels((pixels, width, height) =>
        {
            var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
                using var image = SKImage.FromPixels(info, handle.AddrOfPinnedObject(), width * 4);
                using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                using var stream = File.Create(path);
                data.SaveTo(stream);
                return true;
            }
            finally
            {
                handle.Free();
            }
        });

    // ------------------------------------------------------------------
    // native callbacks (RDP thread) — plain memory only

    private static void OnFrame(nint user, nint buffer, int stride, int x, int y, int w, int h)
    {
        try
        {
            var session = _current;
            if (session is null)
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
            _current?.SetSize(width, height);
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
            _current?.LogReceived?.Invoke(level, message ?? "");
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
            _current?.CompleteLayoutRequest(result, width, height);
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

    /// <summary>Starts clipboard polling after the window/clipboard is available.</summary>
    public void EnableClipboardSync()
    {
        if (_profileClipboard && Clipboard is not null && _clipboardTimer is null)
            StartClipboardSync();
    }

    private void StartClipboardSync()
    {
        if (!_profileClipboard || Clipboard is null)
            return;

        if (_clipboardTimer is not null)
        {
            _clipboardTimer.Stop();
            _clipboardTimer.Tick -= OnClipboardTimerTick;
        }

        _lastClipboardText = null;
        _clipboardTimer = new DispatcherTimer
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

    private async void OnClipboardTimerTick(object? sender, EventArgs e)
    {
        if (_clipboardBusy || !_started)
            return;

        var clipboard = Clipboard;
        if (clipboard is null)
            return;

        _clipboardBusy = true;
        try
        {
            var text = await clipboard.TryGetTextAsync();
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
        if (Dispatcher.UIThread.CheckAccess())
            ApplyRemoteClipboard(text);
        else
            Dispatcher.UIThread.Post(() => ApplyRemoteClipboard(text));
    }

    private async void ApplyRemoteClipboard(string text)
    {
        var clipboard = Clipboard;
        if (clipboard is null || _clipboardBusy ||
            string.Equals(text, _lastClipboardText, StringComparison.Ordinal))
            return;

        _clipboardBusy = true;
        try
        {
            await clipboard.SetTextAsync(text);
            _lastClipboardText = text;
        }
        catch (Exception ex)
        {
            Log.WriteRaw("DEBUG", $"clipboard set failed: {ex.Message}");
        }
        finally
        {
            _clipboardBusy = false;
        }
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

    private void CopyFrame(nint buffer, int stride, int x, int y, int w, int h)
    {
        var copied = _frame.CopyFrame(buffer, stride, x, y, w, h);
        if (copied is not { } rect)
            return;

        if (Interlocked.Increment(ref _loggedFrames) <= 20)
            Log.WriteRaw("DEBUG",
                $"frame rect={x},{y} {w}x{h} stride={stride} " +
                $"desktop={_frame.Width}x{_frame.Height} copy={rect.Width}x{rect.Height}");

        var now = Environment.TickCount64;
        var inputTick = Interlocked.Exchange(ref _pendingInputTick, 0);
        if (inputTick != 0)
        {
            var latency = now - inputTick;
            if (latency > 200)
                Log.WriteRaw("WARN", $"input->frame latency {latency} ms");
            else
                Log.WriteRaw("DEBUG", $"input->frame latency {latency} ms");
        }

        var gap = now - _lastArrivalTick;
        _lastArrivalTick = now;
        if (gap > 2000)
            Log.WriteRaw("WARN", $"frame gap {gap} ms");
    }
}
