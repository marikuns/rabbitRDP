using System.Runtime.InteropServices;

namespace Rdp.Shared;

/// <summary>P/Invoke bindings to superrdp_shim.dll (native RDP engine).</summary>
public static class Native
{
    private const string Lib = "superrdp_shim";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void FrameCb(nint user, nint buffer, int stride, int x, int y, int w, int h);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void SizeCb(nint user, int width, int height);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void StateCb(nint user, int state, [MarshalAs(UnmanagedType.LPStr)] string info);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void LogCb(nint user, int level, [MarshalAs(UnmanagedType.LPStr)] string message);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void CursorCb(nint user, int kind, int width, int height, int hotX, int hotY,
                                  nint bgra);

    /// <summary>
    /// Asked on the RDP thread when the server certificate changed.
    /// Returns <see cref="CertificateDecision"/> as int: 0 reject, 1 trust, 2 trust once.
    /// </summary>
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int CertCb(nint user, [MarshalAs(UnmanagedType.LPStr)] string host, int port,
                               [MarshalAs(UnmanagedType.LPStr)] string subject,
                               [MarshalAs(UnmanagedType.LPStr)] string issuer,
                               [MarshalAs(UnmanagedType.LPStr)] string fingerprint,
                               [MarshalAs(UnmanagedType.LPStr)] string oldSubject,
                               [MarshalAs(UnmanagedType.LPStr)] string oldIssuer,
                               [MarshalAs(UnmanagedType.LPStr)] string oldFingerprint);

    /// <summary>Called on the RDP thread when the negotiated capability mask changes.</summary>
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void CapabilitiesCb(nint user, int capabilities);

    /// <summary>Called on the RDP thread with UTF-16LE clipboard text from the server.</summary>
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void ClipboardTextCb(nint user, nint utf16, int bytes);

    /// <summary>
    /// Called on the RDP thread after a layout request was processed. The result
    /// is <see cref="Native.Ok"/> or a negative error code; width/height are the
    /// current remote desktop size (0 when unknown).
    /// </summary>
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void DisplayResultCb(nint user, int result, int width, int height);

    [StructLayout(LayoutKind.Sequential)]
    public struct SrdpMetrics
    {
        public int RttMs;
        public int RttBaseMs;
        public long BytesReceived;
        public long BytesSent;
        public int BandwidthKbps;
        public int UdpActive;
        public long FramesTotal;
        public long BytesGraphics;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SrdpConfig
    {
        [MarshalAs(UnmanagedType.LPStr)] public string Host;
        public int Port;
        [MarshalAs(UnmanagedType.LPStr)] public string Username;
        [MarshalAs(UnmanagedType.LPStr)] public string Password;
        [MarshalAs(UnmanagedType.LPStr)] public string Domain;
        public int MonitorCount;
        public nint Monitors; // int32[monitorCount * 6]
        public int LogLevel; // 0 trace .. 5 fatal
        public int EnableAudio;
        public int EnableMicrophone;
        public int EnableClipboard;
        public int EnableUdp;
        public int FrameAck;
        public int EnableGfx;
        public nint User;
        [MarshalAs(UnmanagedType.FunctionPtr)] public FrameCb OnFrame;
        [MarshalAs(UnmanagedType.FunctionPtr)] public SizeCb OnSize;
        [MarshalAs(UnmanagedType.FunctionPtr)] public StateCb OnState;
        [MarshalAs(UnmanagedType.FunctionPtr)] public LogCb OnLog;
        [MarshalAs(UnmanagedType.FunctionPtr)] public CursorCb OnCursor;
        // quality profile (ColorDepth == 0 means "legacy defaults", see srdp_start)
        public int ColorDepth;
        public int GfxMode; // 0 off, 1 progressive, 2 avc420, 3 avc444
        public int DisableWallpaper;
        public int DisableFullWindowDrag;
        public int DisableMenuAnims;
        public int DisableThemes;
        public int AllowFontSmoothing;
        public int AllowDesktopComposition;
        public int ConnectionType;
        public int NetworkAutoDetect;
        // optional: asked when the server certificate changed; null = accept automatically
        [MarshalAs(UnmanagedType.FunctionPtr)] public CertCb? OnCertificateChanged;
        // optional: negotiated capabilities changed (SRDP_CAP_*); null = ignore
        [MarshalAs(UnmanagedType.FunctionPtr)] public CapabilitiesCb? OnCapabilities;
        // optional: remote clipboard text arrived; null = ignore
        [MarshalAs(UnmanagedType.FunctionPtr)] public ClipboardTextCb? OnClipboardText;
        // 1 = allow display layout changes without reconnecting (0 = disabled)
        public int EnableLiveLayout;
        // optional: result of srdp_set_monitors(); null = ignore
        [MarshalAs(UnmanagedType.FunctionPtr)] public DisplayResultCb? OnDisplayResult;
    }

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int srdp_start(in SrdpConfig cfg);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern void srdp_stop();

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int srdp_reconnect();

