using System.Text.Json;
using System.Text.Json.Serialization;

namespace RabbitRDP;

/// <summary>One virtual remote monitor in the RDP desktop layout.</summary>
public sealed class MonitorLayout
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Primary { get; set; }

    public MonitorLayout() { }

    public MonitorLayout(int x, int y, int width, int height, bool primary = false)
    {
        X = x; Y = y; Width = width; Height = height; Primary = primary;
    }

    public override string ToString() => $"{Width}x{Height} @ {X},{Y}{(Primary ? " *" : "")}";
}

/// <summary>Side of the monitor window the control bar is docked to.</summary>
public enum ControlBarSide
{
    Top = 0,
    Bottom = 1,
    Left = 2,
    Right = 3,
}

/// <summary>Saved geometry of one monitor window (device pixels).</summary>
public sealed class WindowLayoutState
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Fullscreen { get; set; }
    /// <summary>Window is pinned above other applications (default: false).</summary>
    public bool AlwaysOnTop { get; set; }
    /// <summary>Control bar dock side: "top" | "bottom" | "left" | "right".</summary>
    public string PanelSide { get; set; } = "top";
    /// <summary>Control bar position along the docked side, 0..1 (default: centered).</summary>
    public double PanelOffset { get; set; } = 0.5;
    /// <summary>Control bar stays expanded instead of auto-hiding (default: false).</summary>
    public bool PanelAlwaysVisible { get; set; }
}

