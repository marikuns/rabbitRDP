namespace RabbitRDP;

/// <summary>Resolved server/client quality parameters passed to one session.</summary>
public sealed record QualitySettings
{
    /// <summary>16 or 32.</summary>
    public int ColorDepth { get; init; } = 32;
    /// <summary>0 = off, 1 = progressive, 2 = avc420, 3 = avc444.</summary>
    public int GfxMode { get; init; } = 3;
    public int FrameAck { get; init; } = 2;
    public bool Udp { get; init; }
    public bool Audio { get; init; } = true;
    public bool Clipboard { get; init; } = true;
    public bool DisableWallpaper { get; init; }
    public bool DisableFullWindowDrag { get; init; }
    public bool DisableMenuAnims { get; init; }
    public bool DisableThemes { get; init; }
    public bool FontSmoothing { get; init; } = true;
    public bool DesktopComposition { get; init; } = true;
    /// <summary>RDP CONNECTION_TYPE_* hint (0 = leave the engine default).</summary>
    public int ConnectionType { get; init; }
    public bool NetworkAutoDetect { get; init; }

    // client-side rendering (applied live, no reconnect)
    public int MaxFps { get; init; } = 60;
    public string ScalingQuality { get; init; } = "high";

    public static QualitySettings FromProfile(ConnectionProfile p) => new()
    {
        ColorDepth = p.ColorDepth == 16 ? 16 : 32,
        GfxMode = ParseGfxMode(p.GfxMode),
        FrameAck = Math.Clamp(p.FrameAck, 0, 16),
        Udp = p.Udp,
        Audio = p.Audio,
        Clipboard = p.Clipboard,
        DisableWallpaper = p.DisableWallpaper,
        DisableFullWindowDrag = p.DisableFullWindowDrag,
        DisableMenuAnims = p.DisableMenuAnims,
        DisableThemes = p.DisableThemes,
        FontSmoothing = p.FontSmoothing,
        DesktopComposition = p.DesktopComposition,
        ConnectionType = ConnectionTypeFor(p.QualityProfile),
        // FreeRDP fails the connection (STATE_RUN_FAILED) when a server sends a
        // CONNECTTIME RTT request while autodetect is disabled, so keep it on
        // for every preset. The channel overhead is negligible.
        NetworkAutoDetect = true,
        MaxFps = Math.Clamp(p.MaxFps, 10, 120),
        ScalingQuality = NormalizeScaling(p.ScalingQuality),
    };

    public static int ParseGfxMode(string? mode) => mode?.Trim().ToLowerInvariant() switch
    {
        "off" => 0,
        "progressive" => 1,
        "avc420" => 2,
        _ => 3, // avc444 is the default
    };

    public static string GfxModeName(int mode) => mode switch
    {
        0 => "off",
        1 => "progressive",
        2 => "avc420",
        _ => "avc444",
    };

    public static string NormalizeScaling(string? quality) => quality?.Trim().ToLowerInvariant() switch
    {
        "low" => "low",
        "nearest" => "nearest",
        _ => "high",
    };

    /// <summary>RDP CONNECTION_TYPE_* values; custom profiles let the server detect.</summary>
    private static int ConnectionTypeFor(string? profile) => profile?.Trim().ToLowerInvariant() switch
    {
        QualityPresets.Lan => 6,        // CONNECTION_TYPE_LAN
        QualityPresets.Internet => 4,   // CONNECTION_TYPE_BROADBAND_HIGH
        QualityPresets.Low => 2,        // CONNECTION_TYPE_BROADBAND_LOW
        _ => 7,                         // CONNECTION_TYPE_AUTODETECT
    };
}

/// <summary>
/// The LAN / Internet / Low presets. A preset fills every quality field; editing
/// any of them moves the profile to <c>custom</c> while keeping the resolved values.
/// </summary>
public static class QualityPresets
{
    public const string Lan = "lan";
    public const string Internet = "internet";
    public const string Low = "low";
    public const string Custom = "custom";

    public static readonly string[] All = [Lan, Internet, Low, Custom];

    /// <summary>Stable localization key for a preset; the UI layer translates it.</summary>
    public static string Key(string? profile) => profile?.Trim().ToLowerInvariant() switch
    {
        Internet => "settings.quality.internet",
        Low => "settings.quality.low",
        Custom => "settings.quality.custom",
        _ => "settings.quality.lan",
    };

