using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using RabbitRDP.Controls;
using RabbitRDP.Localization;
using RabbitRDP.Licensing;
using Rdp.Shared;

namespace RabbitRDP;
/// <summary>
/// Connection manager: saved machine cards on the left, actions on the right.
/// Double-click connects (session wiring lands with the session port).
/// </summary>
public sealed partial class ConnectionsWindow : Window
{
    private static ConnectionsWindow? _openInstance;

    private readonly AppController _controller;
    private readonly bool _startupMode;

    /// <summary>Startup mode: the machine the user chose (the caller starts it).</summary>
    public ConnectionProfile? Chosen { get; private set; }

    private static readonly Color[] AvatarColors =
    [
        Color.FromRgb(0x5E, 0x5C, 0xE6), Color.FromRgb(0x0A, 0x84, 0xFF),
        Color.FromRgb(0x30, 0xD1, 0x58), Color.FromRgb(0xFF, 0x9F, 0x0A),
        Color.FromRgb(0xBF, 0x5A, 0xF2), Color.FromRgb(0xFF, 0x37, 0x5F),
        Color.FromRgb(0x64, 0xD2, 0xFF), Color.FromRgb(0xFF, 0xD6, 0x0A),
    ];

    /// <summary>Parameterless constructor for the XAML runtime loader.</summary>
    public ConnectionsWindow()
        : this(new AppController(DefaultConfigPath())) { }

    public ConnectionsWindow(AppController controller, bool startupMode = false)
    {
        InitializeComponent();
        WindowFrameBehavior.Attach(this, Frame);

        _controller = controller;
        _startupMode = startupMode;
        _openInstance = this;
        Header.ShowSupportLinks = true;
        Header.ShowUpdateBadge = true;
        ApplyTexts();

        Closed += (_, _) =>
        {
            _controller.ProfilesChanged -= OnProfilesChanged;
            LicenseRuntime.Changed -= OnLicenseChanged;
            Loc.LanguageChanged -= OnLanguageChanged;
            if (ReferenceEquals(_openInstance, this))
                _openInstance = null;
        };
        _controller.ProfilesChanged += OnProfilesChanged;
        LicenseRuntime.Changed += OnLicenseChanged;
        Loc.LanguageChanged += OnLanguageChanged;

        RefreshList();
        RefreshLicense();
    }

    private static string DefaultConfigPath() => AppPaths.ResolveConfigPath();

    private static string AppVersion()
    {
        var version = typeof(ConnectionsWindow).Assembly.GetName().Version;
        if (version is null)
            return "—";
        return version.Build >= 0
            ? $"{version.Major}.{version.Minor}.{version.Build}"
            : $"{version.Major}.{version.Minor}";
    }

    public static void ShowSingle(AppController controller)
    {
        if (_openInstance is not null)
        {
            if (!_openInstance.IsVisible)
                _openInstance.Show();
            if (_openInstance.WindowState == WindowState.Minimized)
                _openInstance.WindowState = WindowState.Normal;
            _openInstance.Activate();
            return;
        }

        _openInstance = new ConnectionsWindow(controller);
        _openInstance.Show();
        _openInstance.Activate();
    }

    private void OnProfilesChanged() => Dispatcher.UIThread.Post(RefreshList);

    private void OnLicenseChanged() => Dispatcher.UIThread.Post(RefreshLicense);

    private void OnLanguageChanged() => Dispatcher.UIThread.Post(() =>
    {
        ApplyTexts();
        RefreshLicense();
        RefreshList();
        Header.RefreshUpdateBadge();
    });

    private void ApplyTexts()
    {
        VersionText.Text = Loc.F("Версия {0}", AppVersion());
        Header.Subtitle = _startupMode
            ? Loc.T("Выберите машину — приложение подключится к ней")
            : Loc.F("Активная: {0}", ConfigLoader.DisplayName(_controller.Config));
        HintText.Text = _startupMode
            ? Loc.T("Это стартовое окно: выберите машину и нажмите «Подключиться».")
            : Loc.T("Машины хранятся в config.json со своими настройками мониторов, звука и рамки.");
    }

