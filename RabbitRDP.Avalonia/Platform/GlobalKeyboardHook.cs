using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Rdp.Shared;

namespace RabbitRDP.Avalonia.Platform;

/// <summary>
/// Process-global keyboard capture. On Windows a low-level hook is needed
/// because the OS swallows Win, Alt+Tab and similar combinations. On X11 the
/// Win keys and Alt+Tab are grabbed from the X server. On Wayland a global hook
/// is impossible; the control bar's "send combination" action covers that case.
/// </summary>
internal static class GlobalKeyboardHook
{
    private static bool _installed;

    public static bool IsInstalled => _installed;

    /// <summary>True when the hook sees every key, so the window must not forward as well.</summary>
    public static bool CapturesAllKeys => _installed && OperatingSystem.IsWindows();

    public static bool ControlDown => WindowsPart.ControlDown;
    public static bool AltDown => WindowsPart.AltDown;
    public static bool ShiftDown => WindowsPart.ShiftDown;
    public static bool WinDown => WindowsPart.WinDown;

    public static void Install()
    {
        if (_installed)
            return;

        if (OperatingSystem.IsWindows())
        {
            WindowsPart.Install();
            _installed = WindowsPart.IsInstalled;
        }
        else if (OperatingSystem.IsLinux() && IsX11Session())
        {
            _installed = X11Part.Install();
        }

        Log.WriteRaw("INFO",
            $"global keyboard hook: installed={_installed}, backend={BackendName()}");
    }

    /// <summary>
    /// Enables the grabs only while a monitor window owns the keyboard. On
    /// Windows the hook is always transparent when no monitor is active, so
    /// this is a no-op there.
    /// </summary>
    public static void SetActive(bool active)
    {
        if (_installed && OperatingSystem.IsLinux())
            X11Part.SetGrabs(active);
    }

    public static void Uninstall()
    {
        if (!_installed)
            return;
        _installed = false;

        if (OperatingSystem.IsWindows())
            WindowsPart.Uninstall();
        else if (OperatingSystem.IsLinux())
            X11Part.Uninstall();
    }

    private static string BackendName() =>
        OperatingSystem.IsWindows() ? "win32"
        : IsX11Session() ? "x11"
        : "none (wayland)";

