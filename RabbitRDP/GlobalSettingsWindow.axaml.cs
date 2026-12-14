using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using RabbitRDP.Controls;
using RabbitRDP.Licensing;
using RabbitRDP.Localization;
using Rdp.Shared;

namespace RabbitRDP;

/// <summary>Application-wide options: auto-connect, debug preview, control-bar buttons.</summary>
public sealed partial class GlobalSettingsWindow : Window
{
    private readonly AppController _controller;
    private readonly List<ControlBarButtonState> _buttons;
    private readonly Dictionary<string, string> _hotkeys;
    private string? _capturingHotkey;

    /// <summary>Parameterless constructor for the XAML runtime loader.</summary>
    public GlobalSettingsWindow()
        : this(new AppController(AppPaths.ResolveConfigPath())) { }

    public GlobalSettingsWindow(AppController controller)
    {
        InitializeComponent();
        WindowFrameBehavior.Attach(this, Frame);

        _controller = controller;
        AutoConnectCheck.IsChecked = controller.Root.AutoConnectLast;
        DebugPreviewCheck.IsChecked = controller.Root.DebugPreview;
        AutoUpdateCheck.IsChecked = controller.Root.AutoUpdate;
        var paid = LicenseRuntime.State.IsPaid;
        AutoUpdateCard.IsVisible = paid;
        AutoUpdateHint.IsVisible = paid;
        AutoReconnectCard.IsVisible = paid;
        AutoReconnectHint.IsVisible = paid;
        AutoReconnectCheck.IsChecked = controller.Root.AutoReconnect;
        AutoReconnectSecondsBox.Text = AutoReconnectPolicy
            .NormalizeSeconds(controller.Root.AutoReconnectSeconds)
            .ToString(CultureInfo.InvariantCulture);
        AutoReconnectSecondsBox.IsEnabled = AutoReconnectCheck.IsChecked == true;
        AutoReconnectCheck.IsCheckedChanged += (_, _) =>
            AutoReconnectSecondsBox.IsEnabled = AutoReconnectCheck.IsChecked == true;
        BuildLanguageOptions(controller.Root.Language);
        _buttons = ControlBarButtonCatalog.Normalize(controller.Root.ControlBarButtons);
        _hotkeys = HotkeyCatalog.Normalize(controller.Root.Hotkeys);
        BuildButtonRows();
        BuildHotkeyRows();
        SelectTab(GeneralTabButton);
        Closed += (_, _) => Platform.GlobalKeyboardHook.SetGlobalHotkeySuspended(false);
    }

    public static async Task ShowDialogAsync(AppController controller, Window? owner)
    {
        var window = new GlobalSettingsWindow(controller);
        var target = owner ??
                     (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)
                     ?.MainWindow;
        if (target is null)
        {
            window.Show();
            return;
        }

        await window.ShowDialog(target);
    }

    private void BuildLanguageOptions(string? configured)
    {
        LanguageCombo.Items.Clear();
        LanguageCombo.Items.Add(new LanguageOption("", Loc.T("Системный (авто)")));
        foreach (var language in Loc.AvailableLanguages)
            LanguageCombo.Items.Add(new LanguageOption(language.Code, language.Name));

        var selected = string.IsNullOrWhiteSpace(configured) ? 0 : -1;
        if (selected < 0)
        {
            for (var i = 1; i < LanguageCombo.ItemCount; i++)
            {
                if (LanguageCombo.Items[i] is LanguageOption option &&
                    string.Equals(option.Code, configured, StringComparison.OrdinalIgnoreCase))
                {
                    selected = i;
                    break;
                }
            }
        }

        LanguageCombo.SelectedIndex = selected < 0 ? 0 : selected;
    }

    private sealed record LanguageOption(string Code, string Label)
    {
        public override string ToString() => Label;
    }

    private static ControlTheme GetTheme(string key)    {
        if (Application.Current is { } app &&
            app.TryFindResource(key, out var value) && value is ControlTheme theme)
            return theme;
        throw new InvalidOperationException($"theme '{key}' not found");
    }

