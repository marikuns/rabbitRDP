using System.Globalization;

namespace RabbitRDP;

/// <summary>
/// UI-neutral ARGB color used by the configuration. WPF and Avalonia convert it
/// to their own color types, so the core never references a UI toolkit.
/// </summary>
public readonly record struct RgbColor(byte A, byte R, byte G, byte B)
{
    public static RgbColor FromArgb(uint argb) =>
        new((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    public uint ToArgb() =>
        ((uint)A << 24) | ((uint)R << 16) | ((uint)G << 8) | B;

    public static readonly RgbColor Transparent = new(0x00, 0x00, 0x00, 0x00);
    public static readonly RgbColor Black = new(0xFF, 0x00, 0x00, 0x00);
    public static readonly RgbColor White = new(0xFF, 0xFF, 0xFF, 0xFF);
    public static readonly RgbColor Red = new(0xFF, 0xFF, 0x00, 0x00);
    public static readonly RgbColor Green = new(0xFF, 0x00, 0x80, 0x00);
    public static readonly RgbColor Blue = new(0xFF, 0x00, 0x00, 0xFF);
    public static readonly RgbColor Yellow = new(0xFF, 0xFF, 0xFF, 0x00);
    public static readonly RgbColor Orange = new(0xFF, 0xFF, 0xA5, 0x00);
    public static readonly RgbColor Purple = new(0xFF, 0x80, 0x00, 0x80);
    public static readonly RgbColor Gray = new(0xFF, 0x80, 0x80, 0x80);
    public static readonly RgbColor Silver = new(0xFF, 0xC0, 0xC0, 0xC0);
    public static readonly RgbColor Maroon = new(0xFF, 0x80, 0x00, 0x00);
    public static readonly RgbColor Navy = new(0xFF, 0x00, 0x00, 0x80);
    public static readonly RgbColor Teal = new(0xFF, 0x00, 0x80, 0x80);
    public static readonly RgbColor Lime = new(0xFF, 0x00, 0xFF, 0x00);
    public static readonly RgbColor Aqua = new(0xFF, 0x00, 0xFF, 0xFF);
    public static readonly RgbColor Magenta = new(0xFF, 0xFF, 0x00, 0xFF);
    public static readonly RgbColor Olive = new(0xFF, 0x80, 0x80, 0x00);
    public static readonly RgbColor Brown = new(0xFF, 0xA5, 0x2A, 0x2A);
    public static readonly RgbColor Pink = new(0xFF, 0xFF, 0xC0, 0xCB);

    private static readonly Dictionary<string, RgbColor> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["transparent"] = Transparent,
        ["black"] = Black,
        ["white"] = White,
        ["red"] = Red,
        ["green"] = Green,
        ["blue"] = Blue,
        ["yellow"] = Yellow,
        ["orange"] = Orange,
        ["purple"] = Purple,
        ["gray"] = Gray,
        ["grey"] = Gray,
        ["silver"] = Silver,
        ["maroon"] = Maroon,
        ["navy"] = Navy,
        ["teal"] = Teal,
        ["lime"] = Lime,
        ["aqua"] = Aqua,
        ["cyan"] = Aqua,
        ["magenta"] = Magenta,
        ["fuchsia"] = Magenta,
        ["olive"] = Olive,
        ["brown"] = Brown,
        ["pink"] = Pink,
    };

    /// <summary>
    /// Parses "#RGB", "#RRGGBB", "#AARRGGBB" or a common color name; returns
    /// <paramref name="fallback"/> for empty or malformed input.
    /// </summary>
    public static RgbColor Parse(string? text, RgbColor fallback)
    {
        if (string.IsNullOrWhiteSpace(text))
            return fallback;

        var value = text.Trim();
        if (value.StartsWith('#'))
            return ParseHex(value[1..], fallback);

        return Named.TryGetValue(value, out var named) ? named : fallback;
    }

    private static RgbColor ParseHex(string hex, RgbColor fallback)
    {
        if (hex.Length == 3)
        {
            if (!uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var shortValue))
                return fallback;

            var r = (byte)(((shortValue >> 8) & 0xF) * 17);
            var g = (byte)(((shortValue >> 4) & 0xF) * 17);
            var b = (byte)((shortValue & 0xF) * 17);
            return new RgbColor(0xFF, r, g, b);
        }

        if (hex.Length is not (6 or 8))
            return fallback;

        if (!uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
            return fallback;

        return hex.Length == 6 ? FromArgb(0xFF000000u | value) : FromArgb(value);
    }
}
