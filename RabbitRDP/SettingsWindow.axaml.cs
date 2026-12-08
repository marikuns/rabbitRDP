using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Input;
using Rdp.Shared;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using FluentIcons.Avalonia;
using FluentIcons.Common;
using RabbitRDP.Controls;
using RabbitRDP.Licensing;
using RabbitRDP.Localization;

namespace RabbitRDP;

/// <summary>Per-machine settings: connection, monitors, display, quality, audio, advanced.</summary>
public sealed partial class SettingsWindow : Window
{
    private static SettingsWindow? _openInstance;

    private readonly AppController _controller;
    private readonly ConnectionProfile _target;
    private readonly bool _isActive;

    private readonly List<(ToggleButton Button, StackPanel Panel)> _sections = new();
    private int _currentSection;

    private readonly List<MonitorRow> _monitors = new();
    private bool _customMode;
    private readonly MonitorLayoutEditor _editor = new();
    private readonly StackPanel _monitorFields = new();
    private readonly StackPanel _monitorToolbar = new();
    private readonly TextBox _mx = Input(width: 62);
    private readonly TextBox _my = Input(width: 62);
    private readonly TextBox _mw = Input(width: 72);
    private readonly TextBox _mh = Input(width: 72);
    private readonly CheckBox _mPrimary = Check(Loc.T("основной"));
    private bool _syncingFields;

    private bool _syncingQuality;
    private bool _syncingPassword;
    private bool _passwordEdited;
    private string _qualityProfile = QualityPresets.Lan;

    private static readonly string[] LogLevels = ["trace", "debug", "info", "warn", "error"];
    private static readonly string[] LogLevelNames = ["Trace", "Debug", "Info", "Warn", "Error"];

    // connection
    private readonly TextBox _name = Input();
    private readonly TextBox _host = Input();
    private readonly TextBox _port = Input(width: 90);
    private readonly TextBox _domain = Input();
    private readonly TextBox _user = Input();
    private readonly TextBox _password = new() { Theme = null };
    private readonly CheckBox _savePassword = Check(Loc.T("Сохранить пароль (нужен мастер-пароль)"));

    // display
    private readonly ToggleButton _fitContain = new();
    private readonly ToggleButton _fitStretch = new();
    private readonly CheckBox _remoteCursor = Check(Loc.T("Показывать удалённый курсор"));
    private readonly CheckBox _borderOverlay = Check(Loc.T("Рамка и ватермарк"));
    private readonly TextBox _borderColor = Input();
    private readonly Border _colorSwatch = new()
    {
        Width = 24, Height = 24, CornerRadius = new CornerRadius(6),
        BorderBrush = new SolidColorBrush(Color.Parse("#3A3A45")), BorderThickness = new Thickness(1),
        Margin = new Thickness(8, 0, 8, 0),
    };
    private readonly TextBox _borderThickness = Input(width: 76);
    private readonly TextBox _watermark = Input(width: 260);

    // audio
    private readonly CheckBox _audio = Check(Loc.T("Звук с удалённого рабочего стола"));
    private readonly CheckBox _mic = Check(Loc.T("Микрофон (захват звука)"));

    // quality
    private readonly ToggleButton[] _qualityPills = new ToggleButton[4];
    private readonly ToggleButton[] _depthPills = new ToggleButton[2];
    private readonly ToggleButton[] _gfxPills = new ToggleButton[4];
    private readonly ToggleButton[] _scalePills = new ToggleButton[3];
    private readonly TextBox _frameAck = Input(width: 76);
    private readonly TextBox _maxFps = Input(width: 76);
    private readonly CheckBox _udp = Check("UDP multitransport");
    private readonly CheckBox _clipboard = Check(Loc.T("Буфер обмена"));
    private readonly CheckBox _noWallpaper = Check(Loc.T("Отключить обои"));
    private readonly CheckBox _noDrag = Check(Loc.T("Отключить перетаскивание окон"));
    private readonly CheckBox _noAnims = Check(Loc.T("Отключить анимации меню"));
    private readonly CheckBox _noThemes = Check(Loc.T("Отключить темы"));
    private readonly CheckBox _fontSmoothing = Check(Loc.T("Сглаживание шрифтов"));
    private readonly CheckBox _composition = Check(Loc.T("Композиция рабочего стола"));

    // advanced
    private readonly ToggleButton[] _logPills = new ToggleButton[5];