    private static bool IsX11Session()
    {
        if (string.Equals(Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"),
                          "wayland", StringComparison.OrdinalIgnoreCase))
            return false;

        var wayland = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY");
        var display = Environment.GetEnvironmentVariable("DISPLAY");
        if (string.IsNullOrEmpty(display))
            return false;
        return string.IsNullOrEmpty(wayland) ||
               string.Equals(Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"),
                             "x11", StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------
    // Windows low-level hook

    private static class WindowsPart
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;
        private const uint LLKHF_EXTENDED = 0x01;

        private delegate nint HookProc(int nCode, nint wParam, nint lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KbdLlHookStruct
        {
            public uint VkCode;
            public uint ScanCode;
            public uint Flags;
            public uint Time;
            public nint ExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern nint SetWindowsHookEx(int idHook, HookProc callback, nint module, uint threadId);

        [DllImport("user32.dll")]
        private static extern bool UnhookWindowsHookEx(nint hook);

        [DllImport("user32.dll")]
        private static extern nint CallNextHookEx(nint hook, int nCode, nint wParam, nint lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern nint GetModuleHandle(string? name);

        private static nint _hook;
        private static HookProc? _callback;
        private static readonly HashSet<uint> Modifiers = new();

        public static bool IsInstalled => _hook != nint.Zero;

        public static bool ControlDown =>
            Modifiers.Contains(0x11) || Modifiers.Contains(0xA2) || Modifiers.Contains(0xA3);

        public static bool AltDown =>
            Modifiers.Contains(0x12) || Modifiers.Contains(0xA4) || Modifiers.Contains(0xA5);

        public static bool ShiftDown =>
            Modifiers.Contains(0x10) || Modifiers.Contains(0xA0) || Modifiers.Contains(0xA1);

        public static bool WinDown =>
            Modifiers.Contains(0x5B) || Modifiers.Contains(0x5C);

        public static void Install()
        {
            if (_hook != nint.Zero)
                return;
            Modifiers.Clear();
            _callback = OnKey;
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _callback, GetModuleHandle(null), 0);
            if (_hook == nint.Zero)
                Log.WriteRaw("WARN", $"keyboard hook install failed: {Marshal.GetLastWin32Error()}");
        }

        public static void Uninstall()
        {
            if (_hook == nint.Zero)
                return;
            UnhookWindowsHookEx(_hook);
            _hook = nint.Zero;
            _callback = null;
        }

        private static nint OnKey(int nCode, nint wParam, nint lParam)
        {
            if (nCode < 0)
                return CallNextHookEx(_hook, nCode, wParam, lParam);

            var message = wParam.ToInt32();
            var down = message is WM_KEYDOWN or WM_SYSKEYDOWN;
            var info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);

            UpdateModifiers(info.VkCode, down);

            var target = MonitorWindow.ActiveWindow;
            if (target is null || !target.IsActive)
                return CallNextHookEx(_hook, nCode, wParam, lParam);

            var ctrl = ControlDown;
            var alt = AltDown;
            return target.HandleKey(info.VkCode, (ushort)info.ScanCode,
                                    (info.Flags & LLKHF_EXTENDED) != 0, down,
                                    ctrl, alt, ShiftDown, WinDown)
                ? 1
                : CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        private static void UpdateModifiers(uint vk, bool down)
        {
            switch (vk)
            {
                case 0x10 or 0xA0 or 0xA1: // Shift / LShift / RShift
                case 0x11 or 0xA2 or 0xA3: // Ctrl / LCtrl / RCtrl
                case 0x12 or 0xA4 or 0xA5: // Alt / LAlt / RAlt
                case 0x5B or 0x5C:         // LWin / RWin
                    if (down)
                        Modifiers.Add(vk);
                    else
                        Modifiers.Remove(vk);
                    break;
            }
        }
    }

    // ------------------------------------------------------------------
    // X11 grabs

    private static class X11Part
    {
        private const int KeyPress = 2;
        private const int KeyRelease = 3;
        private const uint Mod1Mask = 1 << 3;
        private const uint LockMask = 1 << 1;
        private const uint Mod2Mask = 1 << 4;
        private const int GrabModeAsync = 1;
        private const uint XkSuperL = 0xFFEB;
        private const uint XkSuperR = 0xFFEC;
        private const uint XkTab = 0xFF09;

        private static nint _display;
        private static nint _root;
        private static Thread? _thread;
        private static volatile bool _running;
        private static bool _grabbing;
        private static readonly object GrabLock = new();
        private static readonly List<(int Keycode, uint Modifiers)> Grabs = new();

        public static bool Install()
        {
            try
            {
                _display = XOpenDisplay(nint.Zero);
                if (_display == nint.Zero)
                {
                    Log.WriteRaw("WARN", "x11: cannot open display for keyboard grabs");
                    return false;
                }

                _root = XDefaultRootWindow(_display);
                Grabs.Clear();
                _grabbing = false;

                _running = true;
                _thread = new Thread(Loop)
                {
                    IsBackground = true,
                    Name = "RabbitRDP X11 keyboard grabs",
                };
                _thread.Start();
                return true;
            }
            catch (Exception ex)
            {
                Log.WriteRaw("WARN", $"x11 keyboard hook failed: {ex.Message}");
                Uninstall();
                return false;
            }
        }

        /// <summary>Grabs the keys only while a monitor window is focused.</summary>
        public static void SetGrabs(bool enable)
        {
            lock (GrabLock)
            {
                if (_display == nint.Zero || enable == _grabbing)
                    return;

                if (enable)
                {
                    Grab(XkSuperL);
                    Grab(XkSuperR);
                    GrabCombo(XkTab, Mod1Mask);
                    XSync(_display, false);
                }
                else
                {
                    foreach (var (keycode, modifiers) in Grabs)
                        XUngrabKey(_display, keycode, modifiers, _root);
                    Grabs.Clear();
                    XSync(_display, false);
                }

                _grabbing = enable;
            }
        }

        public static void Uninstall()
        {
            SetGrabs(false);
            _running = false;
            if (_display != nint.Zero)
            {
                try
                {
                    XCloseDisplay(_display);
                }
                catch
                {
                    // ignore shutdown races
                }
                _display = nint.Zero;
            }
            _thread = null;
        }

        private static void Grab(uint keysym)
        {
            var keycode = XKeysymToKeycode(_display, keysym);
            if (keycode == 0)
                return;
            foreach (var modifiers in Variants(0))
            {
                XGrabKey(_display, keycode, modifiers, _root, false, GrabModeAsync, GrabModeAsync);
                Grabs.Add((keycode, modifiers));
            }
        }

        private static void GrabCombo(uint keysym, uint required)
        {
            var keycode = XKeysymToKeycode(_display, keysym);
            if (keycode == 0)
                return;
            foreach (var modifiers in Variants(required))
            {
                XGrabKey(_display, keycode, modifiers, _root, false, GrabModeAsync, GrabModeAsync);
                Grabs.Add((keycode, modifiers));
            }
        }

        private static IEnumerable<uint> Variants(uint required)
        {
            yield return required;
            yield return required | LockMask;
            yield return required | Mod2Mask;
            yield return required | LockMask | Mod2Mask;
        }

        private static void Loop()
        {
            while (_running && _display != nint.Zero)
            {
                try
                {
                    while (XPending(_display) > 0)
                    {
                        var ev = new XEvent();
                        XNextEvent(_display, ref ev);
                        if (ev.type is not (KeyPress or KeyRelease))
                            continue;

                        var key = ev.key;
                        var modifiers = key.state & (Mod1Mask | LockMask | Mod2Mask);
                        var down = ev.type == KeyPress;

                        if (key.keycode == XKeysymToKeycode(_display, XkSuperL))
                            Forward(0x5B, true, down);
                        else if (key.keycode == XKeysymToKeycode(_display, XkSuperR))
                            Forward(0x5C, true, down);
                        else if (key.keycode == XKeysymToKeycode(_display, XkTab) &&
                                 (modifiers & Mod1Mask) != 0)
                            Forward(0x0F, false, down);
                    }
                    Thread.Sleep(8);
                }
                catch (Exception ex)
                {
                    Log.WriteRaw("WARN", $"x11 keyboard loop stopped: {ex.Message}");
                    break;
                }
            }
        }

        private static void Forward(ushort scan, bool extended, bool down)
        {
            try
            {
                var target = MonitorWindow.ActiveWindow;
                if (target is null || !target.IsActive)
                    return;
                target.HandleScanKey(scan, extended, down);
            }
            catch (Exception ex)
            {
                Log.WriteRaw("ERROR", $"x11 forward failed: {ex.Message}");
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XKeyEvent
        {
            public int type;
            public nuint serial;
            public int send_event;
            public nint display;
            public nint window;
            public nint root;
            public nint subwindow;
            public nuint time;
            public int x;
            public int y;
            public int x_root;
            public int y_root;
            public uint state;
            public uint keycode;
            public int same_screen;
        }

        [StructLayout(LayoutKind.Explicit, Size = 192)]
        private struct XEvent
        {
            [FieldOffset(0)] public int type;
            [FieldOffset(0)] public XKeyEvent key;
        }

        [DllImport("libX11.so.6", EntryPoint = "XOpenDisplay")]
        private static extern nint XOpenDisplay(nint display);

        [DllImport("libX11.so.6", EntryPoint = "XDefaultRootWindow")]
        private static extern nint XDefaultRootWindow(nint display);

        [DllImport("libX11.so.6", EntryPoint = "XKeysymToKeycode")]
        private static extern byte XKeysymToKeycode(nint display, uint keysym);

        [DllImport("libX11.so.6", EntryPoint = "XGrabKey")]
        private static extern int XGrabKey(nint display, int keycode, uint modifiers,
                                           nint grabWindow, bool ownerEvents,
                                           int pointerMode, int keyboardMode);

        [DllImport("libX11.so.6", EntryPoint = "XUngrabKey")]
        private static extern int XUngrabKey(nint display, int keycode, uint modifiers,
                                             nint grabWindow);

        [DllImport("libX11.so.6", EntryPoint = "XPending")]
        private static extern int XPending(nint display);

        [DllImport("libX11.so.6", EntryPoint = "XNextEvent")]
        private static extern int XNextEvent(nint display, ref XEvent ev);

        [DllImport("libX11.so.6", EntryPoint = "XSync")]
        private static extern int XSync(nint display, bool discard);

        [DllImport("libX11.so.6", EntryPoint = "XCloseDisplay")]
        private static extern int XCloseDisplay(nint display);
    }
}
