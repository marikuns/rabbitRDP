using Avalonia.Input;

namespace RabbitRDP.Avalonia;

/// <summary>Maps Avalonia physical keys to RDP (PC set 1) scan codes.</summary>
public static class KeyMap
{
    public static bool TryMap(PhysicalKey key, out ushort scan, out bool extended)
    {
        extended = false;
        switch (key)
        {
            case PhysicalKey.Escape: scan = 0x01; return true;
            case PhysicalKey.Digit1: scan = 0x02; return true;
            case PhysicalKey.Digit2: scan = 0x03; return true;
            case PhysicalKey.Digit3: scan = 0x04; return true;
            case PhysicalKey.Digit4: scan = 0x05; return true;
            case PhysicalKey.Digit5: scan = 0x06; return true;
            case PhysicalKey.Digit6: scan = 0x07; return true;
            case PhysicalKey.Digit7: scan = 0x08; return true;
            case PhysicalKey.Digit8: scan = 0x09; return true;
            case PhysicalKey.Digit9: scan = 0x0A; return true;
            case PhysicalKey.Digit0: scan = 0x0B; return true;
            case PhysicalKey.Minus: scan = 0x0C; return true;
            case PhysicalKey.Equal: scan = 0x0D; return true;
            case PhysicalKey.Backspace: scan = 0x0E; return true;
            case PhysicalKey.Tab: scan = 0x0F; return true;
            case PhysicalKey.Q: scan = 0x10; return true;
            case PhysicalKey.W: scan = 0x11; return true;
            case PhysicalKey.E: scan = 0x12; return true;
            case PhysicalKey.R: scan = 0x13; return true;
            case PhysicalKey.T: scan = 0x14; return true;
            case PhysicalKey.Y: scan = 0x15; return true;
            case PhysicalKey.U: scan = 0x16; return true;
            case PhysicalKey.I: scan = 0x17; return true;
            case PhysicalKey.O: scan = 0x18; return true;
            case PhysicalKey.P: scan = 0x19; return true;
            case PhysicalKey.BracketLeft: scan = 0x1A; return true;
            case PhysicalKey.BracketRight: scan = 0x1B; return true;
            case PhysicalKey.Enter: scan = 0x1C; return true;
            case PhysicalKey.ControlLeft: scan = 0x1D; return true;
            case PhysicalKey.A: scan = 0x1E; return true;
            case PhysicalKey.S: scan = 0x1F; return true;
            case PhysicalKey.D: scan = 0x20; return true;
            case PhysicalKey.F: scan = 0x21; return true;
            case PhysicalKey.G: scan = 0x22; return true;
            case PhysicalKey.H: scan = 0x23; return true;
            case PhysicalKey.J: scan = 0x24; return true;
            case PhysicalKey.K: scan = 0x25; return true;
            case PhysicalKey.L: scan = 0x26; return true;
            case PhysicalKey.Semicolon: scan = 0x27; return true;
            case PhysicalKey.Quote: scan = 0x28; return true;
            case PhysicalKey.Backquote: scan = 0x29; return true;
            case PhysicalKey.ShiftLeft: scan = 0x2A; return true;
            case PhysicalKey.Backslash: scan = 0x2B; return true;
            case PhysicalKey.Z: scan = 0x2C; return true;
            case PhysicalKey.X: scan = 0x2D; return true;
            case PhysicalKey.C: scan = 0x2E; return true;
            case PhysicalKey.V: scan = 0x2F; return true;
            case PhysicalKey.B: scan = 0x30; return true;
            case PhysicalKey.N: scan = 0x31; return true;
            case PhysicalKey.M: scan = 0x32; return true;
            case PhysicalKey.Comma: scan = 0x33; return true;
            case PhysicalKey.Period: scan = 0x34; return true;
            case PhysicalKey.Slash: scan = 0x35; return true;
            case PhysicalKey.ShiftRight: scan = 0x36; return true;
            case PhysicalKey.NumPadMultiply: scan = 0x37; return true;
            case PhysicalKey.AltLeft: scan = 0x38; return true;
            case PhysicalKey.Space: scan = 0x39; return true;
            case PhysicalKey.CapsLock: scan = 0x3A; return true;
            case PhysicalKey.F1: scan = 0x3B; return true;
            case PhysicalKey.F2: scan = 0x3C; return true;
            case PhysicalKey.F3: scan = 0x3D; return true;
            case PhysicalKey.F4: scan = 0x3E; return true;
            case PhysicalKey.F5: scan = 0x3F; return true;
            case PhysicalKey.F6: scan = 0x40; return true;
            case PhysicalKey.F7: scan = 0x41; return true;
            case PhysicalKey.F8: scan = 0x42; return true;
            case PhysicalKey.F9: scan = 0x43; return true;
            case PhysicalKey.F10: scan = 0x44; return true;
            case PhysicalKey.NumLock: scan = 0x45; return true;
            case PhysicalKey.ScrollLock: scan = 0x46; return true;
            case PhysicalKey.NumPad7: scan = 0x47; return true;
            case PhysicalKey.NumPad8: scan = 0x48; return true;
            case PhysicalKey.NumPad9: scan = 0x49; return true;
            case PhysicalKey.NumPadSubtract: scan = 0x4A; return true;
            case PhysicalKey.NumPad4: scan = 0x4B; return true;
            case PhysicalKey.NumPad5: scan = 0x4C; return true;
            case PhysicalKey.NumPad6: scan = 0x4D; return true;
            case PhysicalKey.NumPadAdd: scan = 0x4E; return true;
            case PhysicalKey.NumPad1: scan = 0x4F; return true;
            case PhysicalKey.NumPad2: scan = 0x50; return true;
            case PhysicalKey.NumPad3: scan = 0x51; return true;
            case PhysicalKey.NumPad0: scan = 0x52; return true;
            case PhysicalKey.NumPadDecimal: scan = 0x53; return true;
            case PhysicalKey.F11: scan = 0x57; return true;
            case PhysicalKey.F12: scan = 0x58; return true;

            // extended (E0-prefixed) keys
            case PhysicalKey.NumPadEnter: scan = 0x1C; extended = true; return true;
            case PhysicalKey.ControlRight: scan = 0x1D; extended = true; return true;
            case PhysicalKey.NumPadDivide: scan = 0x35; extended = true; return true;
            case PhysicalKey.PrintScreen: scan = 0x37; extended = true; return true;
            case PhysicalKey.AltRight: scan = 0x38; extended = true; return true;
            case PhysicalKey.Home: scan = 0x47; extended = true; return true;
            case PhysicalKey.ArrowUp: scan = 0x48; extended = true; return true;
            case PhysicalKey.PageUp: scan = 0x49; extended = true; return true;
            case PhysicalKey.ArrowLeft: scan = 0x4B; extended = true; return true;
            case PhysicalKey.ArrowRight: scan = 0x4D; extended = true; return true;
            case PhysicalKey.End: scan = 0x4F; extended = true; return true;
            case PhysicalKey.ArrowDown: scan = 0x50; extended = true; return true;
            case PhysicalKey.PageDown: scan = 0x51; extended = true; return true;
            case PhysicalKey.Insert: scan = 0x52; extended = true; return true;
            case PhysicalKey.Delete: scan = 0x53; extended = true; return true;
            case PhysicalKey.MetaLeft: scan = 0x5B; extended = true; return true;
            case PhysicalKey.MetaRight: scan = 0x5C; extended = true; return true;
            case PhysicalKey.ContextMenu: scan = 0x5D; extended = true; return true;

            default:
                scan = 0;
                return false;
        }
    }
}