/// <summary>One saved machine: identity + all session settings.</summary>
public sealed class ConnectionProfile
{
    /// <summary>Stable identity used for list edits/renames; survives restarts.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>Custom display name shown in the manager and the window header.</summary>
    public string Name { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 3389;
    public string Username { get; set; } = "";
    /// <summary>Runtime-only password (stored encrypted under the master password).</summary>
    [JsonIgnore] public string Password { get; set; } = "";
    /// <summary>Set when the password or save flag changed and the vault must be synced.</summary>
    [JsonIgnore] public bool PasswordDirty { get; set; }
    /// <summary>Persist the password in the encrypted vault (default: true).</summary>
    public bool SavePassword { get; set; } = true;
    /// <summary>AES-256-GCM blob (base64 nonce+tag+ciphertext) under the master key.</summary>
    public string PasswordEncrypted { get; set; } = "";
    /// <summary>Legacy plaintext "password" field; migrated and never written again.</summary>
    [JsonPropertyName("password")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyPassword { get; set; }
    public string Domain { get; set; } = "";
    /// <summary>trace | debug | info | warn | error (default: info).</summary>
    public string LogLevel { get; set; } = "info";
    /// <summary>Audio playback redirection (rdpsnd, winmm backend).</summary>
    public bool Audio { get; set; } = true;
    /// <summary>Microphone capture (audin, winmm). Default: false.</summary>
    public bool Microphone { get; set; }
    /// <summary>Clipboard redirection (default: true).</summary>
    public bool Clipboard { get; set; } = true;
    /// <summary>Automatically dump the desktop to logs\frame-*.png a few seconds after start.</summary>
    public bool DebugDump { get; set; }
    /// <summary>"contain" (default, keep aspect) or "stretch" (fill the window).</summary>
    public string FitMode { get; set; } = "contain";
    /// <summary>Show the remote pointer shape over the image (default: true).</summary>
    public bool RemoteCursor { get; set; } = true;
    /// <summary>RDP-UDP multitransport (default: false; experimental, may stall on some links).</summary>
    public bool Udp { get; set; }
    /// <summary>GFX pipeline with H.264/AVC444 (default true, like mstsc).</summary>
    public bool Gfx { get; set; } = true;
    /// <summary>GFX frame acknowledgement pacing (default 2, 0 disables).</summary>
    public int FrameAck { get; set; } = 2;
    /// <summary>"lan" | "internet" | "low" | "custom"; empty in legacy configs until normalized.</summary>
    public string QualityProfile { get; set; } = "";
    /// <summary>RDP color depth: 32 or 16 (default 32).</summary>
    public int ColorDepth { get; set; } = 32;
    /// <summary>"avc444" | "avc420" | "progressive" | "off" (default avc444).</summary>
    public string GfxMode { get; set; } = "avc444";
    public bool DisableWallpaper { get; set; }
    public bool DisableFullWindowDrag { get; set; }
    public bool DisableMenuAnims { get; set; }
    public bool DisableThemes { get; set; }
    public bool FontSmoothing { get; set; } = true;
    public bool DesktopComposition { get; set; } = true;
    /// <summary>Client render FPS cap (default 60).</summary>
    public int MaxFps { get; set; } = 60;
    /// <summary>"high" | "low" | "nearest" (default high).</summary>
    public string ScalingQuality { get; set; } = "high";
    /// <summary>"auto" — mirror the local monitor layout; "custom" — use CustomMonitors.</summary>
    public string MonitorsMode { get; set; } = "auto";
    /// <summary>Custom remote monitor rects, used when MonitorsMode == "custom".</summary>
    public List<MonitorLayout>? CustomMonitors { get; set; }

    /// <summary>Thin identification border drawn over the image (default: off).</summary>
    public bool BorderOverlay { get; set; }
    /// <summary>Border/watermark color, "#RRGGBB" or "#AARRGGBB" (default: red).</summary>
    public string BorderColor { get; set; } = "#FF3B30";
    /// <summary>Border thickness in px (default: 3, range 1..16).</summary>
    public int BorderThickness { get; set; } = 3;
    /// <summary>Watermark badge text in the header corner of the image; empty = off.</summary>
    public string WatermarkText { get; set; } = "";

    /// <summary>Last known monitor-window geometry, one entry per remote monitor.</summary>
    public List<WindowLayoutState>? WindowLayouts { get; set; }

    /// <summary>Fields written by other versions/clients; kept verbatim on save.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtraFields { get; set; }
}

/// <summary>config.json root: the saved machines + which one was used last.</summary>
public sealed class AppConfig
{
    public string LastConnection { get; set; } = "";
    /// <summary>Stable Id of the last used profile (survives renames).</summary>
    public string LastConnectionId { get; set; } = "";
    /// <summary>Global: connect to LastConnection on startup instead of opening the manager.</summary>
    public bool AutoConnectLast { get; set; }
    /// <summary>Global: show the debug preview window (thumbnail of the whole frame, Ctrl+Shift+F12).</summary>
    public bool DebugPreview { get; set; }
    /// <summary>Global: check GitHub for updates (Pro/VIP only); enabled by default.</summary>
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Global: auto-reconnect after an unexpected disconnect (Pro/VIP only); enabled by default.</summary>
    public bool AutoReconnect { get; set; } = true;
    /// <summary>Global: auto-reconnect window in seconds (5..300, default 30).</summary>
    public int AutoReconnectSeconds { get; set; } = AutoReconnectPolicy.DefaultSeconds;
    /// <summary>Global UI language code (e.g. "en", "ru"); empty = system auto selection.</summary>
    public string Language { get; set; } = "";
    /// <summary>Global: ordered control-bar buttons with visibility (absent = defaults).</summary>
    public List<ControlBarButtonState>? ControlBarButtons { get; set; }
    /// <summary>Global: action id -> key gesture (absent = defaults from <see cref="HotkeyCatalog"/>).</summary>
    public Dictionary<string, string>? Hotkeys { get; set; }
    /// <summary>Master-password KDF parameters and verifier (no secrets).</summary>
    public VaultConfig? Vault { get; set; }
    public List<ConnectionProfile> Connections { get; set; } = new();

    /// <summary>Fields written by other versions/clients; kept verbatim on save.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtraFields { get; set; }
}

public static class ConfigLoader
{
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Derives a display name for a profile that has none.</summary>
    public static string DisplayName(ConnectionProfile profile) =>
        string.IsNullOrWhiteSpace(profile.Name)
            ? string.IsNullOrWhiteSpace(profile.Username)
                ? profile.Host
                : $"{profile.Username}@{profile.Host}"
            : profile.Name;

    /// <summary>Parses a saved control-bar side; unknown values fall back to the top.</summary>
    public static ControlBarSide ParsePanelSide(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "bottom" => ControlBarSide.Bottom,
        "left" => ControlBarSide.Left,
        "right" => ControlBarSide.Right,
        _ => ControlBarSide.Top,
    };

    /// <summary>JSON value for a control-bar side.</summary>
    public static string ToConfigValue(ControlBarSide side) => side switch
    {
        ControlBarSide.Bottom => "bottom",
        ControlBarSide.Left => "left",
        ControlBarSide.Right => "right",
        _ => "top",
    };

    /// <summary>Clamps the control-bar position along its side to 0..1.</summary>
    public static double NormalizePanelOffset(double offset) =>
        double.IsFinite(offset) ? Math.Clamp(offset, 0d, 1d) : 0.5d;

    private static void NormalizeWindowLayouts(ConnectionProfile profile)
    {
        if (profile.WindowLayouts is null)
            return;
        foreach (var layout in profile.WindowLayouts)
        {
            layout.PanelSide = ToConfigValue(ParsePanelSide(layout.PanelSide));
            layout.PanelOffset = NormalizePanelOffset(layout.PanelOffset);
        }
    }

    /// <summary>Inserts/replaces the profile in the root list; optionally marks it last-used.</summary>
    public static void Upsert(AppConfig root, ConnectionProfile profile, bool makeLast = true)
    {
        if (string.IsNullOrWhiteSpace(profile.Id))
            profile.Id = Guid.NewGuid().ToString("N");
        profile.Name = string.IsNullOrWhiteSpace(profile.Name) ? DisplayName(profile) : profile.Name.Trim();
        var index = root.Connections.FindIndex(c =>
            string.Equals(c.Id, profile.Id, StringComparison.Ordinal));
        if (index >= 0)
            root.Connections[index] = profile;
        else
            root.Connections.Add(profile);
        if (makeLast)
        {
            root.LastConnection = profile.Name;
            root.LastConnectionId = profile.Id;
        }
    }

    /// <summary>"#RRGGBB" / "#AARRGGBB" / named color; falls back on parse errors.</summary>
    public static RgbColor ParseColor(string? text, RgbColor fallback) => RgbColor.Parse(text, fallback);

    public static (AppConfig root, ConnectionProfile? selected, List<MonitorLayout> monitors) Load(
        string path, IReadOnlyList<MonitorLayout>? localMonitors = null)
    {
        var root = new AppConfig();
        var raw = "";
        if (File.Exists(path))
        {
            try { raw = File.ReadAllText(path); } catch { /* unreadable: defaults */ }
        }

        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                root = JsonSerializer.Deserialize<AppConfig>(raw, ReadOptions) ?? new AppConfig();
                root.Connections ??= new List<ConnectionProfile>();
            }
            catch
            {
                // malformed config: keep defaults, never crash the app
                root = new AppConfig();
            }
        }

        // legacy flat config (pre-manager versions kept the single machine at
        // the root level): migrate it into a named profile
        if (root.Connections.Count == 0)
        {
            var legacy = TryReadLegacy(raw);
            if (legacy is not null)
                root.Connections.Add(legacy);
        }

        // pre-quality configs: derive gfxMode/qualityProfile from the old gfx switch
        foreach (var profile in root.Connections)
            QualityPresets.Normalize(profile);

        // control-bar placement: old configs default to the top-center dock
        foreach (var profile in root.Connections)
            NormalizeWindowLayouts(profile);

        // global control-bar buttons: fill defaults, drop unknown/duplicates, force mandatory
        root.ControlBarButtons = ControlBarButtonCatalog.Normalize(root.ControlBarButtons);

        // global hotkeys: known actions only, defaults for invalid or missing gestures
        root.Hotkeys = HotkeyCatalog.Normalize(root.Hotkeys);

        // auto-reconnect window: clamp legacy or hand-edited values to the supported range
        root.AutoReconnectSeconds = AutoReconnectPolicy.NormalizeSeconds(root.AutoReconnectSeconds);

        // stable ids: legacy configs get one, duplicate ids are regenerated
        var usedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var profile in root.Connections)
        {
            while (string.IsNullOrWhiteSpace(profile.Id) || !usedIds.Add(profile.Id))
                profile.Id = Guid.NewGuid().ToString("N");
        }

