using System.Runtime.InteropServices;

namespace RabbitRDP;

/// <summary>One dirty region of the desktop framebuffer, in desktop pixels.</summary>
public readonly record struct DirtyRect(int X, int Y, int Width, int Height)
{
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public static DirtyRect Empty => default;

    /// <summary>Clips the rect to a <paramref name="width"/>×<paramref name="height"/> surface.</summary>
    public DirtyRect Clip(int width, int height)
    {
        var x0 = Math.Max(0, X);
        var y0 = Math.Max(0, Y);
        var x1 = Math.Min(width, X + Width);
        var y1 = Math.Min(height, Y + Height);
        return x1 <= x0 || y1 <= y0 ? Empty : new DirtyRect(x0, y0, x1 - x0, y1 - y0);
    }

    public long Area => (long)Width * Height;
}

/// <summary>
/// A renderer that consumes the framebuffer. Implemented by the UI clients
/// (WPF / Avalonia) so the shared <see cref="FrameBuffer"/> stays UI-free.
/// </summary>
public interface IFrameTarget
{
    /// <summary>Called when the target surface must be (re)created for the given size.</summary>
    void Resize(int width, int height);

    /// <summary>
    /// Copies one region from <paramref name="pixels"/>. The source stride is
    /// the full desktop width; <paramref name="rect"/> is already clipped.
    /// </summary>
    void WriteDirty(byte[] pixels, int stride, DirtyRect rect);
}

/// <summary>
/// The full remote desktop framebuffer shared by the WPF and Avalonia clients.
///
/// Threading contract:
///  - the RDP thread only calls <see cref="CopyFrame"/> / <see cref="SetSize"/>,
///    which copy decoded pixels into a plain byte[] and record dirty rectangles;
///  - the UI thread calls <see cref="Update"/> from a timer, which pushes the
///    pending rectangles into the platform bitmap through <see cref="IFrameTarget"/>.
/// </summary>
public sealed class FrameBuffer
{
    public const int BytesPerPixel = 4;

    /// <summary>Pending rects above this count collapse into one full repaint.</summary>
    private const int MaxPendingRects = 4096;

    /// <summary>Applying more than this many rects costs more than one full copy.</summary>
    private const int FullCopyThreshold = 24;

    private readonly object _sync = new();
    private byte[] _pixels = new byte[BytesPerPixel];
    private int _width;
    private int _height;
    private int _targetWidth;
    private int _targetHeight;
    private readonly List<DirtyRect> _pending = new();
    private long _version;
    private long _lastFrameTicksUtc = DateTime.UtcNow.Ticks;

    /// <summary>Width of the remote desktop, 0 until the first size is known.</summary>
    public int Width
    {
        get { lock (_sync) return _width; }
    }

    public int Height
    {
        get { lock (_sync) return _height; }
    }

    /// <summary>Monotonically increasing frame counter, incremented for every received update.</summary>
    public long Version => Volatile.Read(ref _version);

    public DateTime LastFrameUtc => new(Volatile.Read(ref _lastFrameTicksUtc), DateTimeKind.Utc);

    /// <summary>Bytes per row of the shared buffer.</summary>
    public int Stride
    {
        get { lock (_sync) return _width * BytesPerPixel; }
    }

    /// <summary>
    /// Resizes the desktop, preserving the overlapping top-left area and
    /// queueing a full repaint. Safe to call from the RDP thread.
    /// </summary>
    public void SetSize(int width, int height)
    {
        if (width <= 0 || height <= 0)
            return;

        lock (_sync)
        {
            if (width == _width && height == _height)
                return;

            var oldW = _width;
            var oldH = _height;
            var newPixels = new byte[(long)width * height * BytesPerPixel];
            if (oldW > 0 && oldH > 0 && _pixels.Length > 0)
            {
                var copyW = Math.Min(oldW, width);
                var copyH = Math.Min(oldH, height);
                for (var row = 0; row < copyH; row++)
                    Buffer.BlockCopy(_pixels, row * oldW * BytesPerPixel,
                                     newPixels, row * width * BytesPerPixel, copyW * BytesPerPixel);
            }

            _pixels = newPixels;
            Volatile.Write(ref _width, width);
            Volatile.Write(ref _height, height);
            _pending.Clear();
            _pending.Add(new DirtyRect(0, 0, width, height));
        }
    }

