using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Rdp.Shared;

namespace RabbitRDP.Avalonia.Platform;

/// <summary>
/// Places monitor windows in device pixels and configures service windows.
/// Windows and X11 use the native window handle; on other backends (Wayland)
/// the Avalonia properties are used as a best-effort fallback.
/// </summary>
internal static class WindowPlacementService
{
    private const uint SwpNoZorder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoOwnerZorder = 0x0200;
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    /// <summary>True when the backend can place windows at absolute pixel coordinates.</summary>
    public static bool SupportsAbsolutePositioning
    {
        get
        {
            var kind = BackendKind();
            return kind is Backend.Win32 or Backend.X11;
        }
    }

    /// <summary>Name for diagnostics and the README limitations section.</summary>
    public static string BackendName => BackendKind() switch
    {
        Backend.Win32 => "win32",
        Backend.X11 => "x11",
        _ => "wayland",
    };

    /// <summary>
    /// Moves and resizes <paramref name="window"/> to a device-pixel rectangle.
    /// Returns false when the backend has no absolute positioning; the caller
    /// should then use Avalonia's <see cref="Window.Position"/> properties.
    /// </summary>
    public static bool TryPlace(Window window, PixelRect pixels)
    {
        var handle = window.TryGetPlatformHandle();
        if (handle is null || handle.Handle == nint.Zero)
            return false;

        switch (BackendKind(handle))
        {
            case Backend.Win32:
                return SetWindowPos(handle.Handle, nint.Zero,
                                    pixels.X, pixels.Y, pixels.Width, pixels.Height,
                                    SwpNoZorder | SwpNoActivate | SwpNoOwnerZorder);

            case Backend.X11:
                var display = X11Display;
                if (display == nint.Zero)
                    return false;
                XMoveResizeWindow(display, handle.Handle, pixels.X, pixels.Y,
                                  (uint)pixels.Width, (uint)pixels.Height);
                XFlush(display);
                return true;
        }

        return false;
    }

    /// <summary>Reads the real window rectangle in device pixels.</summary>
    public static bool TryGetBounds(Window window, out PixelRect pixels)
    {
        pixels = default;
        var handle = window.TryGetPlatformHandle();
        if (handle is null || handle.Handle == nint.Zero)
            return false;

        switch (BackendKind(handle))
        {
            case Backend.Win32:
                if (!GetWindowRect(handle.Handle, out var rect))
                    return false;
                pixels = new PixelRect(rect.Left, rect.Top,
                                       Math.Max(0, rect.Right - rect.Left),
                                       Math.Max(0, rect.Bottom - rect.Top));
                return true;

            case Backend.X11:
                var display = X11Display;
                if (display == nint.Zero)
                    return false;
                if (XGetWindowAttributes(display, handle.Handle, out var attributes) == 0)
                    return false;
                pixels = new PixelRect(attributes.x, attributes.y,
                                       Math.Max(0, attributes.width),
                                       Math.Max(0, attributes.height));
                return true;
        }

        return false;
    }

    /// <summary>Reads the current system cursor position in device pixels.</summary>
    public static bool TryGetCursorPosition(out PixelPoint position)
    {
        position = default;
        switch (BackendKind())
        {
            case Backend.Win32:
                if (GetCursorPos(out var point))
                {
                    position = new PixelPoint(point.X, point.Y);
                    return true;
                }
                return false;

            case Backend.X11:
                var display = X11Display;
                if (display == nint.Zero)
                    return false;
                var root = XDefaultRootWindow(display);
                if (root == nint.Zero)
                    return false;
                if (XQueryPointer(display, root, out _, out _, out var x, out var y,
                                  out _, out _, out _) != 0)
                {
                    position = new PixelPoint(x, y);
                    return true;
                }
                return false;
        }

        return false;
    }

    /// <summary>
    /// Marks a service window as a tool window: no taskbar/Alt+Tab entry and,
    /// when requested, no focus stealing.
    /// </summary>
    public static void MakeToolWindow(Window window, bool noActivate)
    {
        window.ShowInTaskbar = false;
        window.ShowActivated = false;

        var handle = window.TryGetPlatformHandle();
        if (handle is null || handle.Handle == nint.Zero)
            return;

        switch (BackendKind(handle))
        {
            case Backend.Win32:
                var style = GetWindowLong(handle.Handle, GwlExStyle);
                style |= WsExToolWindow;
                if (noActivate)
                    style |= WsExNoActivate;
                SetWindowLong(handle.Handle, GwlExStyle, style);
                break;

            case Backend.X11:
                MarkX11ToolWindow(handle.Handle);
                break;
        }
    }

    // ------------------------------------------------------------------
    // backend detection

    private enum Backend
    {
        Win32,
        X11,
        Wayland,
    }

    private static Backend BackendKind() => CurrentBackend ??= DetectBackend();

