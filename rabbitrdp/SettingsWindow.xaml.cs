using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace RabbitRDP;

/// <summary>
/// Settings dialog in the dark "RabbitRDP" style: sidebar sections, cards,
/// an interactive monitor layout canvas (drag / resize / magnetic snapping).
/// Connection/monitors/audio changes apply on reconnect; display options apply live.
/// </summary>
internal sealed partial class SettingsWindow : Window
{
    private const double LabelWidth = 188;

    private readonly WpfAppController _controller;
    private readonly ConnectionProfile _target;
    private static SettingsWindow? _openInstance;

    private readonly List<(ToggleButton Button, StackPanel Panel)> _sections = new();
    private int _currentSection;

    // connection
    private readonly TextBox _name = new();
    private readonly TextBox _host = new();
    private readonly TextBox _port = new() { Width = 90 };
    private readonly TextBox _domain = new();
    private readonly TextBox _user = new();
    private readonly PasswordBox _password = new();
    private readonly CheckBox _savePassword = new()
    {
        Content = Loc.T("settings.connection.savePassword"),
    };
    private bool _syncingPassword;
    private bool _passwordEdited;

    // monitors
    private readonly ObservableCollection<MonitorRow> _monitors = new();
    private readonly MonitorLayoutEditor _editor = new() { Height = 284, Margin = new Thickness(0, 6, 0, 10) };
    private readonly StackPanel _monitorToolbar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
    private readonly StackPanel _monitorFields = new() { Orientation = Orientation.Horizontal };
    private readonly TextBox _mx = new() { Width = 76 };
    private readonly TextBox _my = new() { Width = 76 };
    private readonly TextBox _mw = new() { Width = 84 };
    private readonly TextBox _mh = new() { Width = 84 };
    private readonly CheckBox _mPrimary = new() { Content = Loc.T("settings.monitors.primary"), VerticalAlignment = VerticalAlignment.Bottom };
    private ToggleButton _modeAutoPill = null!;
    private ToggleButton _modeCustomPill = null!;
    private bool _customMode;
    private List<MonitorRow>? _savedCustom;
    private bool _syncingFields;
    private bool _monitorGlueWired;

