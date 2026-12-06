using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RabbitRDP.Licensing;

namespace RabbitRDP;

/// <summary>
/// Connection manager in the dark RabbitRDP style: saved machine cards on the
/// left, actions on the right. Double-click connects. In startup mode it runs
/// modally and hands the chosen machine back to the caller.
/// </summary>
internal sealed partial class ConnectionsWindow : Window
{
    private static ConnectionsWindow? _openInstance;

    private readonly WpfAppController _controller;
    private readonly bool _startupMode;

    /// <summary>Startup mode: the machine the user chose (the caller starts it).</summary>
    public ConnectionProfile? Chosen { get; private set; }

    private sealed class Row
    {
        public required ConnectionProfile Profile { get; init; }
        public required string Name { get; init; }
        public required string Details { get; init; }
        public required string User { get; init; }
        public required string Initial { get; init; }
        public required Brush AvatarBrush { get; init; }
        public required Visibility ActiveVisibility { get; init; }
        public required string ActiveLabel { get; init; }
    }

    private static readonly Color[] AvatarColors =
    [
        Color.FromRgb(0x5E, 0x5C, 0xE6), Color.FromRgb(0x0A, 0x84, 0xFF),
        Color.FromRgb(0x30, 0xD1, 0x58), Color.FromRgb(0xFF, 0x9F, 0x0A),
        Color.FromRgb(0xBF, 0x5A, 0xF2), Color.FromRgb(0xFF, 0x37, 0x5F),
        Color.FromRgb(0x64, 0xD2, 0xFF), Color.FromRgb(0xFF, 0xD6, 0x0A),
    ];

    private ConnectionsWindow(WpfAppController controller, bool startupMode)
    {
        InitializeComponent();
        _controller = controller;
        _startupMode = startupMode;
        Header.ShowSupportLinks = true;

        Loc.LanguageChanged += OnLanguageChanged;

        Closed += (_, _) =>
        {
            _controller.ProfilesChanged -= OnProfilesChanged;
            LicenseRuntime.Changed -= OnLicenseChanged;
            Loc.LanguageChanged -= OnLanguageChanged;
            _openInstance = null;
        };
        _controller.ProfilesChanged += OnProfilesChanged;
        LicenseRuntime.Changed += OnLicenseChanged;
        ApplyLocalizedTexts();
    }

    private void ApplyLocalizedTexts()
    {
        VersionText.Text = Loc.F("connections.version", AppVersion());
        Header.Subtitle = _startupMode
            ? Loc.T("connections.subtitleStartup")
            : Loc.F("connections.subtitleActive", ConfigLoader.DisplayName(_controller.Config));
        HintText.Text = _startupMode
            ? Loc.T("connections.hintStartup")
            : Loc.T("connections.hintRunning");
        RefreshList();
        RefreshLicense();
    }

    private void OnLanguageChanged()
    {
        if (Dispatcher.HasShutdownStarted)
            return;
        Dispatcher.BeginInvoke(new Action(ApplyLocalizedTexts));
    }

    private static string AppVersion()
    {
        var version = typeof(ConnectionsWindow).Assembly.GetName().Version;
        if (version is null)
            return "—";
        return version.Build >= 0
            ? $"{version.Major}.{version.Minor}.{version.Build}"
            : $"{version.Major}.{version.Minor}";
    }

    private void OnProfilesChanged()
    {
        if (Dispatcher.HasShutdownStarted)
            return;
        Dispatcher.BeginInvoke(new Action(RefreshList));
    }

    private void OnLicenseChanged()
    {
        if (Dispatcher.HasShutdownStarted)
            return;
        Dispatcher.BeginInvoke(new Action(RefreshLicense));
    }

    private void RefreshLicense()
    {
        var state = LicenseRuntime.State;
        var cosmetics = LicenseCosmeticsProvider.For(state);

        LicenseStatusText.Text = state.Mode switch
        {
            LicenseMode.Pro => Loc.T("license.status.proActive"),
            LicenseMode.Vip => Loc.T("license.status.vipActive"),
            _ => Loc.T("license.status.free"),
        };
        LicenseStatusText.Foreground = cosmetics.HasBadge
            ? new SolidColorBrush(ParseAccent(cosmetics.Accent))
            : (Brush)FindResource("Text");
        LicenseHintText.Text = state.Mode switch
        {
            LicenseMode.Pro => Loc.T("license.hint.pro"),
            LicenseMode.Vip => Loc.T("license.hint.vip"),
            _ => Loc.T("license.hint.free"),
        };
    }

