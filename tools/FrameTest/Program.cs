using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Rdp.Shared;
using SuperRDP;

Log.Init();

const int W = 4480, H = 1440;
var stride = W * 4;
var buffer = Marshal.AllocHGlobal(stride * H);

var row = new byte[stride];
for (var y = 0; y < H; y++)
{
    for (var x = 0; x < W; x++)
    {
        row[x * 4 + 0] = (byte)(x & 0xFF);
        row[x * 4 + 1] = (byte)(y & 0xFF);
        row[x * 4 + 2] = (byte)((x >> 8) & 0xFF);
        row[x * 4 + 3] = 0xFF;
    }
    Marshal.Copy(row, 0, buffer + y * stride, stride);
}

static int Check(RdpSession s, int count)
{
    var bad = 0;
    var rnd = new Random(3);
    for (var i = 0; i < count; i++)
    {
        var x = rnd.Next(W);
        var y = rnd.Next(H);
        var (b, g, r) = s.GetRawPixel(x, y);
        if (b != (byte)(x & 0xFF) || g != (byte)(y & 0xFF) || r != (byte)((x >> 8) & 0xFF))
        {
            if (bad < 3)
                Console.WriteLine($"  mismatch {x},{y}: {b},{g},{r} vs {(byte)(x & 0xFF)},{(byte)(y & 0xFF)},{(byte)((x >> 8) & 0xFF)}");
            bad++;
        }
    }
    return bad;
}

var cases = new (string name, (int x, int y, int w, int h)[] rects)[]
{
    ("full only", [(0, 0, W, H)]),
    ("full + 1920x384@0,164", [(0, 0, W, H), (0, 164, 1920, 384)]),
    ("full + 4032x1244@448,0", [(0, 0, W, H), (448, 0, 4032, 1244)]),
    ("full + 2560x320@1920,192", [(0, 0, W, H), (1920, 192, 2560, 320)]),
    ("all", [(0, 0, W, H), (0, 164, 1920, 384), (0, 484, 1920, 384), (0, 804, 1920, 440),
             (448, 1188, 1472, 56), (448, 0, 4032, 1244), (1920, 192, 2560, 320),
             (1920, 448, 2560, 320), (1920, 704, 2560, 320), (1920, 960, 2560, 320)]),
};

foreach (var c in cases)
{
    using var s = new RdpSession();
    foreach (var r in c.rects)
        s.CopyFrame(buffer, stride, r.x, r.y, r.w, r.h);
    var bad = Check(s, 2000);
    Console.WriteLine($"{c.name}: mismatches={bad}");
}

Marshal.FreeHGlobal(buffer);
return 0;
