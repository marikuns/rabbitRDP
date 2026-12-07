using System.Runtime.InteropServices;
using System.Text;
using Rdp.Shared;

// usage: SmokeTest <host> [port] [user] [password] [seconds]
// password may be omitted and supplied through SRDP_PASSWORD instead
if (args.Length < 1)
{
    Console.WriteLine("usage: SmokeTest <host> [port] [user] [password] [seconds]");
    Console.WriteLine("       password may be supplied through SRDP_PASSWORD");
    Console.WriteLine("       SRDP_LOG=0..5 sets the log level, SRDP_AUDIO=1 enables sound,");
    Console.WriteLine("       SRDP_LAYOUT=1 switches to a two-monitor layout once connected");
    return 2;
}

var host = args[0];
var port = args.Length > 1 ? int.Parse(args[1]) : 3389;
var user = args.Length > 2 ? args[2] : "";
var pass = args.Length > 3 && args[3].Length > 0
    ? args[3]
    : Environment.GetEnvironmentVariable("SRDP_PASSWORD") ?? "";
var seconds = args.Length > 4 ? int.Parse(args[4]) : 20;
var logLevel = int.TryParse(Environment.GetEnvironmentVariable("SRDP_LOG"), out var level) ? level : 2;
var audio = Environment.GetEnvironmentVariable("SRDP_AUDIO") == "1";
var layoutRequested = Environment.GetEnvironmentVariable("SRDP_LAYOUT") == "1";
var lastState = 0;
var layoutSent = false;

var monitors = new[] { 0, 0, 1920, 1080, 1, 0 };
var handle = GCHandle.Alloc(monitors, GCHandleType.Pinned);

Native.FrameCb frame = (_, buffer, stride, x, y, w, h) =>
    Console.WriteLine($"[frame] {w}x{h} at {x},{y} stride={stride}");
Native.SizeCb size = (_, w, h) => Console.WriteLine($"[size] {w}x{h}");
Native.StateCb state = (_, s, info) =>
{
    lastState = s;
    Console.WriteLine($"[state] {s} {info}");
};
Native.LogCb log = (_, level, msg) => Console.WriteLine($"[log:{level}] {msg}");
Native.CapabilitiesCb capabilities = (_, caps) =>
    Console.WriteLine($"[caps] 0x{caps:X} ({caps})");
Native.ClipboardTextCb clipText = (_, data, bytes) =>
    Console.WriteLine($"[clip] remote text: {bytes} bytes");
Native.DisplayResultCb display = (_, result, w, h) =>
    Console.WriteLine($"[display] result={result} desktop={w}x{h}");

var cfg = new Native.SrdpConfig
{
    Host = host,
    Port = port,
    Username = user,
    Password = pass,
    Domain = "",
    MonitorCount = 1,
    Monitors = handle.AddrOfPinnedObject(),
    LogLevel = logLevel,
    EnableAudio = audio ? 1 : 0,
    EnableMicrophone = audio ? 1 : 0,
    EnableClipboard = 1,
    EnableUdp = 1,
    FrameAck = 2,
    EnableGfx = 1,
    User = nint.Zero,
    OnFrame = frame,
    OnSize = size,
    OnState = state,
    OnLog = log,
    OnCapabilities = capabilities,
    OnClipboardText = clipText,
    EnableLiveLayout = 1,
    OnDisplayResult = display,
};

Console.WriteLine($"connecting to {host}:{port} as '{user}'...");
var rc = Native.srdp_start(in cfg);
Console.WriteLine($"srdp_start -> {rc}");
if (rc != 0) return 1;

var localText = Encoding.Unicode.GetBytes("RabbitRDP clipboard test\0");
var localHandle = GCHandle.Alloc(localText, GCHandleType.Pinned);
Native.srdp_clipboard_set_text(localHandle.AddrOfPinnedObject(), localText.Length);
localHandle.Free();

var deadline = DateTime.UtcNow.AddSeconds(seconds);
var nextMetrics = DateTime.UtcNow;
var mouseTests = 0;
while (DateTime.UtcNow < deadline)
{
    Thread.Sleep(50);
    // send input even when not connected / after failure: must not crash
    Native.srdp_mouse(0x0800 /* PTR_FLAGS_MOVE */, 100, 100);
    Native.srdp_keyboard(0x0000, 0x1E);
    mouseTests++;

    if (DateTime.UtcNow >= nextMetrics)
    {
        nextMetrics = DateTime.UtcNow.AddSeconds(1);
        if (Native.srdp_metrics_get(out var metrics) != 0)
            Console.WriteLine($"[metrics] rtt={metrics.RttMs}ms rx={metrics.BytesReceived} " +
                              $"gfx={metrics.BytesGraphics} tx={metrics.BytesSent} " +
                              $"frames={metrics.FramesTotal} udp={metrics.UdpActive}");
    }

    if (layoutRequested && !layoutSent && lastState == 2 &&
        (Native.srdp_capabilities() & (int)SessionCapabilities.DisplayControl) != 0)
    {
        var two = new[] { 0, 0, 1920, 1080, 1, 0, 1920, 0, 1920, 1080, 0, 1 };
        var twoHandle = GCHandle.Alloc(two, GCHandleType.Pinned);
        try
        {
            var setRc = Native.srdp_set_monitors(twoHandle.AddrOfPinnedObject(), 2);
            Console.WriteLine($"[display] srdp_set_monitors -> {setRc}");
        }
        finally
        {
            twoHandle.Free();
        }
        layoutSent = true;
    }
}

Console.WriteLine($"final capabilities: 0x{Native.srdp_capabilities():X}");
Native.srdp_stop();
Console.WriteLine("done");
return 0;
