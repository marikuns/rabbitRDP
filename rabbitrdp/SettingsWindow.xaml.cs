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
        Content = "Сохранять пароль (шифруется мастер-паролем)",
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
    private readonly CheckBox _mPrimary = new() { Content = "Основной", VerticalAlignment = VerticalAlignment.Bottom };
    private ToggleButton _modeAutoPill = null!;
    private ToggleButton _modeCustomPill = null!;
    private bool _customMode;
    private List<MonitorRow>? _savedCustom;
    private bool _syncingFields;

    // display
    private ToggleButton _fitContain = null!;
    private ToggleButton _fitStretch = null!;
    private readonly CheckBox _remoteCursor = new() { Content = "Показывать удалённый курсор (форма, hotspot, скрытие)" };
    private readonly CheckBox _borderOverlay = new() { Content = "Тонкая рамка поверх изображения (визуальный маркер RDP)" };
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
    private readonly CheckBox _audio = new() { Content = "Звук: воспроизведение с сервера" };
    private readonly CheckBox _mic = new() { Content = "Микрофон: передача на сервер (audin)" };
    private readonly CheckBox _udp = new() { Content = "RDP-UDP мультитранспорт (experimental)" };
    private readonly CheckBox _clipboard = new() { Content = "Общий буфер обмена" };
    private readonly TextBox _frameAck = new() { Width = 76 };
    private readonly ToggleButton[] _logPills = new ToggleButton[5];
    private static readonly string[] LogLevels = ["trace", "debug", "info", "warn", "error"];

    // network quality
    private readonly ToggleButton[] _qualityPills = new ToggleButton[4];
    private readonly ToggleButton[] _depthPills = new ToggleButton[2];
    private readonly ToggleButton[] _gfxPills = new ToggleButton[4];
    private readonly ToggleButton[] _scalePills = new ToggleButton[3];
    private readonly CheckBox _noWallpaper = new() { Content = "Отключить обои" };
    private readonly CheckBox _noDrag = new() { Content = "Отключить перетаскивание окон" };
    private readonly CheckBox _noAnims = new() { Content = "Отключить анимации меню" };
    private readonly CheckBox _noThemes = new() { Content = "Отключить темы оформления" };
    private readonly CheckBox _fontSmoothing = new() { Content = "Сглаживание шрифтов" };
    private readonly CheckBox _composition = new() { Content = "Композиция рабочего стола (Aero)" };
    private readonly TextBox _maxFps = new() { Width = 76 };
    private string _qualityProfile = QualityPresets.Lan;
    private bool _syncingQuality;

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
        Title = $"RabbitRDP — настройки: {ConfigLoader.DisplayName(target)}";
        Header.Title = "Настройки";
        Header.Subtitle = ConfigLoader.DisplayName(target);

        StyleInputs();
        BuildSections();
        WireQualityEvents();
        LoadValues();
        SelectSection(0);

        Closed += (_, _) => _openInstance = null;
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
        BuildConnectionSection(AddSection("Подключение", "\uE774"));
        BuildMonitorsSection(AddSection("Мониторы", "\uE7F4"));
        BuildDisplaySection(AddSection("Отображение", "\uE790"));
        BuildQualitySection(AddSection("Сеть и качество", "\uE968"));
        BuildAudioSection(AddSection("Звук", "\uE767"));
        BuildAdvancedSection(AddSection("Продвинутые", "\uE713"));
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
        var card = Card(panel, "Машина", "Как машина отображается в списке подключений и в заголовке окон.");
        AddField(card, "Название:", _name);
        AddField(card, "Сервер:", _host);
        AddField(card, "Порт:", _port, inputWidth: 90);
        AddField(card, "Домен:", _domain);
        AddField(card, "Пользователь:", _user);
        AddField(card, "Пароль:", _password);
        AddWide(card, _savePassword);
        AddHint(card, "Пароль шифруется мастер-паролем (AES-256-GCM); мастер-пароль не хранится. " +
                      "Изменить креды и раскладку можно здесь; для применения нужен реконнект.");
    }

    private void BuildMonitorsSection(StackPanel panel)
    {
        var card = Card(panel, "Раскладка экранов",
            "Виртуальный рабочий стол объявляется серверу. Тяните экраны прямо на канвасе — края магнитно прилипают друг к другу.");

        var modes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        _modeAutoPill = Pill("Зеркалировать локальные", () => SetMonitorMode(false, fromUi: true));
        _modeCustomPill = Pill("Своя раскладка", () => SetMonitorMode(true, fromUi: true));
        modes.Children.Add(_modeAutoPill);
        modes.Children.Add(_modeCustomPill);
        card.Children.Add(modes);

        card.Children.Add(_editor);

        var add = new Button { Content = "+", Style = (Style)FindResource("SecondaryButton"), Width = 36, Padding = new Thickness(0) };
        add.Click += (_, _) => AddMonitor();
        var del = new Button { Content = "−", Style = (Style)FindResource("SecondaryButton"), Width = 36, Padding = new Thickness(0), Margin = new Thickness(6, 0, 0, 0) };
        del.Click += (_, _) => RemoveMonitor();
        var copy = new Button { Content = "Скопировать локальные", Style = (Style)FindResource("GhostButton"), Margin = new Thickness(8, 0, 0, 0) };
        copy.Click += (_, _) => FillLocalMonitors();
        var hint = new TextBlock
        {
            Text = "двойной клик по экрану — сделать основным",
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
            Text = "Выбранный экран",
            Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0x94, 0x9F)),
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 0, 8),
        };
        card.Children.Add(fieldsCaption);

        _monitorFields.Children.Add(LabeledBox("X", _mx));
        _monitorFields.Children.Add(LabeledBox("Y", _my));
        _monitorFields.Children.Add(LabeledBox("Ширина", _mw));
        _monitorFields.Children.Add(LabeledBox("Высота", _mh));
        _mPrimary.Margin = new Thickness(6, 18, 0, 0);
        _monitorFields.Children.Add(_mPrimary);
        card.Children.Add(_monitorFields);

        _editor.Attach(_monitors);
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

        AddHint(card, "Минимум 200×200, максимум 8192 по стороне, до 16 мониторов. " +
                      "Раскладка автоматически прижимается к осям (0,0), отрицательных координат не остаётся. " +
                      "Изменения раскладки вступают после переподключения; смена раскладки может переставить " +
                      "развёрнутые окна на сервере.");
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
        var card = Card(panel, "Изображение", "Применяется на лету, без переподключения.");

        var fitRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        _fitContain = Pill("Contain — вписать с пропорциями", () => SetFit(0));
        _fitStretch = Pill("Stretch — растянуть", () => SetFit(1));
        fitRow.Children.Add(_fitContain);
        fitRow.Children.Add(_fitStretch);
        var fitLine = new StackPanel();
        fitLine.Children.Add(new TextBlock
        {
            Text = "Вписывание",
            Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0x94, 0x9F)),
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 0, 6),
        });
        fitLine.Children.Add(fitRow);
        card.Children.Add(fitLine);
        AddWide(card, _remoteCursor);

        var overlay = Card(panel, "Идентификация RDP",
            "Рамка и ватермарк рисуются поверх изображения и сразу дают понять, что это RDP-сессия.");
        AddWide(overlay, _borderOverlay);

        var colorRow = new StackPanel { Orientation = Orientation.Horizontal };
        _borderColor.TextChanged += (_, _) =>
            _colorSwatch.Background = new SolidColorBrush(
                ConfigLoader.ParseColor(_borderColor.Text, Colors.Red));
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
        AddField(overlay, "Цвет рамки/ватермарка:", colorRow);
        AddField(overlay, "Толщина рамки (1–16):", _borderThickness, inputWidth: 76);
        AddField(overlay, "Ватермарк:", _watermark, inputWidth: 260);
        AddHint(overlay, "Пустой текст ватермарка = бейдж выключен.");
    }

    private void BuildAudioSection(StackPanel panel)
    {
        var card = Card(panel, "Звук", "Вступает в силу после переподключения.");
        AddWide(card, _audio);
        AddWide(card, _mic);
        AddHint(card, "Серверы часто запрещают захват микрофона политикой — если не работает, проверьте политики RDP на машине.");
    }

    private void BuildQualitySection(StackPanel panel)
    {
        var presets = Card(panel, "Профиль качества",
            "Пресет задаёт весь набор параметров. Ручная правка любого поля переключает профиль в «Свой».");
        var presetRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        var names = new[] { "LAN", "Интернет", "Слабый канал", "Свой" };
        for (var i = 0; i < names.Length; i++)
        {
            var index = i;
            _qualityPills[i] = Pill(names[i], () => ApplyQualityPreset(QualityPresets.All[index]));
            presetRow.Children.Add(_qualityPills[i]);
        }
        presets.Children.Add(presetRow);
        AddHint(presets,
            "LAN: AVC444, 32 бита, 60 FPS. Интернет: AVC420, без обоев и анимаций, 30 FPS. " +
            "Слабый канал: 16 бит, progressive, без звука, 20 FPS.");

        var traffic = Card(panel, "Трафик", "Серверные параметры: применяются после переподключения.");
        var depthRow = new StackPanel { Orientation = Orientation.Horizontal };
        _depthPills[0] = Pill("32 бита", () => { SetPillGroup(_depthPills, 0); MarkQualityCustom(); });
        _depthPills[1] = Pill("16 бит", () => { SetPillGroup(_depthPills, 1); MarkQualityCustom(); });
        depthRow.Children.Add(_depthPills[0]);
        depthRow.Children.Add(_depthPills[1]);
        AddField(traffic, "Глубина цвета:", depthRow);

        var gfxRow = new StackPanel { Orientation = Orientation.Horizontal };
        var gfxNames = new[] { "AVC444", "AVC420", "Progressive", "Выкл." };
        for (var i = 0; i < gfxNames.Length; i++)
        {
            var index = i;
            _gfxPills[i] = Pill(gfxNames[i], () => { SetPillGroup(_gfxPills, index); MarkQualityCustom(); });
            gfxRow.Children.Add(_gfxPills[i]);
        }
        AddField(traffic, "GFX-режим:", gfxRow);
        AddHint(traffic,
            "AVC444 — лучшее качество; AVC420 — меньше трафик; Progressive — без H.264; Выкл. — только GDI.");

        AddField(traffic, "Frame ack (0–16):", _frameAck, inputWidth: 76);
        AddWide(traffic, _udp);
        AddWide(traffic, _clipboard);

        var reduce = Card(panel, "Снижение трафика",
            "Отключает серверные эффекты. Вступает в силу после переподключения.");
        AddWide(reduce, _noWallpaper);
        AddWide(reduce, _noDrag);
        AddWide(reduce, _noAnims);
        AddWide(reduce, _noThemes);
        AddWide(reduce, _fontSmoothing);
        AddWide(reduce, _composition);

        var client = Card(panel, "Клиент", "Применяется на лету, без переподключения.");
        AddField(client, "Ограничение FPS (10–120):", _maxFps, inputWidth: 76);

        var scaleRow = new StackPanel { Orientation = Orientation.Horizontal };
        var scaleNames = new[] { "Высокое", "Низкое", "Nearest" };
        for (var i = 0; i < scaleNames.Length; i++)
        {
            var index = i;
            _scalePills[i] = Pill(scaleNames[i], () => { SetPillGroup(_scalePills, index); MarkQualityCustom(); });
            scaleRow.Children.Add(_scalePills[i]);
        }
        AddField(client, "Масштабирование:", scaleRow);
        AddHint(client,
            "FPS ограничивает частоту отрисовки на клиенте, а не сетевой трафик. " +
            "Трафик регулируют GFX, глубина цвета и отключение эффектов.");
    }

    private void WireQualityEvents()
    {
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
        var log = Card(panel, "Логирование");
        var logRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        for (var i = 0; i < LogLevels.Length; i++)
        {
            var index = i;
            _logPills[i] = Pill(LogLevels[i], () => SetLogLevel(index));
            logRow.Children.Add(_logPills[i]);
        }
        log.Children.Add(logRow);
        AddHint(log, "Подробные уровни (trace/debug) замедляют сессию и быстро растят лог.");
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
        var current = ConfigLoader.ParseColor(_borderColor.Text, Colors.Red);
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
            ConfigLoader.ParseColor(cfg.BorderColor, Colors.Red));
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
                return Fail("Раскладка пуста: добавьте хотя бы один монитор.", 1);
            if (_monitors.Count > 16)
                return Fail("Не больше 16 мониторов (лимит RDP).", 1);
            if (_monitors.Any(m => m.Width < 200 || m.Height < 200))
                return Fail("Все мониторы должны быть не меньше 200×200.", 1);
            if (_monitors.Any(m => m.Width > 8192 || m.Height > 8192))
                return Fail("Монитор больше 8192 по стороне — сервер такое не примет.", 1);

            var bboxW = _monitors.Max(m => m.X + m.Width) - _monitors.Min(m => m.X);
            var bboxH = _monitors.Max(m => m.Y + m.Height) - _monitors.Min(m => m.Y);
            if (bboxW > 32760 || bboxH > 32760)
                return Fail("Виртуальный десктоп больше 32760 по стороне.", 1);

            NormalizePrimary();
            monitors.AddRange(ConfigLoader.NormalizeLayout(
                _monitors.Select(m => new MonitorLayout(m.X, m.Y, m.Width, m.Height, m.Primary))));
        }

        if (string.IsNullOrWhiteSpace(_host.Text))
            return Fail("Поле «Сервер» обязательно.", 0);
        if (!int.TryParse(_port.Text.Trim(), out var port) || port is < 1 or > 65535)
            return Fail("Порт должен быть числом 1–65535.", 0);
        if (!int.TryParse(_borderThickness.Text.Trim(), out var thickness) || thickness is < 1 or > 16)
            return Fail("Толщина рамки должна быть числом 1–16.", 2);
        if (!int.TryParse(_frameAck.Text.Trim(), out var frameAck) || frameAck is < 0 or > 16)
            return Fail("Frame ack должен быть числом 0–16.", 3);
        if (!int.TryParse(_maxFps.Text.Trim(), out var maxFps) || maxFps is < 10 or > 120)
            return Fail("FPS должен быть числом 10–120.", 3);
        if (_borderOverlay.IsChecked == true && !IsValidColor(_borderColor.Text))
            return Fail("Цвет рамки не распознан: используйте формат #RRGGBB (например #FF3B30).", 2);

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
                "Эта машина уже удалена — изменения не сохранены.");
            Close();
            return;
        }

        if (cfg.SavePassword && cfg.PasswordDirty && !_controller.EnsureVaultUnlocked(this))
        {
            MessageWindow.Info(this, "RabbitRDP",
                "Пароль не сохранён: не введён мастер-пароль.");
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
                "Эта машина уже удалена — изменения не сохранены.");
            Close();
            return;
        }

        if (cfg.SavePassword && cfg.PasswordDirty && !_controller.EnsureVaultUnlocked(this))
        {
            MessageWindow.Info(this, "RabbitRDP",
                "Пароль не сохранён: не введён мастер-пароль.");
            return;
        }

        var active = IsTargetActive;
        _controller.ApplyProfile(cfg, active);
        Log.WriteRaw("INFO", active
            ? "settings: apply & reconnect requested"
            : "settings: inactive profile saved");
        Close();
        if (active)
            _controller.Reconnect(cfg);
    }
}
