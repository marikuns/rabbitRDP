using System;
using System.Collections.Generic;
using System.Linq;

namespace RabbitRDP;

/// <summary>
/// A keyboard shortcut: at least one modifier key plus a regular key.
/// Parsing and formatting use the same canonical form as config.json.
/// </summary>
public readonly record struct HotkeyGesture(
    bool Ctrl, bool Alt, bool Shift, bool Win, int VirtualKey)
{
    /// <summary>True when no key is assigned.</summary>
    public bool IsEmpty => VirtualKey == 0;

    /// <summary>At least one modifier is required for every assigned key.</summary>
    public bool HasModifier => Ctrl || Alt || Shift || Win;

    /// <summary>True when the gesture uses a supported key and has a modifier.</summary>
    public bool IsValid => !IsEmpty && HasModifier && IsSupportedKeyCode(VirtualKey);

    /// <summary>Checks the exact modifier set and key code.</summary>
    public bool Matches(int virtualKey, bool ctrl, bool alt, bool shift, bool win) =>
        VirtualKey == virtualKey && Ctrl == ctrl && Alt == alt && Shift == shift && Win == win;

    /// <summary>Canonical config/display form, e.g. "Ctrl+Shift+F12".</summary>
    public string Format()
    {
        var parts = new List<string>(5);
        if (Ctrl) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        if (Win) parts.Add("Win");
        parts.Add(KeyName(VirtualKey));
        return string.Join("+", parts);
    }

    public override string ToString() => Format();

    /// <summary>Human-readable name for a virtual-key code.</summary>
    public static string KeyName(int virtualKey) =>
        TryGetKeyName(virtualKey, out var name) ? name : $"VK{virtualKey:X2}";

    /// <summary>True for keys that can be assigned to an action.</summary>
    public static bool IsSupportedKeyCode(int virtualKey) => TryGetKeyName(virtualKey, out _);

    /// <summary>
    /// Parses "Ctrl+Alt+M" style text. Any supported key is accepted as long as
    /// the gesture contains Ctrl, Alt, Shift or Win.
    /// </summary>
    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var tokens = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
            return false;

        var ctrl = false;
        var alt = false;
        var shift = false;
        var win = false;

        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            var isLast = i == tokens.Length - 1;

            if (!isLast)
            {
                switch (token.ToLowerInvariant())
                {
                    case "ctrl":
                    case "control":
                        ctrl = true;
                        break;
                    case "alt":
                        alt = true;
                        break;
                    case "shift":
                        shift = true;
                        break;
                    case "win":
                    case "windows":
                    case "meta":
                    case "super":
                        win = true;
                        break;
                    default:
                        return false;
                }
                continue;
            }

            if (!TryParseKey(token, out var key))
                return false;

            gesture = new HotkeyGesture(ctrl, alt, shift, win, key);
            return gesture.IsValid;
        }

        return false;
    }

    private static bool TryGetKeyName(int virtualKey, out string name)
    {
        name = virtualKey switch
        {
            >= 0x41 and <= 0x5A => ((char)virtualKey).ToString(),
            >= 0x30 and <= 0x39 => ((char)virtualKey).ToString(),
            >= 0x70 and <= 0x87 => $"F{virtualKey - 0x6F}",
            >= 0x60 and <= 0x69 => $"NumPad{virtualKey - 0x60}",
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x1B => "Escape",
            0x20 => "Space",
            0x21 => "PageUp",
            0x22 => "PageDown",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "Left",
            0x26 => "Up",
            0x27 => "Right",
            0x28 => "Down",
            0x2D => "Insert",
            0x2E => "Delete",
            0x6A => "Multiply",
            0x6B => "Add",
            0x6C => "Separator",
            0x6D => "Subtract",
            0x6E => "Decimal",
            0x6F => "Divide",
            0xBA => "Semicolon",
            0xBB => "Plus",
            0xBC => "Comma",
            0xBD => "Minus",
            0xBE => "Period",
            0xBF => "Slash",
            0xC0 => "Grave",
            0xDB => "BracketLeft",
            0xDC => "Backslash",
            0xDD => "BracketRight",
            0xDE => "Quote",
            _ => "",
        };
        return name.Length > 0;
    }

    private static bool TryParseKey(string token, out int virtualKey)
    {
        virtualKey = 0;
        if (token.Length == 1)
        {
            var c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z')
            {
                virtualKey = c;
                return true;
            }
            if (c is >= '0' and <= '9')
            {
                virtualKey = c;
                return true;
            }

            virtualKey = token[0] switch
            {
                ';' => 0xBA,
                '=' => 0xBB,
                ',' => 0xBC,
                '-' => 0xBD,
                '.' => 0xBE,
                '/' => 0xBF,
                '`' => 0xC0,
                '[' => 0xDB,
                '\\' => 0xDC,
                ']' => 0xDD,
                '\'' => 0xDE,
                _ => 0,
            };
            return virtualKey != 0;
        }

        if (token.Length is 2 or 3 &&
            (token[0] is 'f' or 'F') &&
            int.TryParse(token.AsSpan(1), out var function) &&
            function is >= 1 and <= 24)
        {
            virtualKey = 0x6F + function;
            return true;
        }

        var lower = token.ToLowerInvariant();
        if (lower.StartsWith("numpad", StringComparison.Ordinal) &&
            int.TryParse(lower.AsSpan(6), out var numPad) &&
            numPad is >= 0 and <= 9)
        {
            virtualKey = 0x60 + numPad;
            return true;
        }
        if (lower.StartsWith("num", StringComparison.Ordinal) &&
            int.TryParse(lower.AsSpan(3), out var num) &&
            num is >= 0 and <= 9)
        {
            virtualKey = 0x60 + num;
            return true;
        }

        virtualKey = lower switch
        {
            "backspace" => 0x08,
            "tab" => 0x09,
            "enter" or "return" => 0x0D,
            "escape" or "esc" => 0x1B,
            "space" => 0x20,
            "pageup" or "pgup" => 0x21,
            "pagedown" or "pgdn" => 0x22,
            "end" => 0x23,
            "home" => 0x24,
            "left" => 0x25,
            "up" => 0x26,
            "right" => 0x27,
            "down" => 0x28,
            "insert" or "ins" => 0x2D,
            "delete" or "del" => 0x2E,
            "multiply" => 0x6A,
            "add" => 0x6B,
            "separator" => 0x6C,
            "subtract" => 0x6D,
            "decimal" => 0x6E,
            "divide" => 0x6F,
            "semicolon" => 0xBA,
            "plus" or "equals" => 0xBB,
            "comma" => 0xBC,
            "minus" => 0xBD,
            "period" => 0xBE,
            "slash" => 0xBF,
            "grave" => 0xC0,
            "bracketleft" => 0xDB,
            "backslash" => 0xDC,
            "bracketright" => 0xDD,
            "quote" => 0xDE,
            _ => 0,
        };
        return virtualKey != 0;
    }
}