    /// <summary>
    /// UI-neutral English name. Clients that localize the interface translate
    /// <see cref="Key"/> instead of using this value.
    /// </summary>
    public static string DisplayName(string? profile) => profile?.Trim().ToLowerInvariant() switch
    {
        Internet => "Internet",
        Low => "Low bandwidth",
        Custom => "Custom",
        _ => "LAN",
    };

    public static void Apply(ConnectionProfile profile, string preset)
    {
        switch (preset?.Trim().ToLowerInvariant())
        {
            case Internet:
                profile.ColorDepth = 32;
                profile.GfxMode = "avc420";
                profile.FrameAck = 1;
                profile.Udp = false;
                profile.Audio = true;
                profile.Clipboard = true;
                profile.DisableWallpaper = true;
                profile.DisableFullWindowDrag = true;
                profile.DisableMenuAnims = true;
                profile.DisableThemes = false;
                profile.FontSmoothing = true;
                profile.DesktopComposition = false;
                profile.MaxFps = 30;
                profile.ScalingQuality = "high";
                profile.QualityProfile = Internet;
                break;

            case Low:
                profile.ColorDepth = 16;
                profile.GfxMode = "progressive";
                profile.FrameAck = 0;
                profile.Udp = false;
                profile.Audio = false;
                profile.Clipboard = true;
                profile.DisableWallpaper = true;
                profile.DisableFullWindowDrag = true;
                profile.DisableMenuAnims = true;
                profile.DisableThemes = true;
                profile.FontSmoothing = false;
                profile.DesktopComposition = false;
                profile.MaxFps = 20;
                profile.ScalingQuality = "low";
                profile.QualityProfile = Low;
                break;

            case Custom:
                profile.QualityProfile = Custom;
                break;

            default: // LAN
                profile.ColorDepth = 32;
                profile.GfxMode = "avc444";
                profile.FrameAck = 2;
                profile.Udp = false;
                profile.Audio = true;
                profile.Clipboard = true;
                profile.DisableWallpaper = false;
                profile.DisableFullWindowDrag = false;
                profile.DisableMenuAnims = false;
                profile.DisableThemes = false;
                profile.FontSmoothing = true;
                profile.DesktopComposition = true;
                profile.MaxFps = 60;
                profile.ScalingQuality = "high";
                profile.QualityProfile = Lan;
                break;
        }
    }

    /// <summary>Returns the preset whose values match the profile, or <c>custom</c>.</summary>
    public static string Detect(ConnectionProfile p)
    {
        if (Matches(p, 32, "avc444", 2, false, true, true, false, false, false, false, true, true, 60, "high"))
            return Lan;
        if (Matches(p, 32, "avc420", 1, false, true, true, true, true, true, false, true, false, 30, "high"))
            return Internet;
        if (Matches(p, 16, "progressive", 0, false, false, true, true, true, true, true, false, false, 20, "low"))
            return Low;
        return Custom;
    }

    /// <summary>Fills quality fields missing from pre-profile configs without changing behaviour.</summary>
    public static void Normalize(ConnectionProfile p)
    {
        if (!string.IsNullOrWhiteSpace(p.QualityProfile))
        {
            p.QualityProfile = p.QualityProfile.Trim().ToLowerInvariant();
            return;
        }

        // legacy config: the old "gfx" switch is the only explicit quality choice
        p.GfxMode = p.Gfx ? "avc444" : "off";
        p.QualityProfile = Detect(p);
    }

    private static bool Matches(ConnectionProfile p, int depth, string gfx, int frameAck, bool udp,
                                bool audio, bool clipboard, bool noWallpaper, bool noDrag,
                                bool noAnims, bool noThemes, bool fontSmoothing,
                                bool composition, int maxFps, string scaling)
    {
        return p.ColorDepth == depth
               && string.Equals(p.GfxMode?.Trim(), gfx, StringComparison.OrdinalIgnoreCase)
               && p.FrameAck == frameAck
               && p.Udp == udp
               && p.Audio == audio
               && p.Clipboard == clipboard
               && p.DisableWallpaper == noWallpaper
               && p.DisableFullWindowDrag == noDrag
               && p.DisableMenuAnims == noAnims
               && p.DisableThemes == noThemes
               && p.FontSmoothing == fontSmoothing
               && p.DesktopComposition == composition
               && p.MaxFps == maxFps
               && string.Equals(QualitySettings.NormalizeScaling(p.ScalingQuality), scaling,
                                StringComparison.Ordinal);
    }
}
