using System.Runtime.InteropServices;

namespace RabbitRDP;

/// <summary>
/// Process-wide low-level keyboard hook. Needed because Windows swallows Win,
/// Alt+Tab and other system combinations before they reach WPF; while a monitor
/// window is active we forward them to the RDP session and suppress the local
/// action. When no monitor window is active the hook is completely transparent.
/// </summary>
internal static class KeyboardHook
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    private const uint LLKHF_EXTENDED = 0x01;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    private static IntPtr _hook;
    private static HookProc? _callback;
    private static readonly HashSet<uint> Modifiers = new();

    public static bool IsInstalled => _hook != IntPtr.Zero;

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
        if (_hook != IntPtr.Zero)
            return;
        Modifiers.Clear();
        _callback = OnKey;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _callback, GetModuleHandle(null), 0);
    }

    public static void Uninstall()
    {
        if (_hook == IntPtr.Zero)
            return;
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _callback = null;
    }

    public static bool IsKeyDown(int virtualKey) => (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    private static IntPtr OnKey(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0)
            return CallNextHookEx(_hook, nCode, wParam, lParam);

        var message = wParam.ToInt32();
        var down = message is WM_KEYDOWN or WM_SYSKEYDOWN;
        var info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);

        // track modifier state from the hook itself; GetAsyncKeyState is not
        // reliable for generic VK_CONTROL/VK_MENU here
        UpdateModifiers(info.VkCode, down);

        var target = MonitorWindow.ActiveWindow;
        if (target is null || !target.IsLoaded || !target.IsActive)
            return CallNextHookEx(_hook, nCode, wParam, lParam);

        return target.HandleKey(info.VkCode, info.ScanCode, (info.Flags & LLKHF_EXTENDED) != 0, down)
            ? (IntPtr)1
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