/// <summary>One configurable global hotkey action.</summary>
public sealed record HotkeyActionDefinition(string Id, string LabelKey, string Default);

/// <summary>Catalog, defaults and normalization for global hotkeys.</summary>
public static class HotkeyCatalog
{
    public const string ToggleControlBar = "toggleControlBar";
    public const string ToggleFullscreen = "toggleFullscreen";
    public const string MinimizeWindow = "minimizeWindow";
    public const string ShowWindowSwitcher = "showWindowSwitcher";
    public const string ToggleDebugPreview = "toggleDebugPreview";

    private static readonly HotkeyActionDefinition[] BaseActions =
    [
        new(ToggleControlBar, "hotkey.toggleControlBar", "Ctrl+F10"),
        new(ToggleFullscreen, "hotkey.toggleFullscreen", "Ctrl+F11"),
        new(MinimizeWindow, "hotkey.minimizeWindow", "Ctrl+F12"),
        new(ToggleDebugPreview, "hotkey.toggleDebugPreview", "Ctrl+Shift+F12"),
    ];

    private static readonly HotkeyActionDefinition[] AvaloniaActions =
    [
        .. BaseActions,
        new(ShowWindowSwitcher, "hotkey.showWindowSwitcher", "Ctrl+F9"),
    ];

    /// <summary>
    /// The Avalonia client exposes the window-switcher hotkey; the WPF client
    /// keeps the original catalog until the switcher is implemented there.
    /// </summary>
    public static bool IncludeWindowSwitcher { get; set; }

