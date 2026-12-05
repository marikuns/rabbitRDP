using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace RabbitRDP;

/// <summary>Small Win32 helpers for pixel-accurate window placement and
/// no-activate tool windows (the WPF equivalents of the WinForms app's tricks).</summary>
internal static class Interop
{
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    public const int WS_EX_TOOLWINDOW = 0x00000080;

    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [DllImport("user32.dll")] private static extern bool SetWindowPos(
        nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern int GetWindowLong(nint hWnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(nint hWnd, int index, int value);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);

    public static nint Handle(Window window) => new WindowInteropHelper(window).Handle;

    /// <summary>Places the window using device pixels (DPI-independent).</summary>
    public static void SetPixels(Window window, int x, int y, int width, int height)
    {
        var hwnd = Handle(window);
        if (hwnd != nint.Zero)
            SetWindowPos(hwnd, nint.Zero, x, y, width, height, SWP_NOZORDER | SWP_NOACTIVATE);
    }

    public static RECT GetRect(Window window)
    {
        var hwnd = Handle(window);
        return hwnd != nint.Zero && GetWindowRect(hwnd, out var r) ? r : default;
    }

    /// <summary>WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW: show without stealing focus, no Alt+Tab entry.</summary>
    public static void MakeNoActivateToolWindow(Window window)
    {
        var hwnd = Handle(window);
        if (hwnd == nint.Zero)
            return;
        var style = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, style | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
    }

    public static ushort MapVirtualKeyToScan(uint virtualKey)
    {
        var vsc = MapVirtualKey(virtualKey, 0);
        return (ushort)vsc;
    }
}