    private static Backend DetectBackend()
    {
        if (OperatingSystem.IsWindows())
            return Backend.Win32;
        if (OperatingSystem.IsLinux() &&
            string.Equals(Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"),
                          "x11", StringComparison.OrdinalIgnoreCase))
            return Backend.X11;
        if (OperatingSystem.IsLinux() && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            return Backend.X11;
        return Backend.Wayland;
    }

    private static Backend BackendKind(IPlatformHandle handle)
    {
        var descriptor = handle.HandleDescriptor ?? "";
        if (descriptor.Contains("HWND", StringComparison.OrdinalIgnoreCase))
            return Backend.Win32;
        if (descriptor.Contains("X11", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(descriptor, "XID", StringComparison.OrdinalIgnoreCase))
            return Backend.X11;
        return BackendKind();
    }

    private static Backend? CurrentBackend;

    // ------------------------------------------------------------------
    // Win32

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X, Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter,
                                            int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hWnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(nint hWnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(nint hWnd, int index, int value);

    // ------------------------------------------------------------------
    // X11

    [StructLayout(LayoutKind.Sequential)]
    private struct XWindowAttributes
    {
        public int x;
        public int y;
        public int width;
        public int height;
        public int border_width;
        public int depth;
        public nint visual;
        public nint root;
        public int @class;
        public int bit_gravity;
        public int win_gravity;
        public int backing_store;
        public nuint backing_planes;
        public nuint backing_pixel;
        public int save_under;
        public nint colormap;
        public int map_installed;
        public int map_state;
        public nint all_event_masks;
        public nint your_event_mask;
        public nint do_not_propagate_mask;
        public int override_redirect;
        public nint screen;
    }

    private static nint X11DisplayField;

    private static nint X11Display
    {
        get
        {
            if (X11DisplayField == nint.Zero)
            {
                try
                {
                    X11DisplayField = XOpenDisplay(nint.Zero);
                }
                catch (Exception ex)
                {
                    Log.WriteRaw("WARN", $"x11: cannot open display: {ex.Message}");
                }
            }
            return X11DisplayField;
        }
    }

    private const int PropModeReplace = 0;
    private const int AtomTypeAtom = 4;

    private static void MarkX11ToolWindow(nint window)
    {
        var display = X11Display;
        if (display == nint.Zero)
            return;

        try
        {
            var windowType = XInternAtom(display, "_NET_WM_WINDOW_TYPE", false);
            var utility = XInternAtom(display, "_NET_WM_WINDOW_TYPE_UTILITY", false);
            var state = XInternAtom(display, "_NET_WM_STATE", false);
            var skipTaskbar = XInternAtom(display, "_NET_WM_STATE_SKIP_TASKBAR", false);
            var skipPager = XInternAtom(display, "_NET_WM_STATE_SKIP_PAGER", false);

            SetAtomProperty(display, window, windowType, AtomTypeAtom, [(uint)utility]);
            SetAtomProperty(display, window, state, AtomTypeAtom,
                            [(uint)skipTaskbar, (uint)skipPager]);
        }
        catch (Exception ex)
        {
            Log.WriteRaw("WARN", $"x11: cannot mark tool window: {ex.Message}");
        }
    }

    private static void SetAtomProperty(nint display, nint window, nint property,
                                        nint type, uint[] values)
    {
        var data = GCHandle.Alloc(values, GCHandleType.Pinned);
        try
        {
            XChangeProperty(display, window, property, type, 32, PropModeReplace,
                            data.AddrOfPinnedObject(), values.Length);
        }
        finally
        {
            data.Free();
        }
    }

    [DllImport("libX11.so.6", EntryPoint = "XOpenDisplay")]
    private static extern nint XOpenDisplay(nint display);

    [DllImport("libX11.so.6", EntryPoint = "XDefaultRootWindow")]
    private static extern nint XDefaultRootWindow(nint display);

    [DllImport("libX11.so.6", EntryPoint = "XQueryPointer")]
    private static extern int XQueryPointer(nint display, nint window,
                                            out nint rootReturn, out nint childReturn,
                                            out int rootX, out int rootY,
                                            out int winX, out int winY, out uint mask);

    [DllImport("libX11.so.6", EntryPoint = "XMoveResizeWindow")]
    private static extern int XMoveResizeWindow(nint display, nint window,
                                                int x, int y, uint width, uint height);

    [DllImport("libX11.so.6", EntryPoint = "XGetWindowAttributes")]
    private static extern int XGetWindowAttributes(nint display, nint window,
                                                   out XWindowAttributes attributes);

    [DllImport("libX11.so.6", EntryPoint = "XInternAtom")]
    private static extern nint XInternAtom(nint display, string name, bool onlyIfExists);

    [DllImport("libX11.so.6", EntryPoint = "XChangeProperty")]
    private static extern int XChangeProperty(nint display, nint window, nint property,
                                              nint type, int format, int mode,
                                              nint data, int elementCount);

    [DllImport("libX11.so.6", EntryPoint = "XFlush")]
    private static extern int XFlush(nint display);
}