    public static IReadOnlyList<HotkeyActionDefinition> All =>
        IncludeWindowSwitcher ? AvaloniaActions : BaseActions;

    public static HotkeyActionDefinition? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;
        return All.FirstOrDefault(a => string.Equals(a.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static Dictionary<string, string> CreateDefaults()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var action in All)
            result[action.Id] = action.Default;
        return result;
    }

    /// <summary>
    /// Keeps known actions, replaces invalid/missing gestures with defaults and
    /// resolves duplicate assignments deterministically in catalog order.
    /// </summary>
    public static Dictionary<string, string> Normalize(IDictionary<string, string>? saved)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var gestures = new Dictionary<string, HotkeyGesture>(StringComparer.OrdinalIgnoreCase);

        foreach (var action in All)
        {
            var raw = FindSavedValue(saved, action.Id);
            if (raw is not null && HotkeyGesture.TryParse(raw, out var parsed))
                gestures[action.Id] = parsed;
            else if (HotkeyGesture.TryParse(action.Default, out var fallback))
                gestures[action.Id] = fallback;
        }

        var used = new HashSet<HotkeyGesture>();
        foreach (var action in All)
        {
            var gesture = gestures[action.Id];
            if (!used.Add(gesture) &&
                HotkeyGesture.TryParse(action.Default, out var fallback) &&
                used.Add(fallback))
                gesture = fallback;

            used.Add(gesture);
            result[action.Id] = gesture.IsValid ? gesture.Format() : action.Default;
        }

        return result;
    }

    private static string? FindSavedValue(IDictionary<string, string>? saved, string id)
    {
        if (saved is null)
            return null;
        foreach (var pair in saved)
        {
            if (string.Equals(pair.Key?.Trim(), id, StringComparison.OrdinalIgnoreCase))
                return pair.Value;
        }
        return null;
    }
}

/// <summary>Immutable hotkey snapshot used by the input handlers.</summary>
public sealed class HotkeyMap
{
    private readonly Dictionary<string, HotkeyGesture> _gestures;

    private HotkeyMap(Dictionary<string, HotkeyGesture> gestures) => _gestures = gestures;

    public static HotkeyMap Default { get; } = FromDictionary(null);

    public IReadOnlyDictionary<string, HotkeyGesture> Gestures => _gestures;

    public static HotkeyMap FromConfig(AppConfig? root) => FromDictionary(root?.Hotkeys);

    public static HotkeyMap FromDictionary(IDictionary<string, string>? saved)
    {
        var normalized = HotkeyCatalog.Normalize(saved);
        var gestures = new Dictionary<string, HotkeyGesture>(StringComparer.OrdinalIgnoreCase);
        foreach (var action in HotkeyCatalog.All)
        {
            if (normalized.TryGetValue(action.Id, out var text) &&
                HotkeyGesture.TryParse(text, out var gesture))
                gestures[action.Id] = gesture;
        }
        return new HotkeyMap(gestures);
    }

    /// <summary>Returns the action id whose gesture matches, or null.</summary>
    public string? Match(int virtualKey, bool ctrl, bool alt, bool shift, bool win)
    {
        foreach (var action in HotkeyCatalog.All)
        {
            if (_gestures.TryGetValue(action.Id, out var gesture) &&
                gesture.Matches(virtualKey, ctrl, alt, shift, win))
                return action.Id;
        }
        return null;
    }
}