    private void BuildButtonRows()
    {
        ButtonsList.Children.Clear();

        for (var i = 0; i < _buttons.Count; i++)
        {
            var index = i;
            var state = _buttons[i];
            var definition = ControlBarButtonCatalog.Find(state.Id);
            if (definition is null)
                continue;

            var row = new Border
            {
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(4, 2, 4, 2),
                Margin = new Thickness(0, 1, 0, 1),
            };

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
            };

            grid.Children.Add(new TextBlock
            {
                Text = "≡",
                FontSize = 14,
                Foreground = new SolidColorBrush(Color.Parse("#94949F")),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
            });

            var check = new CheckBox
            {
                Theme = GetTheme("DarkCheckBox"),
                Content = ControlBarLabels.Label(definition.Id),
                IsChecked = state.Visible || definition.AlwaysVisible,
                IsEnabled = !definition.AlwaysVisible,
                VerticalAlignment = VerticalAlignment.Center,
            };
            check.IsCheckedChanged += (_, _) =>
            {
                if (!definition.AlwaysVisible)
                    state.Visible = check.IsChecked == true;
            };
            Grid.SetColumn(check, 1);
            grid.Children.Add(check);

            var up = SmallButton("↑", index > 0);
            up.Click += (_, _) => MoveButton(index, -1);
            Grid.SetColumn(up, 2);
            grid.Children.Add(up);

            var down = SmallButton("↓", index < _buttons.Count - 1);
            down.Click += (_, _) => MoveButton(index, 1);
            Grid.SetColumn(down, 3);
            grid.Children.Add(down);

            row.Child = grid;
            ButtonsList.Children.Add(row);
        }
    }

    private static Button SmallButton(string glyph, bool enabled) =>
        new()
        {
            Content = glyph,
            Width = 30,
            Height = 26,
            Margin = new Thickness(4, 0, 0, 0),
            Padding = new Thickness(0),
            FontSize = 11,
            Focusable = false,
            IsEnabled = enabled,
            Theme = GetTheme("SecondaryButton"),
        };

    private void MoveButton(int index, int delta)
    {
        var target = index + delta;
        if (target < 0 || target >= _buttons.Count)
            return;

        (_buttons[index], _buttons[target]) = (_buttons[target], _buttons[index]);
        BuildButtonRows();
    }

    // ------------------------------------------------------------------
    // tabs

    private void GeneralTab_Click(object? sender, RoutedEventArgs e) => SelectTab(GeneralTabButton);

    private void ButtonsTab_Click(object? sender, RoutedEventArgs e) => SelectTab(ButtonsTabButton);

    private void HotkeysTab_Click(object? sender, RoutedEventArgs e) => SelectTab(HotkeysTabButton);

    private void SelectTab(Button active)
    {
        var tabs = new (Button Button, ScrollViewer Panel)[]
        {
            (GeneralTabButton, GeneralPanel),
            (ButtonsTabButton, ButtonsPanel),
            (HotkeysTabButton, HotkeysPanel),
        };

        foreach (var (button, panel) in tabs)
        {
            var isActive = ReferenceEquals(button, active);
            panel.IsVisible = isActive;
            button.Theme = GetTheme(isActive ? "SecondaryButton" : "GhostButton");
            button.Foreground = GetBrush(isActive ? "AccentText" : "Muted");
            button.Background = isActive ? GetBrush("Accent") : Brushes.Transparent;
        }
    }

    // ------------------------------------------------------------------
    // hotkeys

    private void BuildHotkeyRows()
    {
        Platform.GlobalKeyboardHook.SetGlobalHotkeySuspended(_capturingHotkey is not null);
        HotkeysList.Children.Clear();
        SetHotkeyStatus("");

        foreach (var definition in HotkeyCatalog.All)
        {
            var actionId = definition.Id;
            var capturing = string.Equals(_capturingHotkey, actionId, StringComparison.OrdinalIgnoreCase);

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"),
                Margin = new Thickness(0, 1, 0, 1),
            };

            var label = new TextBlock
            {
                Text = HotkeyLabel(actionId),
                Foreground = GetBrush("Text"),
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);

            var gestureBorder = new Border
            {
                Background = GetBrush("Surface2"),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = capturing
                        ? Loc.T("Нажмите комбинацию…")
                        : _hotkeys.TryGetValue(actionId, out var value) ? value : definition.Default,
                    Foreground = GetBrush(capturing ? "Accent" : "Text"),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 12,
                },
            };
            Grid.SetColumn(gestureBorder, 1);
            grid.Children.Add(gestureBorder);

            var change = TextButton(capturing ? Loc.T("Отмена") : Loc.T("Изменить"));
            change.Click += (_, _) =>
            {
                _capturingHotkey = capturing ? null : actionId;
                BuildHotkeyRows();
                Focus();
            };
            Grid.SetColumn(change, 2);
            grid.Children.Add(change);

            var reset = TextButton(Loc.T("Сбросить"), secondary: false);
            reset.IsEnabled = !capturing;
            reset.Click += (_, _) =>
            {
                _hotkeys[actionId] = definition.Default;
                if (string.Equals(_capturingHotkey, actionId, StringComparison.OrdinalIgnoreCase))
                    _capturingHotkey = null;
                BuildHotkeyRows();
            };
            Grid.SetColumn(reset, 3);
            grid.Children.Add(reset);

            HotkeysList.Children.Add(grid);
        }
    }

    private static string HotkeyLabel(string actionId) => actionId switch
    {
        HotkeyCatalog.ToggleControlBar => Loc.T("Панель управления"),
        HotkeyCatalog.ToggleFullscreen => Loc.T("Полный экран текущего окна"),
        HotkeyCatalog.MinimizeWindow => Loc.T("Свернуть текущее окно"),
        HotkeyCatalog.ShowWindowSwitcher => Loc.T("Переключатель окон"),
        HotkeyCatalog.ToggleDebugPreview => Loc.T("Окно отладки"),
        _ => actionId,
    };

    private static Button TextButton(string text, bool secondary = true) =>
        new()
        {
            Content = text,
            Height = 26,
            MinWidth = 30,
            Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(6, 0, 0, 0),
            FontSize = 11.5,
            Focusable = false,
            Theme = GetTheme(secondary ? "SecondaryButton" : "GhostButton"),
        };

    private void ResetHotkeys_Click(object? sender, RoutedEventArgs e)
    {
        var defaults = HotkeyCatalog.CreateDefaults();
        foreach (var pair in defaults)
            _hotkeys[pair.Key] = pair.Value;
        _capturingHotkey = null;
        BuildHotkeyRows();
    }

    private void SetHotkeyStatus(string text) => HotkeyStatus.Text = text;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_capturingHotkey is null)
        {
            base.OnKeyDown(e);
            return;
        }

        e.Handled = true;

        if (e.Key == Key.Escape)
        {
            _capturingHotkey = null;
            BuildHotkeyRows();
            return;
        }

        if (e.Key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;

        var gesture = new HotkeyGesture(
            e.KeyModifiers.HasFlag(KeyModifiers.Control),
            e.KeyModifiers.HasFlag(KeyModifiers.Alt),
            e.KeyModifiers.HasFlag(KeyModifiers.Shift),
            e.KeyModifiers.HasFlag(KeyModifiers.Meta),
            HotkeyKeyMap.FromKey(e.Key));

        if (!gesture.IsValid)
        {
            SetHotkeyStatus(Loc.T("Нужен модификатор (Ctrl, Alt, Shift или Win) и клавиша."));
            return;
        }

        var actionId = _capturingHotkey;
        var text = gesture.Format();
        var conflict = _hotkeys.FirstOrDefault(pair =>
            !string.Equals(pair.Key, actionId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(pair.Value, text, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrEmpty(conflict.Key))
        {
            SetHotkeyStatus(Loc.F("Комбинация уже используется: {0}", HotkeyLabel(conflict.Key)));
            return;
        }

        _hotkeys[actionId] = text;
        _capturingHotkey = null;
        BuildHotkeyRows();
    }

    private static IBrush GetBrush(string key) =>
        Application.Current?.FindResource(key) as IBrush ?? Brushes.Transparent;

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        _controller.Root.AutoConnectLast = AutoConnectCheck.IsChecked == true;
        _controller.Root.DebugPreview = DebugPreviewCheck.IsChecked == true;
        if (LicenseRuntime.State.IsPaid)
        {
            _controller.Root.AutoUpdate = AutoUpdateCheck.IsChecked == true;
            _controller.Root.AutoReconnect = AutoReconnectCheck.IsChecked == true;
            _controller.Root.AutoReconnectSeconds =
                int.TryParse(AutoReconnectSecondsBox.Text?.Trim(), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var seconds)
                    ? AutoReconnectPolicy.NormalizeSeconds(seconds)
                    : AutoReconnectPolicy.NormalizeSeconds(_controller.Root.AutoReconnectSeconds);
        }
        if (LanguageCombo.SelectedItem is LanguageOption language)
        {
            _controller.Root.Language = language.Code;
            Loc.SetLanguage(language.Code);
        }
        _controller.Root.ControlBarButtons = ControlBarButtonCatalog.Normalize(_buttons);
        _controller.Root.Hotkeys = HotkeyCatalog.Normalize(_hotkeys);
        _controller.SaveRoot();
        _controller.ApplyControlBarButtons();
        _controller.ApplyDebugPreview(_controller.Root.DebugPreview);
        UpdateRuntime.Refresh();

        Log.WriteRaw("INFO",
            $"global settings: autoConnectLast={_controller.Root.AutoConnectLast}, " +
            $"debugPreview={_controller.Root.DebugPreview}, " +
            $"autoReconnect={_controller.Root.AutoReconnect}, " +
            $"autoReconnectSeconds={_controller.Root.AutoReconnectSeconds}, " +
            $"controlBarButtons={_controller.Root.ControlBarButtons?.Count ?? 0}");

        Close(true);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