    /// <summary>
    /// Copies one decoded region from the native buffer into the framebuffer and
    /// returns the clipped rect that was written, or null when nothing changed.
    /// The native buffer holds the WHOLE desktop (absolute coordinates).
    /// Safe to call from the RDP thread.
    /// </summary>
    public unsafe DirtyRect? CopyFrame(nint buffer, int stride, int x, int y, int w, int h)
    {
        if (w <= 0 || h <= 0 || stride <= 0 || buffer == nint.Zero)
            return null;

        lock (_sync)
        {
            var dw = _width;
            var dh = _height;

            // the desktop grew beyond our buffer: reallocate preserving content
            if (x + w > dw || y + h > dh)
            {
                var nw = Math.Max(dw, x + w);
                var nh = Math.Max(dh, y + h);
                var grown = new byte[(long)nw * nh * BytesPerPixel];
                for (var row = 0; row < dh; row++)
                    Buffer.BlockCopy(_pixels, row * dw * BytesPerPixel,
                                     grown, row * nw * BytesPerPixel, dw * BytesPerPixel);
                _pixels = grown;
                dw = nw;
                dh = nh;
                Volatile.Write(ref _width, dw);
                Volatile.Write(ref _height, dh);
            }

            var rect = new DirtyRect(x, y, w, h).Clip(dw, dh);
            if (rect.IsEmpty)
                return null;

            var rowBytes = Math.Min(rect.Width * BytesPerPixel, stride);

            fixed (byte* dstBase = _pixels)
            {
                var dst = dstBase + (long)rect.Y * dw * BytesPerPixel + (long)rect.X * BytesPerPixel;
                var srcBase = (byte*)buffer;
                // the source offset is absolute, not relative to the rect origin
                var srcOffset = (long)rect.Y * stride + (long)rect.X * BytesPerPixel;
                for (var row = 0; row < rect.Height; row++)
                    Buffer.MemoryCopy(srcBase + srcOffset + (long)row * stride,
                                      dst + (long)row * dw * BytesPerPixel,
                                      rowBytes, rowBytes);
            }

            _pending.Add(rect);
            // pathological backlog (window hidden/minimised for a long time): collapse to full repaint
            if (_pending.Count > MaxPendingRects)
            {
                _pending.Clear();
                _pending.Add(new DirtyRect(0, 0, dw, dh));
            }

            Interlocked.Increment(ref _version);
            Volatile.Write(ref _lastFrameTicksUtc, DateTime.UtcNow.Ticks);
            return rect;
        }
    }

    /// <summary>
    /// Applies queued dirty rects to <paramref name="target"/> and returns
    /// whether anything was written. UI thread only.
    /// </summary>
    public bool Update(IFrameTarget target)
    {
        lock (_sync)
        {
            var w = _width;
            var h = _height;
            if (w <= 0 || h <= 0)
                return false;

            if (_targetWidth != w || _targetHeight != h)
            {
                _targetWidth = w;
                _targetHeight = h;
                _pending.Clear();
                target.Resize(w, h);
                target.WriteDirty(_pixels, w * BytesPerPixel, new DirtyRect(0, 0, w, h));
                return true;
            }

            if (_pending.Count == 0)
                return false;

            long area = 0;
            foreach (var rect in _pending)
                area += rect.Area;

            if (_pending.Count > FullCopyThreshold || area > (long)w * h / 2)
            {
                _pending.Clear();
                target.WriteDirty(_pixels, w * BytesPerPixel, new DirtyRect(0, 0, w, h));
                return true;
            }

            foreach (var rect in _pending)
            {
                var clipped = rect.Clip(w, h);
                if (!clipped.IsEmpty)
                    target.WriteDirty(_pixels, w * BytesPerPixel, clipped);
            }

            _pending.Clear();
            return true;
        }
    }

    /// <summary>
    /// Runs <paramref name="reader"/> under the buffer lock with the raw pixels,
    /// width and height. Used for PNG dumps and pixel checks.
    /// </summary>
    public bool ReadPixels(Func<byte[], int, int, bool> reader)
    {
        lock (_sync)
        {
            if (_width <= 0 || _height <= 0)
                return false;
            return reader(_pixels, _width, _height);
        }
    }

    /// <summary>Returns one BGR(A) pixel. Primarily for tests and diagnostics.</summary>
    public (byte B, byte G, byte R) GetRawPixel(int x, int y)
    {
        lock (_sync)
        {
            if (x < 0 || y < 0 || x >= _width || y >= _height)
                return (0, 0, 0);

            var offset = (long)y * _width * BytesPerPixel + (long)x * BytesPerPixel;
            return (_pixels[offset], _pixels[offset + 1], _pixels[offset + 2]);
        }
    }
}