        foreach (var profile in root.Connections)
        {
            if (string.IsNullOrEmpty(profile.LegacyPassword))
                profile.LegacyPassword = null;
            else
                profile.Password = profile.LegacyPassword;
        }

        var selected = root.Connections.FirstOrDefault(c =>
                           !string.IsNullOrEmpty(root.LastConnectionId) &&
                           string.Equals(c.Id, root.LastConnectionId, StringComparison.Ordinal))
                       ?? root.Connections.FirstOrDefault(c =>
                           string.Equals(c.Name, root.LastConnection, StringComparison.OrdinalIgnoreCase))
                       ?? root.Connections.FirstOrDefault();

        if (selected is not null)
        {
            root.LastConnectionId = selected.Id;
            root.LastConnection = selected.Name;
        }

        return (root, selected, ResolveLayout(selected, localMonitors));
    }

    public static void Save(string path, AppConfig root)
    {
        root.ControlBarButtons = ControlBarButtonCatalog.Normalize(root.ControlBarButtons);
        root.Hotkeys = HotkeyCatalog.Normalize(root.Hotkeys);
        root.AutoReconnectSeconds = AutoReconnectPolicy.NormalizeSeconds(root.AutoReconnectSeconds);
        SyncVault(root);
        var json = JsonSerializer.Serialize(root, WriteOptions);
        File.WriteAllText(path, json);
    }

    /// <summary>Synchronizes in-memory passwords with the AES-GCM vault.</summary>
    private static void SyncVault(AppConfig root)
    {
        foreach (var profile in root.Connections)
        {
            try
            {
                if (!profile.SavePassword)
                {
                    profile.PasswordEncrypted = "";
                    profile.LegacyPassword = null;
                    profile.PasswordDirty = false;
                    continue;
                }

                if (!VaultSession.IsUnlocked)
                    continue; // never write plaintext; keep the existing blob until unlock

                var key = VaultSession.Key;

                if (profile.PasswordDirty)
                {
                    // An empty runtime password can simply mean the vault was
                    // locked when the profile was edited (the password was
                    // never decrypted), not that the user wants to forget it.
                    // Keep the existing blob; unchecking "save password" is the
                    // explicit way to remove a stored password.
                    if (!string.IsNullOrEmpty(profile.Password))
                        profile.PasswordEncrypted = VaultService.Encrypt(key, profile.Password);
                    profile.PasswordDirty = false;
                    profile.LegacyPassword = null;
                }
                else if (!string.IsNullOrEmpty(profile.LegacyPassword))
                {
                    if (!string.IsNullOrEmpty(profile.Password))
                        profile.PasswordEncrypted = VaultService.Encrypt(key, profile.Password);
                    profile.LegacyPassword = null;
                }
                else if (string.IsNullOrEmpty(profile.PasswordEncrypted) &&
                         !string.IsNullOrEmpty(profile.Password))
                {
                    profile.PasswordEncrypted = VaultService.Encrypt(key, profile.Password);
                }
            }
            catch (Exception ex)
            {
                Log.WriteRaw("WARN", $"password encryption failed for '{profile.Name}': {ex.Message}");
            }
        }
    }

    // ------------------------------------------------------------------
    // legacy migration

    /// <summary>Old flat schema with all fields on the root level.</summary>
    private sealed class LegacyFlatConfig
    {
        public string? Host { get; set; }
        public int Port { get; set; } = 3389;
        public string? Username { get; set; }
        public string? Password { get; set; }
        public string? Domain { get; set; }
        public string? LogLevel { get; set; }
        public bool? Audio { get; set; }
        public bool? Microphone { get; set; }
        public bool? Clipboard { get; set; }
        public bool? DebugDump { get; set; }
        public string? FitMode { get; set; }
        public bool? RemoteCursor { get; set; }
        public bool? Udp { get; set; }
        public bool? Gfx { get; set; }
        public int? FrameAck { get; set; }
        public string? MonitorsMode { get; set; }
        public List<MonitorLayout>? CustomMonitors { get; set; }
    }

    private static ConnectionProfile? TryReadLegacy(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        try
        {
            var flat = JsonSerializer.Deserialize<LegacyFlatConfig>(raw, ReadOptions);
            if (flat is null || string.IsNullOrWhiteSpace(flat.Host))
                return null;

            var profile = new ConnectionProfile
            {
                Name = string.IsNullOrWhiteSpace(flat.Username)
                    ? flat.Host!
                    : $"{flat.Username}@{flat.Host}",
                Host = flat.Host!,
                Port = flat.Port == 0 ? 3389 : flat.Port,
                Username = flat.Username ?? "",
                LegacyPassword = string.IsNullOrEmpty(flat.Password) ? null : flat.Password,
                Domain = flat.Domain ?? "",
                LogLevel = flat.LogLevel ?? "info",
                Audio = flat.Audio ?? true,
                Microphone = flat.Microphone ?? false,
                Clipboard = flat.Clipboard ?? true,
                DebugDump = flat.DebugDump ?? false,
                FitMode = flat.FitMode ?? "contain",
                RemoteCursor = flat.RemoteCursor ?? true,
                Udp = flat.Udp ?? false,
                Gfx = flat.Gfx ?? true,
                FrameAck = flat.FrameAck ?? 2,
                MonitorsMode = flat.MonitorsMode ?? "auto",
                CustomMonitors = flat.CustomMonitors is null
                    ? null
                    : NormalizeLayout(flat.CustomMonitors),
            };

            // migration of the even older "monitors": "auto" | [ {...} ] key
            MigrateLegacyMonitors(profile, raw);
            return profile;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Migration: older configs used "monitors": "auto" | [ {...} ].</summary>
    private static void MigrateLegacyMonitors(ConnectionProfile profile, string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (!doc.RootElement.TryGetProperty("monitors", out var mon))
                return;

            if (mon.ValueKind == JsonValueKind.String)
            {
                if (string.Equals(mon.GetString(), "auto", StringComparison.OrdinalIgnoreCase))
                    profile.MonitorsMode = "auto";
            }
            else if (mon.ValueKind == JsonValueKind.Array)
            {
                var list = new List<MonitorLayout>();
                foreach (var item in mon.EnumerateArray())
                {
                    var m = ParseMonitor(item);
                    if (m is not null)
                        list.Add(m);
                }
                if (list.Count > 0)
                {
                    profile.MonitorsMode = "custom";
                    profile.CustomMonitors = NormalizeLayout(list);
                }
            }
        }
        catch
        {
            // ignore malformed legacy fields
        }
    }

    private static MonitorLayout? ParseMonitor(JsonElement item)
    {
        if (!item.TryGetProperty("width", out var w) || !item.TryGetProperty("height", out var h))
            return null;

        var width = w.GetInt32();
        var height = h.GetInt32();
        if (width <= 0 || height <= 0)
            return null;

        return new MonitorLayout
        {
            X = item.TryGetProperty("x", out var x) ? x.GetInt32() : 0,
            Y = item.TryGetProperty("y", out var y) ? y.GetInt32() : 0,
            Width = width,
            Height = height,
            Primary = item.TryGetProperty("primary", out var p) && p.GetBoolean(),
        };
    }

    // ------------------------------------------------------------------

    public static List<MonitorLayout> ResolveLayout(ConnectionProfile? cfg,
                                                    IReadOnlyList<MonitorLayout>? localMonitors = null)
    {
        if (cfg is not null
            && string.Equals(cfg.MonitorsMode, "custom", StringComparison.OrdinalIgnoreCase)
            && cfg.CustomMonitors is { Count: > 0 })
        {
            var list = NormalizeLayout(cfg.CustomMonitors);
            if (list.Count > 0)
                return list;
        }

        // auto: mirror the local monitors (clamped to the engine 16-monitor limit)
        var result = localMonitors is { Count: > 0 }
            ? NormalizeLayout(localMonitors)
            : new List<MonitorLayout>();
        if (result.Count == 0)
            result.Add(new MonitorLayout(0, 0, 1280, 720, true));
        return result;
    }

    /// <summary>
    /// True when applying <paramref name="updated"/> over <paramref name="current"/>
    /// requires a new RDP connection. Monitors, window geometry and purely
    /// client-side display options are excluded: they can be applied live.
    /// </summary>
    public static bool RequiresReconnect(ConnectionProfile? current, ConnectionProfile? updated)
    {
        if (current is null || updated is null)
            return true;

        return current.Host != updated.Host
               || current.Port != updated.Port
               || current.Username != updated.Username
               || current.Domain != updated.Domain
               || current.LogLevel != updated.LogLevel
               || current.Audio != updated.Audio
               || current.Microphone != updated.Microphone
               || current.Clipboard != updated.Clipboard
               || current.DebugDump != updated.DebugDump
               || current.Udp != updated.Udp
               || current.Gfx != updated.Gfx
               || current.FrameAck != updated.FrameAck
               || current.QualityProfile != updated.QualityProfile
               || current.ColorDepth != updated.ColorDepth
               || current.GfxMode != updated.GfxMode
               || current.DisableWallpaper != updated.DisableWallpaper
               || current.DisableFullWindowDrag != updated.DisableFullWindowDrag
               || current.DisableMenuAnims != updated.DisableMenuAnims
               || current.DisableThemes != updated.DisableThemes
               || current.FontSmoothing != updated.FontSmoothing
               || current.DesktopComposition != updated.DesktopComposition;
    }

    /// <summary>
    /// Normalizes a custom monitor layout: drops invalid sizes, caps at 16
    /// monitors and shifts the whole group so min(x) = min(y) = 0. If the
    /// monitors do not tile without gaps (FreeRDP rejects such layouts), the
    /// layout is packed into a gap-free grid. Sizes and the primary flag are
    /// preserved.
    /// </summary>
    public static List<MonitorLayout> NormalizeLayout(IEnumerable<MonitorLayout> monitors)
    {
        var list = monitors
            .Where(m => m.Width > 0 && m.Height > 0)
            .Take(16)
            .Select(m => new MonitorLayout(m.X, m.Y, m.Width, m.Height, m.Primary))
            .ToList();
        if (list.Count == 0)
            return list;

        var minX = list.Min(m => m.X);
        var minY = list.Min(m => m.Y);
        if (minX != 0 || minY != 0)
        {
            foreach (var m in list)
            {
                m.X -= minX;
                m.Y -= minY;
            }

            Log.WriteRaw("DEBUG", $"layout normalized: shift=({-minX},{-minY}), monitors={list.Count}");
            if (list.Min(m => m.X) != 0 || list.Min(m => m.Y) != 0)
                Log.WriteRaw("WARN", "layout normalization failed: min(x/y) != 0");
        }

        if (!LiveLayout.IsContiguous(list))
        {
            var packed = LiveLayout.Compact(list);
            Log.WriteRaw("WARN",
                $"layout has gaps or overlaps (monitors={list.Count}); packed into a contiguous grid");
            return packed;
        }

        return list;
    }
}