    private static Color ParseAccent(string hex)
    {
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }
        catch
        {
            return Color.FromRgb(0x46, 0xE3, 0x6B);
        }
    }

    private void LicenseCard_Click(object sender, MouseButtonEventArgs e) =>
        SupportLinks.Open(SupportLinks.Pricing);

    /// <summary>Running-session mode: a normal, single-instance window.</summary>
    public static void ShowSingle(WpfAppController controller)
    {
        if (_openInstance is { IsVisible: true })
        {
            _openInstance.Activate();
            return;
        }
        _openInstance = new ConnectionsWindow(controller, startupMode: false);
        var owner = controller.Windows.FirstOrDefault(w => w.IsVisible);
        _openInstance.Owner = owner;
        if (owner is null)
            _openInstance.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _openInstance.Show();
        _openInstance.Activate();
    }

    /// <summary>Startup mode: modal; true when a machine was chosen.</summary>
    public static bool ShowStartup(WpfAppController controller, out ConnectionProfile? chosen)
    {
        var window = new ConnectionsWindow(controller, startupMode: true);
        _openInstance = window;
        var ok = window.ShowDialog() == true;
        chosen = window.Chosen;
        return ok && chosen is not null;
    }

    // ------------------------------------------------------------------

    private List<ConnectionProfile> Profiles => _controller.Root.Connections;

    private void RefreshList()
    {
        var selectedId = SelectedProfile()?.Id;
        var activeId = _controller.Config.Id;

        var rows = Profiles.Select(BuildRow).ToList();
        List.ItemsSource = rows;
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var active = rows.FirstOrDefault(r => IsSameId(r.Profile.Id, activeId))
                     ?? rows.FirstOrDefault(r => IsSameId(r.Profile.Id, selectedId))
                     ?? rows.FirstOrDefault();
        if (active is not null)
            List.SelectedItem = active;

        UpdateButtons();
    }

    private Row BuildRow(ConnectionProfile p)
    {
        var displayName = ConfigLoader.DisplayName(p);
        var host = string.IsNullOrWhiteSpace(p.Host) ? Loc.T("connections.hostNotSet") : $"{p.Host}:{p.Port}";
        var monitors = string.Equals(p.MonitorsMode, "custom", StringComparison.OrdinalIgnoreCase)
            ? Loc.F("connections.monitorsCustom", p.CustomMonitors?.Count ?? 0)
            : Loc.T("connections.monitorsAuto");
        var quality = QualityPresets.DisplayName(p.QualityProfile);
        var user = string.IsNullOrWhiteSpace(p.Username)
            ? ""
            : string.IsNullOrWhiteSpace(p.Domain)
                ? p.Username
                : $"{p.Domain}\\{p.Username}";

        return new Row
        {
            Profile = p,
            Name = displayName,
            Details = $"{host}  ·  {monitors}  ·  {quality}",
            User = user,
            Initial = InitialOf(displayName),
            AvatarBrush = AvatarOf(displayName),
            ActiveVisibility = IsActiveProfile(p) ? Visibility.Visible : Visibility.Collapsed,
            ActiveLabel = Loc.T("connections.activeBadge"),
        };
    }

    private bool IsActiveProfile(ConnectionProfile p)
    {
        if (!string.IsNullOrWhiteSpace(p.Id) && !string.IsNullOrWhiteSpace(_controller.Config.Id))
            return IsSameId(p.Id, _controller.Config.Id);
        return ReferenceEquals(p, _controller.Config);
    }

    private static bool IsSameId(string? first, string? second) =>
        !string.IsNullOrWhiteSpace(first) && string.Equals(first, second, StringComparison.Ordinal);

    private static string InitialOf(string name)
    {
        var trimmed = name.Trim();
        return trimmed.Length == 0 ? "?" : trimmed[..1].ToUpperInvariant();
    }

    private static Brush AvatarOf(string name)
    {
        var hash = name.Aggregate(0, (acc, ch) => unchecked(acc * 31 + ch));
        var color = AvatarColors[Math.Abs(hash % AvatarColors.Length)];
        return new SolidColorBrush(color);
    }

    private void UpdateButtons()
    {
        var has = SelectedProfile() is not null;
        ConnectButton.IsEnabled = has;
        EditButton.IsEnabled = has;
        DuplicateButton.IsEnabled = has;
        SettingsButton.IsEnabled = has;
        DeleteButton.IsEnabled = has && Profiles.Count > 0;
    }

    private ConnectionProfile? SelectedProfile() => (List.SelectedItem as Row)?.Profile;

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void List_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e) =>
        ConnectSelected();

    private void Connect_Click(object sender, RoutedEventArgs e) => ConnectSelected();

    private void ConnectSelected()
    {
        var profile = SelectedProfile();
        if (profile is null)
            return;
        if (string.IsNullOrWhiteSpace(profile.Host))
        {
            MessageWindow.Info(this, "RabbitRDP", Loc.T("connections.error.noHost"));
            return;
        }

        Log.WriteRaw("INFO", $"manager: connect requested for '{ConfigLoader.DisplayName(profile)}'");

        if (profile.SavePassword && string.IsNullOrEmpty(profile.Password) &&
            (!string.IsNullOrEmpty(profile.PasswordEncrypted) ||
             !string.IsNullOrEmpty(profile.LegacyPassword)))
        {
            if (!_controller.EnsureVaultUnlocked(this))
            {
                MessageWindow.Info(this, "RabbitRDP",
                    Loc.T("connections.error.passwordLocked"));
                return;
            }
        }

        if (_startupMode)
        {
            Chosen = profile;
            DialogResult = true;
            Close();
        }
        else
        {
            Close();
            _controller.Connect(profile);
        }
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile() is { } profile)
            EditProfile(profile);
    }

    private void Add_Click(object sender, RoutedEventArgs e) => EditProfile(null);

    private void Duplicate_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile() is not { } profile)
            return;
        var copy = new ConnectionProfile
        {
            Name = ConfigLoader.DisplayName(profile) + Loc.T("connections.copySuffix"),
            Host = profile.Host,
            Port = profile.Port,
            Username = profile.Username,
            Password = profile.Password,
            SavePassword = profile.SavePassword,
            PasswordDirty = true,
            PasswordEncrypted = profile.PasswordEncrypted,
            LegacyPassword = profile.LegacyPassword,
            Domain = profile.Domain,
            LogLevel = profile.LogLevel,
            Audio = profile.Audio,
            Microphone = profile.Microphone,
            Clipboard = profile.Clipboard,
            DebugDump = profile.DebugDump,
            FitMode = profile.FitMode,
            Udp = profile.Udp,
            Gfx = profile.Gfx,
            FrameAck = profile.FrameAck,
            QualityProfile = profile.QualityProfile,
            ColorDepth = profile.ColorDepth,
            GfxMode = profile.GfxMode,
            DisableWallpaper = profile.DisableWallpaper,
            DisableFullWindowDrag = profile.DisableFullWindowDrag,
            DisableMenuAnims = profile.DisableMenuAnims,
            DisableThemes = profile.DisableThemes,
            FontSmoothing = profile.FontSmoothing,
            DesktopComposition = profile.DesktopComposition,
            MaxFps = profile.MaxFps,
            ScalingQuality = profile.ScalingQuality,
            MonitorsMode = profile.MonitorsMode,
            CustomMonitors = profile.CustomMonitors is null
                ? null
                : ConfigLoader.NormalizeLayout(profile.CustomMonitors),
            BorderOverlay = profile.BorderOverlay,
            BorderColor = profile.BorderColor,
            BorderThickness = profile.BorderThickness,
            WatermarkText = profile.WatermarkText,
            WindowLayouts = profile.WindowLayouts is null ? null : new List<WindowLayoutState>(profile.WindowLayouts),
        };
        Profiles.Add(copy);
        _controller.SaveRoot();
        _controller.NotifyProfilesChanged();
        RefreshList();
        SelectProfile(copy);
    }

    private void SelectProfile(ConnectionProfile profile)
    {
        if (List.ItemsSource is not List<Row> rows)
            return;
        var row = rows.FirstOrDefault(r => ReferenceEquals(r.Profile, profile));
        if (row is not null)
        {
            List.SelectedItem = row;
            List.ScrollIntoView(row);
        }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile() is not { } profile)
            return;
        var name = ConfigLoader.DisplayName(profile);
        if (!MessageWindow.Ask(this, Loc.T("connections.deleteTitle"),
                Loc.F("connections.deleteMessage", name)))
            return;

        Profiles.Remove(profile);
        _controller.SaveRoot();
        _controller.NotifyProfilesChanged();
        Log.WriteRaw("INFO", $"manager: removed '{name}'");
        RefreshList();
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile() is not { } profile)
            return;
        SettingsWindow.ShowSingle(_controller, this, profile);
    }

    private void Global_Click(object sender, RoutedEventArgs e)
    {
        GlobalSettingsWindow.ShowDialog(_controller, this);
        RefreshList();
    }

    /// <summary>Adds a new machine or edits an existing one (null = create).</summary>
    private void EditProfile(ConnectionProfile? profile)
    {
        var isNew = profile is null;
        profile ??= new ConnectionProfile();
        if (!ProfileEditWindow.Edit(this, profile, isNew))
            return; // cancelled

        if (profile.SavePassword && profile.PasswordDirty &&
            !_controller.EnsureVaultUnlocked(this))
        {
            MessageWindow.Info(this, "RabbitRDP",
                Loc.T("connections.error.passwordNotSaved"));
        }

        if (isNew)
            Profiles.Add(profile);

        if (string.Equals(profile.Id, _controller.Config.Id, StringComparison.Ordinal))
        {
            // renaming the active machine also updates lastConnection/lastConnectionId
            _controller.SaveConfig();
        }
        else
        {
            _controller.SaveRoot();
            _controller.NotifyProfilesChanged();
        }
        Log.WriteRaw("INFO", $"manager: {(isNew ? "added" : "updated")} '{ConfigLoader.DisplayName(profile)}'");
        RefreshList();
        SelectProfile(profile);
    }
}