    public const int Ok = 0;
    public const int ErrBusy = -1;
    public const int ErrParam = -2;
    public const int ErrAlloc = -3;
    public const int ErrUnsupported = -4;
    public const int ErrDisplay = -5;

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern void srdp_mouse(ushort flags, ushort x, ushort y);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern void srdp_keyboard(ushort flags, ushort code);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int srdp_state();

    /// <summary>Current negotiated capability mask (<see cref="SessionCapabilities"/>).</summary>
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int srdp_capabilities();

    /// <summary>Reads the latest session metrics snapshot.</summary>
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int srdp_metrics_get(out SrdpMetrics metrics);

    /// <summary>Replaces the local clipboard text advertised to the session.</summary>
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern void srdp_clipboard_set_text(nint utf16, int bytes);

    /// <summary>
    /// Queues a new monitor layout for the running session. <paramref name="monitors"/>
    /// points at <paramref name="monitorCount"/> × 6 int32: x, y, w, h, primary,
    /// origScreen. The final send result arrives through <see cref="DisplayResultCb"/>.
    /// </summary>
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int srdp_set_monitors(nint monitors, int monitorCount);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern void srdp_request_dump([MarshalAs(UnmanagedType.LPStr)] string path);
}

/// <summary>RDP pointer flags (see the RDP input constants).</summary>
public static class PtrFlags
{
    public const ushort Down = 0x8000;
    public const ushort WheelNegative = 0x0100;
    public const ushort Wheel = 0x0200;
    public const ushort HWheel = 0x0400;
    public const ushort Move = 0x0800;
    public const ushort LeftButton = 0x1000;
    public const ushort RightButton = 0x2000;
    public const ushort MiddleButton = 0x4000;
}

public static class KbdFlags
{
    public const ushort Down = 0x0000;     // key press (KBD_FLAGS_DOWN only marks auto-repeat)
    public const ushort Extended = 0x0100; // E0 prefix (KBD_FLAGS_EXTENDED)
    public const ushort Repeat = 0x4000;   // key was already down (KBD_FLAGS_DOWN)
    public const ushort Release = 0x8000;  // key release (KBD_FLAGS_RELEASE)
}

/// <summary>Kinds reported by the native pointer callback (see srdp_cursor_cb).</summary>
public static class CursorKind
{
    public const int Hidden = 0;  // server declared SYSPTR_NULL
    public const int Default = 1; // server declared the default arrow / shape unavailable
    public const int Bitmap = 2;  // BGRA shape with hotspot
}

/// <summary>Data for a changed server certificate (see srdp_cert_cb).</summary>
public sealed record CertificateInfo(
    string Host,
    int Port,
    string Subject,
    string Issuer,
    string Fingerprint,
    string OldSubject,
    string OldIssuer,
    string OldFingerprint)
{
    public string Endpoint => $"{Host}:{Port}";
}

/// <summary>Answer to a changed certificate; values match the native return codes.</summary>
public enum CertificateDecision
{
    Reject = 0,
    Trust = 1,
    TrustOnce = 2,
}
