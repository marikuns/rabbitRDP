using System.Runtime.InteropServices;
using RabbitRDP;

namespace RabbitRDP.Core.Tests;

/// <summary>
/// Ported from the removed tools/FrameTest: the native buffer holds the whole
/// desktop and every dirty rect is copied with absolute coordinates. These
/// cases guard against the off-by-one / stride bugs that broke multi-monitor
/// rendering.
/// </summary>
public sealed class FrameBufferTests
{
    private const int W = 4480;
    private const int H = 1440;

    public static IEnumerable<object[]> Cases()
    {
        yield return new object[]
        {
            "full only",
            new (int X, int Y, int W, int H)[] { (0, 0, W, H) },
        };
        yield return new object[]
        {
            "full + 1920x384@0,164",
            new (int X, int Y, int W, int H)[] { (0, 0, W, H), (0, 164, 1920, 384) },
        };
        yield return new object[]
        {
            "full + 4032x1244@448,0",
            new (int X, int Y, int W, int H)[] { (0, 0, W, H), (448, 0, 4032, 1244) },
        };
        yield return new object[]
        {
            "full + 2560x320@1920,192",
            new (int X, int Y, int W, int H)[] { (0, 0, W, H), (1920, 192, 2560, 320) },
        };
        yield return new object[]
        {
            "all",
            new (int X, int Y, int W, int H)[]
            {
                (0, 0, W, H), (0, 164, 1920, 384), (0, 484, 1920, 384), (0, 804, 1920, 440),
                (448, 1188, 1472, 56), (448, 0, 4032, 1244), (1920, 192, 2560, 320),
                (1920, 448, 2560, 320), (1920, 704, 2560, 320), (1920, 960, 2560, 320),
            },
        };
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Copies_every_region_with_absolute_coordinates(
        string name, (int X, int Y, int W, int H)[] rects)
    {
        _ = name;
        var stride = W * 4;
        var native = Marshal.AllocHGlobal(stride * H);
        try
        {
            FillPattern(native, stride);

            var buffer = new FrameBuffer();
            foreach (var r in rects)
                buffer.CopyFrame(native, stride, r.X, r.Y, r.W, r.H);

            var rnd = new Random(3);
            for (var i = 0; i < 2000; i++)
            {
                var x = rnd.Next(W);
                var y = rnd.Next(H);
                var (b, g, r) = buffer.GetRawPixel(x, y);
                Assert.Equal((byte)(x & 0xFF), b);
                Assert.Equal((byte)(y & 0xFF), g);
                Assert.Equal((byte)((x >> 8) & 0xFF), r);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(native);
        }
    }

    [Fact]
    public void Grows_the_buffer_when_a_frame_exceeds_the_known_size()
    {
        var stride = 64 * 4;
        var native = Marshal.AllocHGlobal(stride * 48);
        try
        {
            FillPattern(native, stride, 64, 48);

            var buffer = new FrameBuffer();
            // a frame at an offset implies a larger desktop than announced
            var rect = buffer.CopyFrame(native, stride, 32, 16, 32, 32);

            Assert.NotNull(rect);
            Assert.Equal(64, buffer.Width);
            Assert.Equal(48, buffer.Height);
            Assert.Equal((byte)(20 & 0xFF), buffer.GetRawPixel(40, 20).G);
        }
        finally
        {
            Marshal.FreeHGlobal(native);
        }
    }

    [Fact]
    public void Clips_pending_rects_to_the_buffer()
    {
        var stride = 8 * 4;
        var native = Marshal.AllocHGlobal(stride * 8);
        try
        {
            FillPattern(native, stride, 8, 8);
            var buffer = new FrameBuffer();
            buffer.SetSize(8, 8);

            // drain the initial full repaint so only the clipped write remains
            var target = new RecordingTarget();
            Assert.True(buffer.Update(target));
            target.Writes.Clear();

            // negative origin stays inside the buffer, so only clipping applies
            buffer.CopyFrame(native, stride, -4, -4, 8, 8);

            Assert.True(buffer.Update(target));
            var writes = target.Writes;
            Assert.Single(writes);
            Assert.Equal(new DirtyRect(0, 0, 4, 4), writes[0]);
        }
        finally
        {
            Marshal.FreeHGlobal(native);
        }
    }

    [Fact]
    public void Update_writes_nothing_without_pending_frames()
    {
        var buffer = new FrameBuffer();
        buffer.SetSize(16, 16);

        var target = new RecordingTarget();
        Assert.True(buffer.Update(target));   // resize + full repaint
        Assert.False(buffer.Update(target));  // nothing new
    }

    private static void FillPattern(nint buffer, int stride, int width = W, int height = H)
    {
        var row = new byte[stride];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                row[x * 4 + 0] = (byte)(x & 0xFF);
                row[x * 4 + 1] = (byte)(y & 0xFF);
                row[x * 4 + 2] = (byte)((x >> 8) & 0xFF);
                row[x * 4 + 3] = 0xFF;
            }
            Marshal.Copy(row, 0, buffer + y * stride, stride);
        }
    }

    private sealed class RecordingTarget : IFrameTarget
    {
        public List<DirtyRect> Writes { get; } = new();

        public void Resize(int width, int height) { }

        public void WriteDirty(byte[] pixels, int stride, DirtyRect rect) => Writes.Add(rect);
    }
}