    private void RefreshLicense()
    {
        var state = LicenseRuntime.State;
        var cosmetics = LicenseCosmeticsProvider.For(state);

        LicenseStatusText.Text = state.Mode switch
        {
            LicenseMode.Pro => Loc.T("Pro · ключ активен"),
            LicenseMode.Vip => Loc.T("VIP · ключ активен"),
            _ => Loc.T("Free · все функции доступны"),
        };
        LicenseStatusText.Foreground = cosmetics.HasBadge
            ? new SolidColorBrush(ParseAccent(cosmetics.Accent))
            : new SolidColorBrush(Color.Parse("#ECECEF"));
        LicenseHintText.Text = state.Mode switch
        {
            LicenseMode.Pro => Loc.T("Спасибо за поддержку проекта!"),
            LicenseMode.Vip => Loc.T("Спасибо! Ранние сборки и приоритетная поддержка."),
            _ => Loc.T("Free бесплатен. Pro и VIP — по желанию."),
        };
    }

    private static Color ParseAccent(string hex)
    {
        var color = RgbColor.Parse(hex, RgbColor.FromArgb(0xFF46E36B));
        return Color.FromArgb(color.A, color.R, color.G, color.B);
    }

    private void LicenseCard_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            SupportLinks.Open(SupportLinks.Pricing);
    }

    private List<ConnectionProfile> Profiles => _controller.Root.Connections;

    private void RefreshList()
    {
        var selectedId = SelectedProfile()?.Id;
        var activeId = _controller.Config.Id;

        var rows = Profiles.Select(BuildRow).ToList();
        List.ItemsSource = rows;
        EmptyText.IsVisible = rows.Count == 0;

        var active = rows.FirstOrDefault(r => IsSameId(r.Profile.Id, activeId))
                     ?? rows.FirstOrDefault(r => IsSameId(r.Profile.Id, selectedId))
                     ?? rows.FirstOrDefault();
        if (active is not null)
            List.SelectedItem = active;

        UpdateButtons();
    }

    private ConnectionRow BuildRow(ConnectionProfile profile)
    {
        var displayName = ConfigLoader.DisplayName(profile);
        var host = string.IsNullOrWhiteSpace(profile.Host)
            ? Loc.T("сервер не задан")
            : $"{profile.Host}:{profile.Port}";
        var monitors = string.Equals(profile.MonitorsMode, "custom", StringComparison.OrdinalIgnoreCase)
            ? Loc.F("своя раскладка ({0})", profile.CustomMonitors?.Count ?? 0)
            : Loc.T("зеркало локальных");
        var quality = QualityLabels.DisplayName(profile.QualityProfile);
        var user = string.IsNullOrWhiteSpace(profile.Username)
            ? ""
            : string.IsNullOrWhiteSpace(profile.Domain)
                ? profile.Username
                : $"{profile.Domain}\\{profile.Username}";

        return new ConnectionRow
        {
            Profile = profile,
            Name = displayName,
            Details = $"{host}  ·  {monitors}  ·  {quality}",
            User = user,
            Initial = InitialOf(displayName),
            AvatarBrush = AvatarOf(displayName),
            IsActive = IsSameId(profile.Id, _controller.Config.Id),
        };
    }

    private static bool IsSameId(string? first, string? second) =>
        !string.IsNullOrWhiteSpace(first) && string.Equals(first, second, StringComparison.Ordinal);

    private static string InitialOf(string name)
    {
        var trimmed = name.Trim();
        return trimmed.Length == 0 ? "?" : trimmed[..1].ToUpperInvariant();
    }

    private static IBrush AvatarOf(string name)
    {
        var hash = name.Aggregate(0, (acc, ch) => unchecked(acc * 31 + ch));
        var index = (hash & 0x7FFFFFFF) % AvatarColors.Length;
        return new SolidColorBrush(AvatarColors[index]);
    }

    private void UpdateButtons()
    {
        var has = SelectedProfile() is not null;
        ConnectButton.IsEnabled = has;
        EditButton.IsEnabled = has;
        DuplicateButton.IsEnabled = has;
        SettingsButton.IsEnabled = has;
        DeleteButton.IsEnabled = has;
    }

    private ConnectionProfile? SelectedProfile() => (List.SelectedItem as ConnectionRow)?.Profile;

    private void List_SelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateButtons();

    private async void List_DoubleTapped(object? sender, TappedEventArgs e) =>
        await ConnectSelectedAsync();

    private async void Connect_Click(object? sender, RoutedEventArgs e) =>
        await ConnectSelectedAsync();

    private async Task ConnectSelectedAsync()
    {
        var profile = SelectedProfile();
        if (profile is null)
            return;

        if (string.IsNullOrWhiteSpace(profile.Host))
        {
            await MessageWindow.InfoAsync(this, "RabbitRDP",
                Loc.T("У машины не задан сервер — сначала «Изменить»."));
            return;
        }

        Log.WriteRaw("INFO", $"manager: connect requested for '{ConfigLoader.DisplayName(profile)}'");

        if (profile.SavePassword && string.IsNullOrEmpty(profile.Password) &&
            (!string.IsNullOrEmpty(profile.PasswordEncrypted) ||
             !string.IsNullOrEmpty(profile.LegacyPassword)))
        {
            if (!await _controller.EnsureVaultUnlockedAsync(this))
            {
                await MessageWindow.InfoAsync(this, "RabbitRDP",
                    Loc.T("Пароль недоступен без мастер-пароля."));
                return;
            }
        }

        if (_startupMode)
        {
            Chosen = profile;
            Close(true);
            return;
        }

        _controller.SetActive(profile);
        Close();
        _controller.Connect(profile);
    }

    private async void Add_Click(object? sender, RoutedEventArgs e) =>
        await EditProfileAsync(null);

    private async void Edit_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedProfile() is { } profile)
            await EditProfileAsync(profile);
    }

    private async Task EditProfileAsync(ConnectionProfile? profile)
    {
        var isNew = profile is null;
        profile ??= new ConnectionProfile();

        if (!await ProfileEditWindow.EditAsync(this, profile, isNew))
            return;

        if (profile.SavePassword && profile.PasswordDirty &&
            !await _controller.EnsureVaultUnlockedAsync(this))
        {
            await MessageWindow.InfoAsync(this, "RabbitRDP",
                Loc.T("Пароль не сохранён: не введён мастер-пароль."));
        }

        if (isNew)
            Profiles.Add(profile);

        if (string.Equals(profile.Id, _controller.Config.Id, StringComparison.Ordinal))
        {
            _controller.SaveConfig();
        }
        else
        {
            _controller.SaveRoot();
            _controller.NotifyProfilesChanged();
        }

        Log.WriteRaw("INFO",
            $"manager: {(isNew ? "added" : "updated")} '{ConfigLoader.DisplayName(profile)}'");
        RefreshList();
        SelectProfile(profile);
    }

    private void Duplicate_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedProfile() is not { } profile)
            return;

        var copy = new ConnectionProfile
        {
            Name = ConfigLoader.DisplayName(profile) + Loc.T(" (копия)"),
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
            RemoteCursor = profile.RemoteCursor,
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
            WindowLayouts = profile.WindowLayouts is null
                ? null
                : new List<WindowLayoutState>(profile.WindowLayouts),
        };

        Profiles.Add(copy);
        _controller.SaveRoot();
        _controller.NotifyProfilesChanged();
        RefreshList();
        SelectProfile(copy);
    }

    private void SelectProfile(ConnectionProfile profile)
    {
        if (List.ItemsSource is not List<ConnectionRow> rows)
            return;

        var row = rows.FirstOrDefault(r => ReferenceEquals(r.Profile, profile));
        if (row is not null)
        {
            List.SelectedItem = row;
            List.ScrollIntoView(row);
        }
    }

    private async void Delete_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedProfile() is not { } profile)
            return;

        var name = ConfigLoader.DisplayName(profile);
        var confirmed = await MessageWindow.AskAsync(this, Loc.T("Удаление машины"),
            Loc.F("Удалить «{0}» из списка? Настройки этой машины будут потеряны.", name));

        if (!confirmed)
            return;

        Profiles.Remove(profile);
        _controller.SaveRoot();
        _controller.NotifyProfilesChanged();
        Log.WriteRaw("INFO", $"manager: removed '{name}'");
        RefreshList();
    }

    private async void Settings_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedProfile() is { } profile)
            SettingsWindow.ShowSingle(_controller, this, profile);
        else
            await MessageWindow.InfoAsync(this, "RabbitRDP", Loc.T("Сначала выберите машину."));
    }

    private async void Global_Click(object? sender, RoutedEventArgs e)
    {
        await GlobalSettingsWindow.ShowDialogAsync(_controller, this);
        RefreshList();
    }
}