    /// <summary>Parameterless constructor for the XAML runtime loader.</summary>
    public SettingsWindow()
        : this(new AppController(System.IO.Path.Combine(AppContext.BaseDirectory, "config.json")),
               new ConnectionProfile()) { }

    public SettingsWindow(AppController controller, ConnectionProfile target)
    {
        InitializeComponent();
        WindowFrameBehavior.Attach(this, Frame);

        _controller = controller;
        _target = target;
        _isActive = string.Equals(target.Id, controller.Config.Id, StringComparison.Ordinal);

        Header.Subtitle = ConfigLoader.DisplayName(target);
        BuildSections();
        LoadValues();
        SelectSection(0);

        Header.ShowSupportLinks = false;
    }

    public static void ShowSingle(AppController controller, Window? owner, ConnectionProfile target)
    {
        if (_openInstance is { IsVisible: true })
        {
            _openInstance.Activate();
            return;
        }

        var window = new SettingsWindow(controller, target);
        _openInstance = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_openInstance, window))
                _openInstance = null;
        };

        if (owner is not null)
            window.Show(owner);
        else
            window.Show();
        window.Activate();
    }

    // ------------------------------------------------------------------
    // UI helpers

    private static ControlTheme GetTheme(string key)
    {
        if (Application.Current is { } app &&
            app.TryFindResource(key, out var value) && value is ControlTheme theme)
            return theme;
        throw new InvalidOperationException($"theme '{key}' not found");
    }

    private static TextBox Input(double width = double.NaN)
    {
        var box = new TextBox { Theme = GetTheme("DarkTextBox") };
        if (!double.IsNaN(width))
            box.Width = width;
        return box;
    }

    private static CheckBox Check(string text) =>
        new() { Content = text, Theme = GetTheme("DarkCheckBox"), Margin = new Thickness(0, 0, 0, 6) };

    private static TextBlock Caption(string text, double marginTop = 0) =>
        new()
        {
            Text = text,
            Foreground = new SolidColorBrush(Color.Parse("#94949F")),
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, marginTop, 0, 0),
        };

    private void BuildSections()
    {
        BuildConnectionSection(AddSection(Loc.T("Соединение"), Symbol.PlugConnected));
        BuildMonitorsSection(AddSection(Loc.T("Мониторы"), Symbol.Desktop));
        BuildDisplaySection(AddSection(Loc.T("Отображение"), Symbol.Window));
        BuildQualitySection(AddSection(Loc.T("Качество"), Symbol.Gauge));
        BuildAudioSection(AddSection(Loc.T("Звук"), Symbol.Speaker2));
        BuildAdvancedSection(AddSection(Loc.T("Дополнительно"), Symbol.Wrench));
    }

    private StackPanel AddSection(string title, Symbol icon)
    {
        var panel = new StackPanel();
        var headerIcon = new SymbolIcon
        {
            Symbol = icon,
            FontSize = 14,
            IconVariant = IconVariant.Regular,
            Foreground = new SolidColorBrush(Color.Parse("#94949F")),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var label = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        content.Children.Add(headerIcon);
        content.Children.Add(label);

        var button = new ToggleButton
        {
            Theme = GetTheme("NavItem"),
            Content = content,
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        var index = _sections.Count;
        button.Click += (_, _) => SelectSection(index);
        _sections.Add((button, panel));
        NavPanel.Children.Add(button);
        return panel;
    }

    private void SelectSection(int index)
    {
        if (index < 0 || index >= _sections.Count)
            return;

        _currentSection = index;
        for (var i = 0; i < _sections.Count; i++)
            _sections[i].Button.IsChecked = i == index;

        ContentPanel.Children.Clear();
        ContentPanel.Children.Add(_sections[index].Panel);
        ContentScroll.Offset = default;
    }

    private static void SectionHeading(Panel parent, string title, string? subtitle = null)
    {
        parent.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#ECECEF")),
            Margin = new Thickness(0, 0, 0, subtitle is null ? 10 : 3),
        });
        if (subtitle is not null)
        {
            parent.Children.Add(new TextBlock
            {
                Text = subtitle,
                Foreground = new SolidColorBrush(Color.Parse("#94949F")),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10),
            });
        }
    }

    private static StackPanel Card(Panel parent, string title, string? subtitle = null)
    {
        var stack = new StackPanel();
        var card = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#232329")),
            BorderBrush = new SolidColorBrush(Color.Parse("#2C2C35")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14),
            Margin = new Thickness(0, 0, 0, 12),
            Child = stack,
        };
        parent.Children.Add(card);
        SectionHeading(stack, title, subtitle);
        return stack;
    }

    private static void AddField(Panel parent, string label, Control input, double inputWidth = double.NaN)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("188,*"),
            Margin = new Thickness(0, 0, 0, 8),
        };

        var text = new TextBlock
        {
            Text = label,
            Foreground = new SolidColorBrush(Color.Parse("#94949F")),
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
        };
        grid.Children.Add(text);

        if (!double.IsNaN(inputWidth))
            input.Width = inputWidth;
        input.Margin = new Thickness(0);
        Grid.SetColumn(input, 1);
        grid.Children.Add(input);

        parent.Children.Add(grid);
    }

    private static void AddWide(Panel parent, Control control)
    {
        control.Margin = new Thickness(0, 0, 0, 6);
        parent.Children.Add(control);
    }

    private static void AddHint(Panel parent, string text)
    {
        parent.Children.Add(new TextBlock
        {
            Text = text,
            Foreground = new SolidColorBrush(Color.Parse("#7E7E8A")),
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 4),
        });
    }

    private ToggleButton Pill(string text, Action onChange)
    {
        var pill = new ToggleButton { Content = text, Theme = GetTheme("PillToggle") };
        pill.Click += (_, _) =>
        {
            pill.IsChecked = true;
            onChange();
        };
        return pill;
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
        3 => 0,
        2 => 1,
        1 => 2,
        _ => 3,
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

    // ------------------------------------------------------------------
    // sections

    private void BuildConnectionSection(StackPanel panel)
    {
        var card = Card(panel, Loc.T("Машина"),
            Loc.T("Как машина отображается в списке подключений и в заголовке окон."));
        AddField(card, Loc.T("Название:"), _name);
        AddField(card, Loc.T("Сервер:"), _host);
        AddField(card, Loc.T("Порт:"), _port, inputWidth: 90);
        AddField(card, Loc.T("Домен:"), _domain);
        AddField(card, Loc.T("Пользователь:"), _user);

        _password.Theme = GetTheme("DarkTextBox");
        _password.PasswordChar = '●';
        AddField(card, Loc.T("Пароль:"), _password);
        AddWide(card, _savePassword);
        AddHint(card, Loc.T("Пароль шифруется мастер-паролем (AES-256-GCM); мастер-пароль не хранится. ") +
                      Loc.T("Изменения кредов и раскладки применяются после переподключения."));
    }

        private void BuildMonitorsSection(StackPanel panel)
    {
        var card = Card(panel, Loc.T("Раскладка экранов"),
            Loc.T("Виртуальный рабочий стол объявляется серверу. Тяните экраны прямо на канвасе — края магнитно прилипают друг к другу."));

        var modes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 0, 0, 8) };
        var auto = Pill(Loc.T("Зеркалировать локальные"), () => SetMonitorMode(false, fromUi: true));
        var custom = Pill(Loc.T("Своя раскладка"), () => SetMonitorMode(true, fromUi: true));
        _modeAuto = auto;
        _modeCustom = custom;
        modes.Children.Add(auto);
        modes.Children.Add(custom);
        card.Children.Add(modes);

        _editor.Height = 260;
        _editor.Margin = new Thickness(0, 0, 0, 10);
        card.Children.Add(_editor);

        _monitorToolbar.Orientation = Orientation.Horizontal;
        _monitorToolbar.Spacing = 6;
        var add = new Button { Content = "+", Theme = GetTheme("SecondaryButton"), Width = 36, Padding = new Thickness(0) };
        add.Click += (_, _) => AddMonitor();
        var remove = new Button { Content = "−", Theme = GetTheme("SecondaryButton"), Width = 36, Padding = new Thickness(0) };
        remove.Click += (_, _) => RemoveSelectedMonitor();
        var copy = new Button { Content = Loc.T("Скопировать локальные"), Theme = GetTheme("GhostButton") };
        copy.Click += (_, _) => FillLocalMonitors();
        var hint = new TextBlock
        {
            Text = Loc.T("двойной клик по экрану — сделать основным"),
            Foreground = new SolidColorBrush(Color.Parse("#6E6E7A")),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        };
        _monitorToolbar.Children.Add(add);
        _monitorToolbar.Children.Add(remove);
        _monitorToolbar.Children.Add(copy);
        _monitorToolbar.Children.Add(hint);
        card.Children.Add(_monitorToolbar);

        card.Children.Add(new TextBlock
        {
            Text = Loc.T("Выбранный экран"),
            Foreground = new SolidColorBrush(Color.Parse("#94949F")),
            FontSize = 11.5,
            Margin = new Thickness(0, 12, 0, 8),
        });

        _monitorFields.Orientation = Orientation.Horizontal;
        _monitorFields.Spacing = 8;
        _monitorFields.Children.Add(LabeledBox("X", _mx));
        _monitorFields.Children.Add(LabeledBox("Y", _my));
        _monitorFields.Children.Add(LabeledBox(Loc.T("Ширина"), _mw));
        _monitorFields.Children.Add(LabeledBox(Loc.T("Высота"), _mh));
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
        _mPrimary.IsCheckedChanged += (_, _) =>
        {
            if (_syncingFields || SelectedRow() is not { } row)
                return;
            row.Primary = _mPrimary.IsChecked == true;
            _editor.Refresh();
        };

        AddHint(card, Loc.T("Минимум 200×200, максимум 8192 по стороне, до 16 мониторов. Раскладка автоматически прижимается к осям (0,0). Изменения вступают после переподключения; смена раскладки может переставить развёрнутые окна на сервере."));
    }
    private ToggleButton? _modeAuto;
    private ToggleButton? _modeCustom;

    private void BuildDisplaySection(StackPanel panel)
    {
        var card = Card(panel, Loc.T("Изображение"), Loc.T("Применяется на лету, без переподключения."));

        var fitRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 0, 0, 10) };
        _fitContain.Theme = GetTheme("PillToggle");
        _fitContain.Content = Loc.T("Contain — вписать с пропорциями");
        _fitContain.Click += (_, _) => SetFit(0);
        _fitStretch.Theme = GetTheme("PillToggle");
        _fitStretch.Content = Loc.T("Stretch — растянуть");
        _fitStretch.Click += (_, _) => SetFit(1);
        fitRow.Children.Add(_fitContain);
        fitRow.Children.Add(_fitStretch);

        var fitLine = new StackPanel();
        fitLine.Children.Add(new TextBlock
        {
            Text = Loc.T("Вписывание"),
            Foreground = new SolidColorBrush(Color.Parse("#94949F")),
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 0, 6),
        });
        fitLine.Children.Add(fitRow);
        card.Children.Add(fitLine);
        AddWide(card, _remoteCursor);

        var overlay = Card(panel, Loc.T("Идентификация RDP"),
            Loc.T("Рамка и ватермарк рисуются поверх изображения и сразу дают понять, что это RDP-сессия."));
        AddWide(overlay, _borderOverlay);

        var colorRow = new StackPanel { Orientation = Orientation.Horizontal };
        _borderColor.TextChanged += (_, _) => UpdateColorSwatch();
        colorRow.Children.Add(_borderColor);
        colorRow.Children.Add(_colorSwatch);

        var pick = new Button
        {
            Content = Loc.T("Палитра…"),
            Theme = GetTheme("SecondaryButton"),
            Width = 110,
            Height = 30,
            Padding = new Thickness(10, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        pick.Click += async (_, _) =>
        {
            var current = ConfigLoader.ParseColor(_borderColor.Text, RgbColor.FromArgb(0xFFFF0000));
            if (await ColorPickerWindow.PickAsync(this, current) is { } color)
                _borderColor.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        };
        colorRow.Children.Add(pick);

        var palette = new WrapPanel { Margin = new Thickness(0, 4, 0, 0), MaxWidth = 420 };
        foreach (var hex in new[] { "#FF3B30", "#FF9F0A", "#46E36B", "#0A84FF", "#BF5AF2", "#64D2FF", "#FFD60A", "#ECECEF" })
        {
            var color = hex;
            var swatch = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Color.Parse(color)),
                Margin = new Thickness(0, 0, 6, 6),
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            swatch.PointerPressed += (_, _) => _borderColor.Text = color;
            palette.Children.Add(swatch);
        }
        AddField(overlay, Loc.T("Цвет рамки/ватермарка:"), colorRow);
        palette.Margin = new Thickness(188, 0, 0, 8);
        overlay.Children.Add(palette);
        AddField(overlay, Loc.T("Толщина рамки (1–16):"), _borderThickness, inputWidth: 76);
        AddField(overlay, Loc.T("Ватермарк:"), _watermark, inputWidth: 260);
        AddHint(overlay, Loc.T("Пустой текст ватермарка = бейдж выключен."));
    }

    private void BuildAudioSection(StackPanel panel)
    {
        var card = Card(panel, Loc.T("Звук"), Loc.T("Вступает в силу после переподключения."));
        AddWide(card, _audio);
        AddWide(card, _mic);
        AddHint(card, Loc.T("Серверы часто запрещают захват микрофона политикой — проверьте политики RDP на машине."));
    }

    private void BuildQualitySection(StackPanel panel)
    {
        var presets = Card(panel, Loc.T("Профиль качества"),
            Loc.T("Пресет задаёт весь набор параметров. Ручная правка любого поля переключает профиль в «Свой»."));
        var presetRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 0, 0, 4) };
        var names = new[] { "LAN", Loc.T("Интернет"), Loc.T("Слабый канал"), Loc.T("Свой") };
        for (var i = 0; i < names.Length; i++)
        {
            var index = i;
            _qualityPills[i] = Pill(names[i], () => ApplyQualityPreset(QualityPresets.All[index]));
            presetRow.Children.Add(_qualityPills[i]);
        }
        presets.Children.Add(presetRow);
        AddHint(presets, Loc.T("LAN: AVC444, 32 бита, 60 FPS. Интернет: AVC420 без эффектов, 30 FPS. ") +
                         Loc.T("Слабый канал: 16 бит, progressive, без звука, 20 FPS."));

        var traffic = Card(panel, Loc.T("Трафик"), Loc.T("Серверные параметры: применяются после переподключения."));
        var depthRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        _depthPills[0] = Pill(Loc.T("32 бита"), () => { SetPillGroup(_depthPills, 0); MarkQualityCustom(); });
        _depthPills[1] = Pill(Loc.T("16 бит"), () => { SetPillGroup(_depthPills, 1); MarkQualityCustom(); });
        depthRow.Children.Add(_depthPills[0]);
        depthRow.Children.Add(_depthPills[1]);
        AddField(traffic, Loc.T("Глубина цвета:"), depthRow);

        var gfxRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var gfxNames = new[] { "AVC444", "AVC420", "Progressive", Loc.T("Выкл.") };
        for (var i = 0; i < gfxNames.Length; i++)
        {
            var index = i;
            _gfxPills[i] = Pill(gfxNames[i], () => { SetPillGroup(_gfxPills, index); MarkQualityCustom(); });
            gfxRow.Children.Add(_gfxPills[i]);
        }
        AddField(traffic, Loc.T("GFX-режим:"), gfxRow);
        AddHint(traffic, Loc.T("AVC444 — лучшее качество; AVC420 — меньше трафик; Progressive — без H.264; Выкл. — только GDI."));

        AddField(traffic, "Frame ack (0–16):", _frameAck, inputWidth: 76);
        AddWide(traffic, _udp);
        AddWide(traffic, _clipboard);

        var reduce = Card(panel, Loc.T("Снижение трафика"),
            Loc.T("Отключает серверные эффекты. Вступает в силу после переподключения."));
        AddWide(reduce, _noWallpaper);
        AddWide(reduce, _noDrag);
        AddWide(reduce, _noAnims);
        AddWide(reduce, _noThemes);
        AddWide(reduce, _fontSmoothing);
        AddWide(reduce, _composition);

        var client = Card(panel, Loc.T("Клиент"), Loc.T("Применяется на лету, без переподключения."));
        AddField(client, Loc.T("Ограничение FPS (10–120):"), _maxFps, inputWidth: 76);

        var scaleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var scaleNames = new[] { Loc.T("Высокое"), Loc.T("Низкое"), "Nearest" };
        for (var i = 0; i < scaleNames.Length; i++)
        {
            var index = i;
            _scalePills[i] = Pill(scaleNames[i], () => { SetPillGroup(_scalePills, index); MarkQualityCustom(); });
            scaleRow.Children.Add(_scalePills[i]);
        }
        AddField(client, Loc.T("Масштабирование:"), scaleRow);
        AddHint(client, Loc.T("FPS ограничивает частоту отрисовки на клиенте, а не сетевой трафик."));
    }

    private void BuildAdvancedSection(StackPanel panel)
    {
        var log = Card(panel, Loc.T("Логирование"));
        var logRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 0, 0, 8) };
        for (var i = 0; i < LogLevels.Length; i++)
        {
            var index = i;
            _logPills[i] = Pill(LogLevelNames[i], () => SetLogLevel(index));
            logRow.Children.Add(_logPills[i]);
        }
        log.Children.Add(logRow);
        AddHint(log, Loc.T("Подробные уровни (trace/debug) замедляют сессию и быстро растят лог."));
    }

    // ------------------------------------------------------------------
    // monitors

        private MonitorRow? SelectedRow() => _editor.Selected;

    private void SetMonitorMode(bool custom, bool fromUi)
    {
        _customMode = custom;
        if (_modeAuto is not null) _modeAuto.IsChecked = !custom;
        if (_modeCustom is not null) _modeCustom.IsChecked = custom;

        if (!custom)
            FillLocalMonitors();
        else if (_monitors.Count == 0)
            AddMonitor();

        _editor.IsEnabled = custom;
        _monitorToolbar.IsEnabled = custom;
        _monitorFields.IsEnabled = custom;
        ErrorText.Text = "";
        _editor.Refresh();
        SyncMonitorFields();
    }

    private void FillLocalMonitors()
    {
        _monitors.Clear();
        var local = LocalMonitors();
        if (local.Count == 0)
            local.Add(new MonitorLayout(0, 0, 1920, 1080, true));
        foreach (var m in local)
            _monitors.Add(new MonitorRow(m));
        NormalizePrimary();
        _editor.Refresh();
        SyncMonitorFields();
    }

    private List<MonitorLayout> LocalMonitors()
    {
        var result = new List<MonitorLayout>();
        foreach (var screen in Screens.All.Take(16))
        {
            var b = screen.Bounds;
            result.Add(new MonitorLayout(b.X, b.Y, b.Width, b.Height, screen.IsPrimary));
        }
        return result;
    }

    private void AddMonitor()
    {
        if (!_customMode)
            return;

        var x = _monitors.Count == 0 ? 0 : _monitors.Max(m => m.X + m.Width);
        var y = _monitors.Count == 0 ? 0 : _monitors.Min(m => m.Y);
        var row = new MonitorRow { X = x, Y = y, Width = 1920, Height = 1080 };
        _monitors.Add(row);
        NormalizePrimary();
        _editor.Refresh();
        _editor.Select(row);
        SyncMonitorFields();
    }

    private void RemoveSelectedMonitor()
    {
        if (!_customMode)
            return;

        var row = _editor.Selected ?? _monitors.LastOrDefault();
        if (row is null)
            return;

        _monitors.Remove(row);
        NormalizePrimary();
        _editor.Select(null);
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
        if (_syncingFields || SelectedRow() is not { })
            return;
        if (!int.TryParse(box.Text, out var value))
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

    private static StackPanel LabeledBox(string label, TextBox box)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        panel.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = new SolidColorBrush(Color.Parse("#7E7E8A")),
            FontSize = 10.5,
            Margin = new Thickness(2, 0, 0, 3),
        });
        box.VerticalAlignment = VerticalAlignment.Center;
        panel.Children.Add(box);
        return panel;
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
        _password.Text = cfg.Password;
        _syncingPassword = false;
        _passwordEdited = false;
        _password.TextChanged += (_, _) =>
        {
            if (!_syncingPassword)
                _passwordEdited = true;
        };

        _savePassword.IsChecked = cfg.SavePassword;

        _customMode = string.Equals(cfg.MonitorsMode, "custom", StringComparison.OrdinalIgnoreCase);
        if (_customMode && cfg.CustomMonitors is { Count: > 0 })
        {
            _monitors.Clear();
            foreach (var m in cfg.CustomMonitors)
                _monitors.Add(new MonitorRow { X = m.X, Y = m.Y, Width = m.Width, Height = m.Height, Primary = m.Primary });
            NormalizePrimary();
        }
        else
        {
            FillLocalMonitors();
        }
        SetMonitorMode(_customMode, fromUi: false);

        SetFit(string.Equals(cfg.FitMode, "stretch", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
        _remoteCursor.IsChecked = cfg.RemoteCursor;
        _borderOverlay.IsChecked = cfg.BorderOverlay;
        _borderColor.Text = cfg.BorderColor;
        UpdateColorSwatch();
        _borderThickness.Text = Math.Clamp(cfg.BorderThickness, 1, 16).ToString();
        _watermark.Text = cfg.WatermarkText;

        _mic.IsChecked = cfg.Microphone;
        _audio.IsChecked = cfg.Audio;

        _syncingQuality = true;
        SyncQualityControls(cfg);
        _syncingQuality = false;
        WireQualityEvents();

        var logIndex = Array.IndexOf(LogLevels, cfg.LogLevel?.ToLowerInvariant() ?? "info");
        SetLogLevel(logIndex < 0 ? 2 : logIndex);

        _borderColor.TextChanged += (_, _) => MarkQualityCustom();
    }

    private void WireQualityEvents()
    {
        _frameAck.TextChanged += (_, _) => MarkQualityCustom();
        _maxFps.TextChanged += (_, _) => MarkQualityCustom();

        foreach (var check in new[] { _udp, _clipboard, _audio, _noWallpaper, _noDrag, _noAnims,
                                      _noThemes, _fontSmoothing, _composition })
        {
            check.IsCheckedChanged += (_, _) => MarkQualityCustom();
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

    private void UpdateColorSwatch()
    {
        var color = ConfigLoader.ParseColor(_borderColor.Text, RgbColor.FromArgb(0xFFFF0000));
        _colorSwatch.Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
    }

    // ------------------------------------------------------------------
    // collect / actions

    private ConnectionProfile? CollectValues()
    {
        var monitors = new List<MonitorLayout>();

        if (_customMode)
        {
            if (_monitors.Count == 0)
                return Fail(Loc.T("Раскладка пуста: добавьте хотя бы один монитор."), 1);
            if (_monitors.Count > 16)
                return Fail(Loc.T("Не больше 16 мониторов (лимит RDP)."), 1);
            if (_monitors.Any(m => m.Width < 200 || m.Height < 200))
                return Fail(Loc.T("Все мониторы должны быть не меньше 200×200."), 1);
            if (_monitors.Any(m => m.Width > 8192 || m.Height > 8192))
                return Fail(Loc.T("Монитор больше 8192 по стороне — сервер такое не примет."), 1);

            var bboxW = _monitors.Max(m => m.X + m.Width) - _monitors.Min(m => m.X);
            var bboxH = _monitors.Max(m => m.Y + m.Height) - _monitors.Min(m => m.Y);
            if (bboxW > 32760 || bboxH > 32760)
                return Fail(Loc.T("Виртуальный десктоп больше 32760 по стороне."), 1);

            NormalizePrimary();
            monitors.AddRange(ConfigLoader.NormalizeLayout(
                _monitors.Select(m => new MonitorLayout(m.X, m.Y, m.Width, m.Height, m.Primary))));
        }

        if (string.IsNullOrWhiteSpace(_host.Text))
            return Fail(Loc.T("Поле «Сервер» обязательно."), 0);
        if (!int.TryParse(_port.Text?.Trim(), out var port) || port is < 1 or > 65535)
            return Fail(Loc.T("Порт должен быть числом 1–65535."), 0);
        if (!int.TryParse(_borderThickness.Text?.Trim(), out var thickness) || thickness is < 1 or > 16)
            return Fail(Loc.T("Толщина рамки должна быть числом 1–16."), 2);
        if (!int.TryParse(_frameAck.Text?.Trim(), out var frameAck) || frameAck is < 0 or > 16)
            return Fail(Loc.T("Frame ack должен быть числом 0–16."), 3);
        if (!int.TryParse(_maxFps.Text?.Trim(), out var maxFps) || maxFps is < 10 or > 120)
            return Fail(Loc.T("FPS должен быть числом 10–120."), 3);
        if (_borderOverlay.IsChecked == true && !IsValidColor(_borderColor.Text))
            return Fail(Loc.T("Цвет рамки не распознан: используйте формат #RRGGBB (например #FF3B30)."), 2);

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

        // When the vault is locked the password field is empty even though the
        // profile still has an encrypted blob. Do not replace the runtime
        // password with that blank value unless the user actually edited it.
        var password = _passwordEdited ? (_password.Text ?? "") : _target.Password;

        return new ConnectionProfile
        {
            Id = _target.Id,
            Name = _name.Text?.Trim() ?? "",
            Host = _host.Text?.Trim() ?? "",
            Port = port,
            Domain = _domain.Text?.Trim() ?? "",
            Username = _user.Text?.Trim() ?? "",
            Password = password,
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
            BorderColor = _borderColor.Text?.Trim() ?? "",
            BorderThickness = thickness,
            WatermarkText = _watermark.Text?.Trim() ?? "",
            WindowLayouts = _target.WindowLayouts,
        };
    }

    private ConnectionProfile? Fail(string message, int section)
    {
        SelectSection(section);
        ErrorText.Text = message;
        return null;
    }

    private static bool IsValidColor(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        if (!trimmed.StartsWith('#'))
            return false;

        var hex = trimmed[1..];
        return hex.Length is 3 or 6 or 8 &&
               hex.All(c => Uri.IsHexDigit(c));
    }

    private bool TargetStillExists() =>
        _controller.Root.Connections.Any(p => string.Equals(p.Id, _target.Id, StringComparison.Ordinal));

    /// <summary>
    /// Loads the saved password from the vault before the profile is rebuilt.
    /// While the vault is locked the password field is empty; applying the
    /// profile in that state would replace the runtime password with a blank
    /// value and reconnect without credentials.
    /// </summary>
    private async Task<bool> EnsureStoredPasswordLoadedAsync()
    {
        // never overwrite a password the user is typing right now
        if (_passwordEdited)
            return true;
        if (!_target.SavePassword || !string.IsNullOrEmpty(_target.Password))
            return true;
        if (string.IsNullOrEmpty(_target.PasswordEncrypted) &&
            string.IsNullOrEmpty(_target.LegacyPassword))
            return true;

        if (!await _controller.EnsureVaultUnlockedAsync(this))
            return false;

        // AfterUnlock() decrypted _target.Password; show it in the field too.
        _syncingPassword = true;
        _password.Text = _target.Password;
        _syncingPassword = false;
        _passwordEdited = false;
        return true;
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (_isActive && !await EnsureStoredPasswordLoadedAsync())
        {
            await MessageWindow.InfoAsync(this, "RabbitRDP",
                Loc.T("Пароль сохранён, но заблокирован мастер-паролем. Введите мастер-пароль, чтобы сохранить настройки."));
            return;
        }

        var cfg = CollectValues();
        if (cfg is null)
            return;

        if (!TargetStillExists())
        {
            await MessageWindow.InfoAsync(this, "RabbitRDP",
                Loc.T("Эта машина уже удалена — изменения не сохранены."));
            Close();
            return;
        }

        if (cfg.SavePassword && cfg.PasswordDirty &&
            !await _controller.EnsureVaultUnlockedAsync(this))
        {
            await MessageWindow.InfoAsync(this, "RabbitRDP",
                Loc.T("Пароль не сохранён: не введён мастер-пароль."));
            return;
        }

        _controller.ApplyProfile(cfg, _isActive);
        Close();
    }

    private async void Apply_Click(object? sender, RoutedEventArgs e)
    {
        if (_isActive && !await EnsureStoredPasswordLoadedAsync())
        {
            await MessageWindow.InfoAsync(this, "RabbitRDP",
                Loc.T("Пароль сохранён, но заблокирован мастер-паролем. Введите мастер-пароль, чтобы применить настройки."));
            return;
        }

        var cfg = CollectValues();
        if (cfg is null)
            return;

        if (!TargetStillExists())
        {
            await MessageWindow.InfoAsync(this, "RabbitRDP",
                Loc.T("Эта машина уже удалена — изменения не сохранены."));
            Close();
            return;
        }

        if (cfg.SavePassword && cfg.PasswordDirty &&
            !await _controller.EnsureVaultUnlockedAsync(this))
        {
            await MessageWindow.InfoAsync(this, "RabbitRDP",
                Loc.T("Пароль не сохранён: не введён мастер-пароль."));
            return;
        }

        var previous = _controller.Config;
        var requiresReconnect = ConfigLoader.RequiresReconnect(previous, cfg);
        _controller.ApplyProfile(cfg, _isActive);
        Log.WriteRaw("INFO", _isActive
            ? (requiresReconnect
                ? "settings: apply & reconnect requested"
                : "settings: apply with live layout")
            : "settings: inactive profile saved");
        Close();
        if (!_isActive)
            return;

        if (requiresReconnect)
            _controller.Reconnect(cfg);
        else
            _ = _controller.ApplyLayoutOrReconnectAsync(cfg, "settings");
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

}