    // display
    private ToggleButton _fitContain = null!;
    private ToggleButton _fitStretch = null!;
    private readonly CheckBox _remoteCursor = new() { Content = Loc.T("settings.display.remoteCursor") };
    private readonly CheckBox _borderOverlay = new() { Content = Loc.T("settings.display.borderOverlay") };
    private readonly TextBox _borderColor = new() { Width = 110 };
    private readonly Border _colorSwatch = new()
    {
        Width = 44,
        Height = 26,
        Margin = new Thickness(8, 0, 8, 0),
        CornerRadius = new CornerRadius(5),
        BorderThickness = new Thickness(1),
        BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x45)),
        Background = Brushes.Red,
    };
    private readonly TextBox _borderThickness = new() { Width = 76 };
    private readonly TextBox _watermark = new() { Width = 260 };

    // audio / advanced
    private readonly CheckBox _audio = new() { Content = Loc.T("settings.audio.playback") };
    private readonly CheckBox _mic = new() { Content = Loc.T("settings.audio.microphone") };
    private readonly CheckBox _udp = new() { Content = Loc.T("settings.traffic.udp") };
    private readonly CheckBox _clipboard = new() { Content = Loc.T("settings.traffic.clipboard") };
    private readonly TextBox _frameAck = new() { Width = 76 };
    private readonly ToggleButton[] _logPills = new ToggleButton[5];
    private static readonly string[] LogLevels = ["trace", "debug", "info", "warn", "error"];

    // network quality
    private readonly ToggleButton[] _qualityPills = new ToggleButton[4];
    private readonly ToggleButton[] _depthPills = new ToggleButton[2];
    private readonly ToggleButton[] _gfxPills = new ToggleButton[4];
    private readonly ToggleButton[] _scalePills = new ToggleButton[3];
    private readonly CheckBox _noWallpaper = new() { Content = Loc.T("settings.reduce.wallpaper") };
    private readonly CheckBox _noDrag = new() { Content = Loc.T("settings.reduce.drag") };
    private readonly CheckBox _noAnims = new() { Content = Loc.T("settings.reduce.anims") };
    private readonly CheckBox _noThemes = new() { Content = Loc.T("settings.reduce.themes") };
    private readonly CheckBox _fontSmoothing = new() { Content = Loc.T("settings.reduce.fontSmoothing") };
    private readonly CheckBox _composition = new() { Content = Loc.T("settings.reduce.composition") };
    private readonly TextBox _maxFps = new() { Width = 76 };
    private string _qualityProfile = QualityPresets.Lan;
    private bool _syncingQuality;
    private bool _qualityEventsWired;

    public SettingsWindow(WpfAppController controller, ConnectionProfile target)
    {
        InitializeComponent();
        _controller = controller;
        _target = target;
        _password.PasswordChanged += (_, _) =>
        {
            if (!_syncingPassword)
                _passwordEdited = true;
        };
        Title = Loc.F("settings.windowTitleWithProfile", ConfigLoader.DisplayName(target));
        Header.Title = Loc.T("settings.header");
        Header.Subtitle = ConfigLoader.DisplayName(target);

        StyleInputs();
        BuildSections();
        WireQualityEvents();
        LoadValues();
        SelectSection(0);

        Loc.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) =>
        {
            Loc.LanguageChanged -= OnLanguageChanged;
            _openInstance = null;
        };
    }

    private void OnLanguageChanged()
    {
        if (Dispatcher.HasShutdownStarted)
            return;
        Dispatcher.BeginInvoke(new Action(Relocalize));
    }

    /// <summary>
    /// Rebuilds the code-generated settings UI after a live language change while
    /// keeping the current edits, selected section and monitor layout.
    /// </summary>
    private void Relocalize()
    {
        var section = _currentSection;
        var depth = SelectedPill(_depthPills);
        var gfx = SelectedPill(_gfxPills);
        var scale = SelectedPill(_scalePills);
        var fit = _fitStretch.IsChecked == true ? 1 : 0;
        var log = CheckedIndex(_logPills);

        UpdateControlTexts();
        DetachReusableControls();

        _sections.Clear();
        NavPanel.Children.Clear();
        ContentPanel.Children.Clear();
        _monitorToolbar.Children.Clear();
        _monitorFields.Children.Clear();

        BuildSections();
        WireQualityEvents();

        SyncQualityPills();
        SetPillGroup(_depthPills, depth);
        SetPillGroup(_gfxPills, gfx);
        SetPillGroup(_scalePills, scale);
        SetFit(fit);
        SetLogLevel(log < 0 ? 2 : log);
        _modeAutoPill.IsChecked = !_customMode;
        _modeCustomPill.IsChecked = _customMode;
        _editor.IsEnabled = _customMode;
        _monitorToolbar.IsEnabled = _customMode;
        _monitorFields.IsEnabled = _customMode;
        SyncMonitorFields();

        Title = Loc.F("settings.windowTitleWithProfile", ConfigLoader.DisplayName(_target));
        Header.Title = Loc.T("settings.header");
        SelectSection(section);
    }

    private void UpdateControlTexts()
    {
        _savePassword.Content = Loc.T("settings.connection.savePassword");
        _mPrimary.Content = Loc.T("settings.monitors.primary");
        _remoteCursor.Content = Loc.T("settings.display.remoteCursor");
        _borderOverlay.Content = Loc.T("settings.display.borderOverlay");
        _audio.Content = Loc.T("settings.audio.playback");
        _mic.Content = Loc.T("settings.audio.microphone");
        _udp.Content = Loc.T("settings.traffic.udp");
        _clipboard.Content = Loc.T("settings.traffic.clipboard");
        _noWallpaper.Content = Loc.T("settings.reduce.wallpaper");
        _noDrag.Content = Loc.T("settings.reduce.drag");
        _noAnims.Content = Loc.T("settings.reduce.anims");
        _noThemes.Content = Loc.T("settings.reduce.themes");
        _fontSmoothing.Content = Loc.T("settings.reduce.fontSmoothing");
        _composition.Content = Loc.T("settings.reduce.composition");
    }

    private void DetachReusableControls()
    {
        Detach(_name);
        Detach(_host);
        Detach(_port);
        Detach(_domain);
        Detach(_user);
        Detach(_password);
        Detach(_savePassword);
        Detach(_editor);
        Detach(_monitorToolbar);
        Detach(_monitorFields);
        Detach(_mx);
        Detach(_my);
        Detach(_mw);
        Detach(_mh);
        Detach(_mPrimary);
        Detach(_remoteCursor);
        Detach(_borderOverlay);
        Detach(_borderColor);
        Detach(_colorSwatch);
        Detach(_borderThickness);
        Detach(_watermark);
        Detach(_audio);
        Detach(_mic);
        Detach(_udp);
        Detach(_clipboard);
        Detach(_frameAck);
        Detach(_maxFps);
        Detach(_noWallpaper);
        Detach(_noDrag);
        Detach(_noAnims);
        Detach(_noThemes);
        Detach(_fontSmoothing);
        Detach(_composition);
    }

    private static void Detach(FrameworkElement element)
    {
        switch (element.Parent)
        {
            case Panel panel:
                panel.Children.Remove(element);
                break;
            case Decorator decorator:
                decorator.Child = null;
                break;
            case ContentControl content:
                content.Content = null;
                break;
        }
    }

    private static int CheckedIndex(ToggleButton[] group)
    {
        for (var i = 0; i < group.Length; i++)
        {
            if (group[i].IsChecked == true)
                return i;
        }
        return -1;
    }

    private bool IsTargetActive =>
        string.Equals(_target.Id, _controller.Config.Id, StringComparison.Ordinal);

    public static void ShowSingle(WpfAppController controller, Window? owner = null,
                                 ConnectionProfile? target = null)
    {
        target ??= controller.Config;
        if (_openInstance is { IsVisible: true })
        {
            if (string.Equals(_openInstance._target.Id, target.Id, StringComparison.Ordinal))
            {
                _openInstance.Activate();
                return;
            }
            _openInstance.Close();
        }
        _openInstance = new SettingsWindow(controller, target);
        var ownerWindow = owner ?? controller.Windows.FirstOrDefault(w => w.IsVisible);
        _openInstance.Owner = ownerWindow;
        _openInstance.WindowStartupLocation = ownerWindow is null
            ? WindowStartupLocation.CenterScreen
            : WindowStartupLocation.CenterOwner;
        _openInstance.Show();
        _openInstance.Activate();
    }

    private void StyleInputs()
    {
        foreach (var box in new[] { _name, _host, _port, _domain, _user, _mx, _my, _mw, _mh,
                                    _borderColor, _borderThickness, _watermark, _frameAck, _maxFps })
            box.Style = (Style)FindResource("DarkTextBox");
        _password.Style = (Style)FindResource("DarkPasswordBox");

        foreach (var check in new[] { _remoteCursor, _borderOverlay, _savePassword,
                                      _audio, _mic, _udp, _clipboard, _noWallpaper, _noDrag,
                                      _noAnims, _noThemes, _fontSmoothing, _composition, _mPrimary })
            check.Style = (Style)FindResource("DarkCheckBox");
    }

    // ------------------------------------------------------------------
    // layout skeleton

    private void BuildSections()
    {
        BuildConnectionSection(AddSection(Loc.T("settings.section.connection"), "\uE774"));
        BuildMonitorsSection(AddSection(Loc.T("settings.section.monitors"), "\uE7F4"));
        BuildDisplaySection(AddSection(Loc.T("settings.section.display"), "\uE790"));
        BuildQualitySection(AddSection(Loc.T("settings.section.quality"), "\uE968"));
        BuildAudioSection(AddSection(Loc.T("settings.section.audio"), "\uE767"));
        BuildAdvancedSection(AddSection(Loc.T("settings.section.advanced"), "\uE713"));
    }

    private StackPanel AddSection(string title, string glyph)
    {
        var panel = new StackPanel { Visibility = Visibility.Collapsed };
        ContentPanel.Children.Add(panel);

        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 13,
            Width = 26,
            VerticalAlignment = VerticalAlignment.Center,
        });
        content.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });

        var button = new ToggleButton
        {
            Style = (Style)FindResource("NavItem"),
            Content = content,
        };
        var index = _sections.Count;
        button.Click += (_, _) => SelectSection(index);
        button.Checked += (_, _) =>
        {
            if (_currentSection != index)
                SelectSection(index);
        };
        NavPanel.Children.Add(button);
        _sections.Add((button, panel));
        return panel;
    }

    private void SelectSection(int index)
    {
        if (index < 0 || index >= _sections.Count)
            return;
        _currentSection = index;
        for (var i = 0; i < _sections.Count; i++)
        {
            _sections[i].Button.IsChecked = i == index;
            _sections[i].Panel.Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        }
        ErrorText.Text = "";
        ContentScroll.ScrollToTop();
    }

    private static void SectionHeading(Panel parent, string title, string? subtitle = null)
    {
        parent.Children.Add(new TextBlock
        {
            Text = title,
            Foreground = new SolidColorBrush(Color.FromRgb(0xEC, 0xEC, 0xEF)),
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, subtitle is null ? 12 : 3),
        });
        if (subtitle is not null)
        {
            parent.Children.Add(new TextBlock
            {
                Text = subtitle,
                Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0x94, 0x9F)),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12),
            });
        }
    }

    private StackPanel Card(Panel parent, string title, string? subtitle = null)
    {
        var inner = new StackPanel();
        SectionHeading(inner, title, subtitle);
        var card = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x2B, 0x33)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x3D)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(15, 14, 15, 10),
            Margin = new Thickness(0, 0, 0, 12),
            Child = inner,
        };
        parent.Children.Add(card);
        return inner;
    }

    private static void AddField(Panel parent, string label, FrameworkElement input,
                                 double labelWidth = LabelWidth, double inputWidth = 0)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var text = new TextBlock
        {
            Text = label,
            Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0x94, 0x9F)),
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        Grid.SetColumn(text, 0);
        grid.Children.Add(text);

        input.VerticalAlignment = VerticalAlignment.Center;
        if (inputWidth > 0)
        {
            input.Width = inputWidth;
            input.HorizontalAlignment = HorizontalAlignment.Left;
        }
        Grid.SetColumn(input, 1);
        grid.Children.Add(input);
        parent.Children.Add(grid);
    }

    private static void AddHint(Panel parent, string text)
    {
        parent.Children.Add(new TextBlock
        {
            Text = text,
            Foreground = new SolidColorBrush(Color.FromRgb(0x7E, 0x7E, 0x8A)),
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 8),
        });
    }

    private void AddWide(Panel parent, FrameworkElement control)
    {
        control.Margin = new Thickness(0, 0, 0, 8);
        parent.Children.Add(control);
    }

    private ToggleButton Pill(string text, Action onChange)
    {
        var pill = new ToggleButton { Content = text, Style = (Style)FindResource("PillToggle") };
        pill.Click += (_, _) => onChange();
        return pill;
    }

    // ------------------------------------------------------------------
    // sections

    private void BuildConnectionSection(StackPanel panel)
    {
        var card = Card(panel, Loc.T("settings.connection.cardTitle"),
            Loc.T("settings.connection.cardSubtitle"));
        AddField(card, Loc.T("settings.field.name"), _name);
        AddField(card, Loc.T("settings.field.server"), _host);
        AddField(card, Loc.T("settings.field.port"), _port, inputWidth: 90);
        AddField(card, Loc.T("settings.field.domain"), _domain);
        AddField(card, Loc.T("settings.field.user"), _user);
        AddField(card, Loc.T("settings.field.password"), _password);
        AddWide(card, _savePassword);
        AddHint(card, Loc.T("settings.connection.hint"));
    }

    private void BuildMonitorsSection(StackPanel panel)
    {
        var card = Card(panel, Loc.T("settings.monitors.cardTitle"),
            Loc.T("settings.monitors.cardSubtitle"));

        var modes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        _modeAutoPill = Pill(Loc.T("settings.monitors.modeAuto"), () => SetMonitorMode(false, fromUi: true));
        _modeCustomPill = Pill(Loc.T("settings.monitors.modeCustom"), () => SetMonitorMode(true, fromUi: true));
        modes.Children.Add(_modeAutoPill);
        modes.Children.Add(_modeCustomPill);
        card.Children.Add(modes);

        card.Children.Add(_editor);

        var add = new Button { Content = "+", Style = (Style)FindResource("SecondaryButton"), Width = 36, Padding = new Thickness(0) };
        add.Click += (_, _) => AddMonitor();
        var del = new Button { Content = "−", Style = (Style)FindResource("SecondaryButton"), Width = 36, Padding = new Thickness(0), Margin = new Thickness(6, 0, 0, 0) };
        del.Click += (_, _) => RemoveMonitor();
        var copy = new Button { Content = Loc.T("settings.monitors.copyLocal"), Style = (Style)FindResource("GhostButton"), Margin = new Thickness(8, 0, 0, 0) };
        copy.Click += (_, _) => FillLocalMonitors();
        var hint = new TextBlock
        {
            Text = Loc.T("settings.monitors.doubleClickHint"),
            Foreground = new SolidColorBrush(Color.FromRgb(0x6E, 0x6E, 0x7A)),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        };
        _monitorToolbar.Children.Add(add);
        _monitorToolbar.Children.Add(del);
        _monitorToolbar.Children.Add(copy);
        _monitorToolbar.Children.Add(hint);
        card.Children.Add(_monitorToolbar);

        var fieldsCaption = new TextBlock
        {
            Text = Loc.T("settings.monitors.selectedScreen"),
            Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0x94, 0x9F)),
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 0, 8),
        };
        card.Children.Add(fieldsCaption);

        _monitorFields.Children.Add(LabeledBox("X", _mx));
        _monitorFields.Children.Add(LabeledBox("Y", _my));
        _monitorFields.Children.Add(LabeledBox(Loc.T("settings.monitors.width"), _mw));
        _monitorFields.Children.Add(LabeledBox(Loc.T("settings.monitors.height"), _mh));
        _mPrimary.Margin = new Thickness(6, 18, 0, 0);
        _monitorFields.Children.Add(_mPrimary);
        card.Children.Add(_monitorFields);

        _editor.Attach(_monitors);
        if (!_monitorGlueWired)
        {
            _monitorGlueWired = true;
            _editor.SelectionChanged += SyncMonitorFields;
            _editor.LayoutChanged += SyncMonitorFields;

            _mx.TextChanged += (_, _) => ApplyMonitorField(_mx, v => SelectedRow()!.X = v);
            _my.TextChanged += (_, _) => ApplyMonitorField(_my, v => SelectedRow()!.Y = v);
            _mw.TextChanged += (_, _) => ApplyMonitorField(_mw, v => SelectedRow()!.Width = Math.Max(1, v));
            _mh.TextChanged += (_, _) => ApplyMonitorField(_mh, v => SelectedRow()!.Height = Math.Max(1, v));
            _mx.LostFocus += (_, _) => NormalizeEditorLayout();
            _my.LostFocus += (_, _) => NormalizeEditorLayout();
            _mPrimary.Click += (_, _) =>
            {
                if (_syncingFields || SelectedRow() is not { } row)
                    return;
                row.Primary = _mPrimary.IsChecked == true;
                SyncMonitorFields();
            };
        }

        AddHint(card, Loc.T("settings.monitors.hint"));
    }

    private static StackPanel LabeledBox(string label, TextBox box)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        panel.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = new SolidColorBrush(Color.FromRgb(0x7E, 0x7E, 0x8A)),
            FontSize = 10.5,
            Margin = new Thickness(2, 0, 0, 3),
        });
        panel.Children.Add(box);
        return panel;
    }

    private void BuildDisplaySection(StackPanel panel)
    {
        var card = Card(panel, Loc.T("settings.display.cardTitle"), Loc.T("settings.display.cardSubtitle"));

        var fitRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        _fitContain = Pill(Loc.T("settings.display.fitContain"), () => SetFit(0));
        _fitStretch = Pill(Loc.T("settings.display.fitStretch"), () => SetFit(1));
        fitRow.Children.Add(_fitContain);
        fitRow.Children.Add(_fitStretch);
        var fitLine = new StackPanel();
        fitLine.Children.Add(new TextBlock
        {
            Text = Loc.T("settings.display.fit"),
            Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0x94, 0x9F)),
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 0, 6),
        });
        fitLine.Children.Add(fitRow);
        card.Children.Add(fitLine);
        AddWide(card, _remoteCursor);

        var overlay = Card(panel, Loc.T("settings.display.overlayTitle"),
            Loc.T("settings.display.overlaySubtitle"));
        AddWide(overlay, _borderOverlay);

        var colorRow = new StackPanel { Orientation = Orientation.Horizontal };
        _borderColor.TextChanged += (_, _) =>
            _colorSwatch.Background = new SolidColorBrush(
                ConfigLoader.ParseColor(_borderColor.Text, RgbColor.FromArgb(0xFFFF0000)).ToMediaColor());
        var pick = new Button
        {
            Content = "…",
            Style = (Style)FindResource("SecondaryButton"),
            Width = 38,
            Padding = new Thickness(0),
            Height = 26,
        };
        pick.Click += (_, _) => PickColor();
        colorRow.Children.Add(_borderColor);
        colorRow.Children.Add(_colorSwatch);
        colorRow.Children.Add(pick);
        AddField(overlay, Loc.T("settings.display.borderColor"), colorRow);
        AddField(overlay, Loc.T("settings.display.borderThickness"), _borderThickness, inputWidth: 76);
        AddField(overlay, Loc.T("settings.display.watermark"), _watermark, inputWidth: 260);
        AddHint(overlay, Loc.T("settings.display.watermarkHint"));
    }

    private void BuildAudioSection(StackPanel panel)
    {
        var card = Card(panel, Loc.T("settings.audio.cardTitle"), Loc.T("settings.audio.cardSubtitle"));
        AddWide(card, _audio);
        AddWide(card, _mic);
        AddHint(card, Loc.T("settings.audio.hint"));
    }

    private void BuildQualitySection(StackPanel panel)
    {
        var presets = Card(panel, Loc.T("settings.quality.cardTitle"),
            Loc.T("settings.quality.cardSubtitle"));
        var presetRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        var names = new[]
        {
            Loc.T("settings.quality.lan"),
            Loc.T("settings.quality.internet"),
            Loc.T("settings.quality.low"),
            Loc.T("settings.quality.custom"),
        };
        for (var i = 0; i < names.Length; i++)
        {
            var index = i;
            _qualityPills[i] = Pill(names[i], () => ApplyQualityPreset(QualityPresets.All[index]));
            presetRow.Children.Add(_qualityPills[i]);
        }
        presets.Children.Add(presetRow);
        AddHint(presets, Loc.T("settings.quality.hint"));

        var traffic = Card(panel, Loc.T("settings.traffic.cardTitle"), Loc.T("settings.traffic.cardSubtitle"));
        var depthRow = new StackPanel { Orientation = Orientation.Horizontal };
        _depthPills[0] = Pill(Loc.T("settings.traffic.depth32"), () => { SetPillGroup(_depthPills, 0); MarkQualityCustom(); });
        _depthPills[1] = Pill(Loc.T("settings.traffic.depth16"), () => { SetPillGroup(_depthPills, 1); MarkQualityCustom(); });
        depthRow.Children.Add(_depthPills[0]);
        depthRow.Children.Add(_depthPills[1]);
        AddField(traffic, Loc.T("settings.traffic.depth"), depthRow);

        var gfxRow = new StackPanel { Orientation = Orientation.Horizontal };
        var gfxNames = new[] { "AVC444", "AVC420", "Progressive", Loc.T("settings.traffic.gfxOff") };
        for (var i = 0; i < gfxNames.Length; i++)
        {
            var index = i;
            _gfxPills[i] = Pill(gfxNames[i], () => { SetPillGroup(_gfxPills, index); MarkQualityCustom(); });
            gfxRow.Children.Add(_gfxPills[i]);
        }
        AddField(traffic, Loc.T("settings.traffic.gfxMode"), gfxRow);
        AddHint(traffic, Loc.T("settings.traffic.gfxHint"));

        AddField(traffic, Loc.T("settings.traffic.frameAck"), _frameAck, inputWidth: 76);
        AddWide(traffic, _udp);
        AddWide(traffic, _clipboard);

        var reduce = Card(panel, Loc.T("settings.reduce.cardTitle"),
            Loc.T("settings.reduce.cardSubtitle"));
        AddWide(reduce, _noWallpaper);
        AddWide(reduce, _noDrag);
        AddWide(reduce, _noAnims);
        AddWide(reduce, _noThemes);
        AddWide(reduce, _fontSmoothing);
        AddWide(reduce, _composition);

        var client = Card(panel, Loc.T("settings.client.cardTitle"), Loc.T("settings.client.cardSubtitle"));
        AddField(client, Loc.T("settings.client.maxFps"), _maxFps, inputWidth: 76);

        var scaleRow = new StackPanel { Orientation = Orientation.Horizontal };
        var scaleNames = new[]
        {
            Loc.T("settings.client.scalingHigh"),
            Loc.T("settings.client.scalingLow"),
            Loc.T("settings.client.scalingNearest"),
        };
        for (var i = 0; i < scaleNames.Length; i++)
        {
            var index = i;
            _scalePills[i] = Pill(scaleNames[i], () => { SetPillGroup(_scalePills, index); MarkQualityCustom(); });
            scaleRow.Children.Add(_scalePills[i]);
        }
        AddField(client, Loc.T("settings.client.scaling"), scaleRow);
        AddHint(client, Loc.T("settings.client.hint"));
    }

    private void WireQualityEvents()
    {
        if (_qualityEventsWired)
            return;
        _qualityEventsWired = true;

        _frameAck.TextChanged += (_, _) => MarkQualityCustom();
        _maxFps.TextChanged += (_, _) => MarkQualityCustom();
        foreach (var check in new[] { _udp, _clipboard, _audio, _noWallpaper, _noDrag, _noAnims,
                                      _noThemes, _fontSmoothing, _composition })
        {
            check.Checked += (_, _) => MarkQualityCustom();
            check.Unchecked += (_, _) => MarkQualityCustom();
        }
    }

    private void ApplyQualityPreset(string preset)
    {
        if (preset == QualityPresets.Custom)
        {
            _qualityProfile = QualityPresets.Custom;
            SyncQualityPills();
            return;
        }

        var draft = new ConnectionProfile();
        QualityPresets.Apply(draft, preset);
        _syncingQuality = true;
        SyncQualityControls(draft);
        _syncingQuality = false;
    }

    private void MarkQualityCustom()
    {
        if (_syncingQuality || _qualityProfile == QualityPresets.Custom)
            return;
        _qualityProfile = QualityPresets.Custom;
        SyncQualityPills();
    }

    private void SyncQualityControls(ConnectionProfile p)
    {
        _qualityProfile = string.IsNullOrWhiteSpace(p.QualityProfile)
            ? QualityPresets.Detect(p)
            : p.QualityProfile.Trim().ToLowerInvariant();
        if (Array.IndexOf(QualityPresets.All, _qualityProfile) < 0)
            _qualityProfile = QualityPresets.Custom;
        SyncQualityPills();

        SetPillGroup(_depthPills, p.ColorDepth == 16 ? 1 : 0);
        SetPillGroup(_gfxPills, GfxPillIndex(p.GfxMode));
        SetPillGroup(_scalePills, ScaleIndex(p.ScalingQuality));

        _frameAck.Text = Math.Clamp(p.FrameAck, 0, 16).ToString();
        _maxFps.Text = Math.Clamp(p.MaxFps, 10, 120).ToString();
        _udp.IsChecked = p.Udp;
        _clipboard.IsChecked = p.Clipboard;
        _audio.IsChecked = p.Audio;
        _noWallpaper.IsChecked = p.DisableWallpaper;
        _noDrag.IsChecked = p.DisableFullWindowDrag;
        _noAnims.IsChecked = p.DisableMenuAnims;
        _noThemes.IsChecked = p.DisableThemes;
        _fontSmoothing.IsChecked = p.FontSmoothing;
        _composition.IsChecked = p.DesktopComposition;
    }

    private void SyncQualityPills()
    {
        for (var i = 0; i < _qualityPills.Length; i++)
            _qualityPills[i].IsChecked = QualityPresets.All[i] == _qualityProfile;
    }

    private static void SetPillGroup(ToggleButton[] group, int index)
    {
        for (var i = 0; i < group.Length; i++)
            group[i].IsChecked = i == index;
    }

    private static int SelectedPill(ToggleButton[] group)
    {
        for (var i = 0; i < group.Length; i++)
        {
            if (group[i].IsChecked == true)
                return i;
        }
        return 0;
    }

    private static int GfxPillIndex(string? mode) => QualitySettings.ParseGfxMode(mode) switch
    {
        3 => 0, // avc444
        2 => 1, // avc420
        1 => 2, // progressive
        _ => 3, // off
    };

    private static string GfxModeFromPill(int index) => index switch
    {
        0 => "avc444",
        1 => "avc420",
        2 => "progressive",
        _ => "off",
    };

    private static int ScaleIndex(string? quality) => QualitySettings.NormalizeScaling(quality) switch
    {
        "low" => 1,
        "nearest" => 2,
        _ => 0,
    };

    private void BuildAdvancedSection(StackPanel panel)
    {
        var log = Card(panel, Loc.T("settings.advanced.logging"));
        var logRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        for (var i = 0; i < LogLevels.Length; i++)
        {
            var index = i;
            _logPills[i] = Pill(LogLevels[i], () => SetLogLevel(index));
            logRow.Children.Add(_logPills[i]);
        }
        log.Children.Add(logRow);
        AddHint(log, Loc.T("settings.advanced.logHint"));
    }

    // ------------------------------------------------------------------
    // monitor editor glue

    private MonitorRow? SelectedRow() => _editor.Selected;

    private void SetMonitorMode(bool custom, bool fromUi)
    {
        if (_customMode == custom && fromUi)
        {
            // keep the clicked pill selected
            _modeAutoPill.IsChecked = !custom;
            _modeCustomPill.IsChecked = custom;
            return;
        }

        if (!custom && _customMode)
        {
            _savedCustom = _monitors.Select(m => new MonitorRow(new MonitorLayout(m.X, m.Y, m.Width, m.Height, m.Primary))).ToList();
        }

        _customMode = custom;
        _modeAutoPill.IsChecked = !custom;
        _modeCustomPill.IsChecked = custom;

        if (!custom)
        {
            FillLocalMonitors();
        }
        else if (fromUi && _savedCustom is { Count: > 0 })
        {
            LoadMonitors(_savedCustom);
            _savedCustom = null;
        }

        _editor.IsEnabled = custom;
        _monitorToolbar.IsEnabled = custom;
        _monitorFields.IsEnabled = custom;
        ErrorText.Text = "";
    }

    private void LoadMonitors(IEnumerable<MonitorRow> rows)
    {
        _monitors.Clear();
        foreach (var row in rows)
            _monitors.Add(new MonitorRow(new MonitorLayout(row.X, row.Y, row.Width, row.Height, row.Primary)));
        NormalizePrimary();
        _editor.Refresh();
        SyncMonitorFields();
    }

    private void FillLocalMonitors()
    {
        _monitors.Clear();
        foreach (var m in LocalMonitors())
            _monitors.Add(new MonitorRow(m));
        NormalizePrimary();
        _editor.Refresh();
        SyncMonitorFields();
    }

    private static List<MonitorLayout> LocalMonitors()
    {
        var virtualBounds = System.Windows.Forms.SystemInformation.VirtualScreen;
        return System.Windows.Forms.Screen.AllScreens.Take(16).Select(s => new MonitorLayout
        {
            X = s.Bounds.X - virtualBounds.X,
            Y = s.Bounds.Y - virtualBounds.Y,
            Width = s.Bounds.Width,
            Height = s.Bounds.Height,
            Primary = s.Primary,
        }).ToList();
    }

    private void AddMonitor()
    {
        if (!_customMode)
            return;
        var x = _monitors.Count == 0 ? 0 : _monitors.Max(m => m.X + m.Width);
        var y = _monitors.Count == 0 ? 0 : _monitors.Min(m => m.Y);
        var row = new MonitorRow { X = x, Y = y, Width = 1920, Height = 1080 };
        _monitors.Add(row);
        if (!_monitors.Any(m => m.Primary))
            row.Primary = true;
        _editor.Refresh();
        _editor.Select(row);
    }

    private void RemoveMonitor()
    {
        if (!_customMode || SelectedRow() is not { } row)
            return;
        _monitors.Remove(row);
        NormalizePrimary();
        _editor.Refresh();
        SyncMonitorFields();
    }

    private void NormalizePrimary()
    {
        if (_monitors.Count > 0 && !_monitors.Any(m => m.Primary))
            _monitors[0].Primary = true;
    }

    private void SyncMonitorFields()
    {
        var row = SelectedRow();
        _syncingFields = true;
        _mx.Text = row?.X.ToString() ?? "";
        _my.Text = row?.Y.ToString() ?? "";
        _mw.Text = row?.Width.ToString() ?? "";
        _mh.Text = row?.Height.ToString() ?? "";
        _mPrimary.IsChecked = row?.Primary == true;
        _syncingFields = false;
    }

    private void ApplyMonitorField(TextBox box, Action<int> apply)
    {
        if (_syncingFields || SelectedRow() is not { } row)
            return;
        if (!int.TryParse(box.Text.Trim(), out var value))
            return;
        apply(value);
        _editor.Refresh();
    }

    private void NormalizeEditorLayout()
    {
        if (_syncingFields)
            return;
        _editor.NormalizeCoordinates();
        SyncMonitorFields();
    }

    private void SetFit(int index)
    {
        _fitContain.IsChecked = index == 0;
        _fitStretch.IsChecked = index == 1;
    }

    private void SetLogLevel(int index)
    {
        for (var i = 0; i < _logPills.Length; i++)
            _logPills[i].IsChecked = i == index;
    }

    private void PickColor()
    {
        var current = ConfigLoader.ParseColor(_borderColor.Text, RgbColor.FromArgb(0xFFFF0000)).ToMediaColor();
        if (ColorPickerWindow.Pick(this, current) is { } color)
            _borderColor.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    // ------------------------------------------------------------------
    // values

    private void LoadValues()
    {
        var cfg = _target;
        _name.Text = cfg.Name;
        _host.Text = cfg.Host;
        _port.Text = Math.Clamp(cfg.Port, 1, 65535).ToString();
        _domain.Text = cfg.Domain;
        _user.Text = cfg.Username;
        _syncingPassword = true;
        _password.Password = cfg.Password;
        _syncingPassword = false;
        _passwordEdited = false;
        _savePassword.IsChecked = cfg.SavePassword;

        _customMode = string.Equals(cfg.MonitorsMode, "custom", StringComparison.OrdinalIgnoreCase);
        if (_customMode && cfg.CustomMonitors is { Count: > 0 })
            LoadMonitors(cfg.CustomMonitors.Select(m => new MonitorRow(m)));
        else
            FillLocalMonitors();
        SetMonitorMode(_customMode, fromUi: false);

        SetFit(string.Equals(cfg.FitMode, "stretch", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
        _remoteCursor.IsChecked = cfg.RemoteCursor;
        _borderOverlay.IsChecked = cfg.BorderOverlay;
        _borderColor.Text = cfg.BorderColor;
        _colorSwatch.Background = new SolidColorBrush(
            ConfigLoader.ParseColor(cfg.BorderColor, RgbColor.FromArgb(0xFFFF0000)).ToMediaColor());
        _borderThickness.Text = Math.Clamp(cfg.BorderThickness, 1, 16).ToString();
        _watermark.Text = cfg.WatermarkText;
        _mic.IsChecked = cfg.Microphone;
        _syncingQuality = true;
        SyncQualityControls(cfg);
        _syncingQuality = false;

        var logIndex = Array.IndexOf(LogLevels, cfg.LogLevel?.ToLowerInvariant() ?? "info");
        SetLogLevel(logIndex < 0 ? 2 : logIndex);
    }

    /// <summary>Collects + validates. Returns null after showing an inline error.</summary>
    private ConnectionProfile? CollectValues()
    {
        var monitors = new List<MonitorLayout>();

        if (_customMode)
        {
            if (_monitors.Count == 0)
                return Fail(Loc.T("settings.error.emptyLayout"), 1);
            if (_monitors.Count > 16)
                return Fail(Loc.T("settings.error.tooManyMonitors"), 1);
            if (_monitors.Any(m => m.Width < 200 || m.Height < 200))
                return Fail(Loc.T("settings.error.minMonitorSize"), 1);
            if (_monitors.Any(m => m.Width > 8192 || m.Height > 8192))
                return Fail(Loc.T("settings.error.maxMonitorSide"), 1);

            var bboxW = _monitors.Max(m => m.X + m.Width) - _monitors.Min(m => m.X);
            var bboxH = _monitors.Max(m => m.Y + m.Height) - _monitors.Min(m => m.Y);
            if (bboxW > 32760 || bboxH > 32760)
                return Fail(Loc.T("settings.error.maxDesktop"), 1);

            NormalizePrimary();
            monitors.AddRange(ConfigLoader.NormalizeLayout(
                _monitors.Select(m => new MonitorLayout(m.X, m.Y, m.Width, m.Height, m.Primary))));
        }

        if (string.IsNullOrWhiteSpace(_host.Text))
            return Fail(Loc.T("settings.error.serverRequired"), 0);
        if (!int.TryParse(_port.Text.Trim(), out var port) || port is < 1 or > 65535)
            return Fail(Loc.T("settings.error.portRange"), 0);
        if (!int.TryParse(_borderThickness.Text.Trim(), out var thickness) || thickness is < 1 or > 16)
            return Fail(Loc.T("settings.error.borderRange"), 2);
        if (!int.TryParse(_frameAck.Text.Trim(), out var frameAck) || frameAck is < 0 or > 16)
            return Fail(Loc.T("settings.error.frameAckRange"), 3);
        if (!int.TryParse(_maxFps.Text.Trim(), out var maxFps) || maxFps is < 10 or > 120)
            return Fail(Loc.T("settings.error.fpsRange"), 3);
        if (_borderOverlay.IsChecked == true && !IsValidColor(_borderColor.Text))
            return Fail(Loc.T("settings.error.borderColor"), 2);

        var colorDepth = _depthPills[0].IsChecked == true ? 32 : 16;
        var gfxMode = GfxModeFromPill(SelectedPill(_gfxPills));
        var scaling = SelectedPill(_scalePills) switch
        {
            1 => "low",
            2 => "nearest",
            _ => "high",
        };

        var savePassword = _savePassword.IsChecked == true;
        var passwordDirty = _passwordEdited || savePassword != _target.SavePassword ||
                            _target.PasswordDirty ||
                            !string.IsNullOrEmpty(_target.LegacyPassword) ||
                            (string.IsNullOrEmpty(_target.PasswordEncrypted) &&
                             !string.IsNullOrEmpty(_target.Password));

        var cfg = new ConnectionProfile
        {
            Id = _target.Id,
            Name = _name.Text.Trim(),
            Host = _host.Text.Trim(),
            Port = port,
            Domain = _domain.Text.Trim(),
            Username = _user.Text.Trim(),
            Password = _password.Password,
            SavePassword = savePassword,
            PasswordDirty = passwordDirty,
            PasswordEncrypted = _target.PasswordEncrypted,
            LogLevel = LogLevels.Where((_, i) => _logPills[i].IsChecked == true).FirstOrDefault() ?? "info",
            Audio = _audio.IsChecked == true,
            Microphone = _mic.IsChecked == true,
            Clipboard = _clipboard.IsChecked == true,
            DebugDump = _target.DebugDump,
            FitMode = _fitStretch.IsChecked == true ? "stretch" : "contain",
            RemoteCursor = _remoteCursor.IsChecked == true,
            Udp = _udp.IsChecked == true,
            Gfx = gfxMode != "off",
            FrameAck = frameAck,
            QualityProfile = _qualityProfile,
            ColorDepth = colorDepth,
            GfxMode = gfxMode,
            DisableWallpaper = _noWallpaper.IsChecked == true,
            DisableFullWindowDrag = _noDrag.IsChecked == true,
            DisableMenuAnims = _noAnims.IsChecked == true,
            DisableThemes = _noThemes.IsChecked == true,
            FontSmoothing = _fontSmoothing.IsChecked == true,
            DesktopComposition = _composition.IsChecked == true,
            MaxFps = maxFps,
            ScalingQuality = scaling,
            MonitorsMode = _customMode ? "custom" : "auto",
            CustomMonitors = _customMode ? monitors : null,
            BorderOverlay = _borderOverlay.IsChecked == true,
            BorderColor = _borderColor.Text.Trim(),
            BorderThickness = thickness,
            WatermarkText = _watermark.Text.Trim(),
            WindowLayouts = _target.WindowLayouts,
        };
        return cfg;
    }

    private ConnectionProfile? Fail(string message, int section)
    {
        SelectSection(section);
        ErrorText.Text = message;
        return null;
    }

    private static bool IsValidColor(string text)
    {
        try
        {
            ColorConverter.ConvertFromString(text.Trim());
            return true;
        }
        catch
        {
            return false;
        }
    }

    // ------------------------------------------------------------------
    // actions

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private bool TargetStillExists() =>
        _controller.Root.Connections.Any(p => string.Equals(p.Id, _target.Id, StringComparison.Ordinal));

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var cfg = CollectValues();
        if (cfg is null)
            return;
        if (!TargetStillExists())
        {
            MessageWindow.Info(this, "RabbitRDP",
                Loc.T("settings.error.machineDeleted"));
            Close();
            return;
        }

        if (cfg.SavePassword && cfg.PasswordDirty && !_controller.EnsureVaultUnlocked(this))
        {
            MessageWindow.Info(this, "RabbitRDP",
                Loc.T("settings.error.passwordNotSaved"));
            return;
        }

        _controller.ApplyProfile(cfg, IsTargetActive);
        Close();
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        var cfg = CollectValues();
        if (cfg is null)
            return;
        if (!TargetStillExists())
        {
            MessageWindow.Info(this, "RabbitRDP",
                Loc.T("settings.error.machineDeleted"));
            Close();
            return;
        }

        if (cfg.SavePassword && cfg.PasswordDirty && !_controller.EnsureVaultUnlocked(this))
        {
            MessageWindow.Info(this, "RabbitRDP",
                Loc.T("settings.error.passwordNotSaved"));
            return;
        }

        var active = IsTargetActive;
        var previous = _controller.Config;
        var requiresReconnect = ConfigLoader.RequiresReconnect(previous, cfg);
        _controller.ApplyProfile(cfg, active);
        Log.WriteRaw("INFO", active
            ? (requiresReconnect
                ? "settings: apply & reconnect requested"
                : "settings: apply with live layout")
            : "settings: inactive profile saved");
        Close();
        if (!active)
            return;

        if (requiresReconnect)
            _controller.Reconnect(cfg);
        else
            _ = _controller.ApplyLayoutOrReconnectAsync(cfg, "settings");
    }
}
