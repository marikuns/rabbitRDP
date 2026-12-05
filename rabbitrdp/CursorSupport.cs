using System.IO;
using System.Text;
using System.Windows.Input;

namespace RabbitRDP;

/// <summary>One pointer update received from the native shim.</summary>
/// <remarks>
/// <see cref="Bgra"/> is a top-down BGRA32 buffer of <see cref="Width"/>×<see cref="Height"/>
/// pixels (alpha included) and is null for <see cref="CursorKind.Hidden"/> /
/// <see cref="CursorKind.Default"/>. <see cref="Hash"/> is a content hash used to
/// avoid rebuilding the same cursor on every pointer update.
/// </remarks>
internal readonly record struct CursorUpdate(
    int Kind, int Width, int Height, int HotX, int HotY, ulong Hash, byte[]? Bgra);

/// <summary>
/// Builds WPF cursors from the raw BGRA shapes the RDP engine reports. The shape is
/// scaled to the current image scale (and DPI) and packed into a .cur stream so
/// Windows handles the hotspot and per-monitor DPI itself.
/// </summary>
internal static class CursorFactory
{
    /// <summary>Windows rejects cursor resources larger than 256×256.</summary>
    private const int MaxSize = 256;

    public static Cursor? Create(byte[] bgra, int width, int height, int hotX, int hotY,
                                 double scaleX, double scaleY)
    {
        if (width <= 0 || height <= 0 || bgra.Length < (long)width * height * 4)
            return null;

        var sx = scaleX > 0 ? scaleX : 1.0;
        var sy = scaleY > 0 ? scaleY : 1.0;

        var targetW = Math.Max(1, (int)Math.Round(width * sx));
        var targetH = Math.Max(1, (int)Math.Round(height * sy));

        // large RDP pointers (up to 384 px) do not fit a Windows cursor resource:
        // shrink uniformly and scale the hotspot by the same factor
        if (targetW > MaxSize || targetH > MaxSize)
        {
            var factor = MaxSize / (double)Math.Max(targetW, targetH);
            targetW = Math.Max(1, (int)Math.Round(targetW * factor));
            targetH = Math.Max(1, (int)Math.Round(targetH * factor));
            sx *= factor;
            sy *= factor;
        }

        var targetHotX = Math.Clamp((int)Math.Round(hotX * sx), 0, targetW - 1);
        var targetHotY = Math.Clamp((int)Math.Round(hotY * sy), 0, targetH - 1);

        var scaled = Scale(bgra, width, height, targetW, targetH);
        try
        {
            // MemoryStream is managed-only; WPF reads the icon resource eagerly,
            // so it does not need to stay alive after the Cursor is created
            var stream = BuildCur(scaled, targetW, targetH, targetHotX, targetHotY);
            return new Cursor(stream);
        }
        catch
        {
            // malformed shape: caller falls back to the arrow
            return null;
        }
    }

    /// <summary>Nearest-neighbour resize; preserves the alpha channel exactly.</summary>
    private static byte[] Scale(byte[] src, int srcW, int srcH, int dstW, int dstH)
    {
        var dst = new byte[(long)dstW * dstH * 4];
        for (var y = 0; y < dstH; y++)
        {
            var sy = (int)((long)y * srcH / dstH);
            if (sy >= srcH)
                sy = srcH - 1;

            var srcRow = (long)sy * srcW * 4;
            var dstRow = (long)y * dstW * 4;
            for (var x = 0; x < dstW; x++)
            {
                var sx = (int)((long)x * srcW / dstW);
                if (sx >= srcW)
                    sx = srcW - 1;

                var si = srcRow + (long)sx * 4;
                var di = dstRow + (long)x * 4;
                dst[di] = src[si];
                dst[di + 1] = src[si + 1];
                dst[di + 2] = src[si + 2];
                dst[di + 3] = src[si + 3];
            }
        }
        return dst;
    }

    /// <summary>
    /// Packs a top-down BGRA image into an ICONDIR/ICONDIRENTRY + DIB (.cur) stream.
    /// The DIB stores rows bottom-up; the AND mask is all zero because the 32bpp
    /// alpha channel carries the transparency.
    /// </summary>
    private static MemoryStream BuildCur(byte[] bgra, int width, int height, int hotX, int hotY)
    {
        var andStride = ((width + 31) / 32) * 4;
        var xorSize = width * height * 4;
        var andSize = andStride * height;
        var imageSize = 40 + xorSize + andSize;

        var ms = new MemoryStream(6 + 16 + imageSize);
        using (var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            // ICONDIR
            bw.Write((ushort)0); // reserved
            bw.Write((ushort)2); // type: cursor
            bw.Write((ushort)1); // image count

            // ICONDIRENTRY
            bw.Write((byte)(width >= 256 ? 0 : width));
            bw.Write((byte)(height >= 256 ? 0 : height));
            bw.Write((byte)0); // color count
            bw.Write((byte)0); // reserved
            bw.Write((ushort)hotX);
            bw.Write((ushort)hotY);
            bw.Write((uint)imageSize);
            bw.Write((uint)(6 + 16)); // image offset

            // BITMAPINFOHEADER
            bw.Write((uint)40);
            bw.Write(width);
            bw.Write(height * 2); // XOR + AND
            bw.Write((ushort)1);
            bw.Write((ushort)32);
            bw.Write((uint)0); // BI_RGB
            bw.Write((uint)(xorSize + andSize));
            bw.Write(0);
            bw.Write(0);
            bw.Write((uint)0);
            bw.Write((uint)0);

            // XOR bitmap, bottom-up
            for (var y = height - 1; y >= 0; y--)
                bw.Write(bgra, y * width * 4, width * 4);

            // AND mask, bottom-up (all zero = opaque)
            bw.Write(new byte[andSize]);
        }

        ms.Position = 0;
        return ms;
    }
}

internal static class CursorHash
{
    /// <summary>FNV-1a over the pixel buffer.</summary>
    public static ulong Compute(byte[] data)
    {
        var hash = 14695981039346656037UL;
        foreach (var b in data)
        {
            hash ^= b;
            hash *= 1099511628211UL;
        }
        return hash;
    }
}
