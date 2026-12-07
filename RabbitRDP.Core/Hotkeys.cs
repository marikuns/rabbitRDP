using System;
using System.Collections.Generic;
using System.Linq;

namespace RabbitRDP;

/// <summary>
/// A keyboard shortcut: zero or more modifier keys plus a virtual-key code.
/// Parsing and formatting use the same canonical form as config.json.
/// </summary>
public readonly record struct HotkeyGesture(
    bool Ctrl, bool Alt, bool Shift, bool Win, int VirtualKey)
{
    /// <summary>True when no key is assigned.</summary>
    public bool IsEmpty => VirtualKey == 0;

    /// <summary>True for Ctrl/Alt/Win; Shift alone does not count.</summary>
    public bool HasCommandModifier => Ctrl || Alt || Win;

    /// <summary>F1..F24 may be used without modifiers.</summary>
    public bool IsFunctionKey => VirtualKey is >= 0x70 and <= 0x87;

    /// <summary>Letters and digits require a command modifier to avoid swallowing typing.</summary>
    public bool IsLetterOrDigit =>
        VirtualKey is >= 0x41 and <= 0x5A || VirtualKey is >= 0x30 and <= 0x39;

    /// <summary>Only F1..F24, A..Z and 0..9 can be assigned.</summary>
    public bool IsSupportedKey => IsFunctionKey || IsLetterOrDigit;

    /// <summary>True when the gesture can be assigned to an action.</summary>
    public bool IsValid =>
        !IsEmpty && IsSupportedKey && (!IsLetterOrDigit || HasCommandModifier);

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

    /// <summary>Human-readable name for a supported virtual-key code.</summary>
    public static string KeyName(int virtualKey)
    {
        if (virtualKey is >= 0x70 and <= 0x87)
            return $"F{virtualKey - 0x6F}";
        if (virtualKey is >= 0x41 and <= 0x5A)
            return ((char)virtualKey).ToString();
        if (virtualKey is >= 0x30 and <= 0x39)
            return ((char)virtualKey).ToString();
        return $"VK{virtualKey:X2}";
    }

    /// <summary>
    /// Parses "Ctrl+Alt+M" style text. Only F1..F24, A..Z and 0..9 are accepted;
    /// letters/digits need Ctrl, Alt or Win.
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

            var key = ParseKey(token);
            if (key == 0)
                return false;

            gesture = new HotkeyGesture(ctrl, alt, shift, win, key);
            return gesture.IsValid;
        }

        return false;
    }

    private static int ParseKey(string token)
    {
        if (token.Length == 1)
        {
            var c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z')
                return c;
            if (c is >= '0' and <= '9')
                return c;
            return 0;
        }

        if (token.Length is 2 or 3 &&
            (token[0] is 'f' or 'F') &&
            int.TryParse(token.AsSpan(1), out var number) &&
            number is >= 1 and <= 24)
            return 0x6F + number;

        return 0;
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
