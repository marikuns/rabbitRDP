using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RabbitRDP;

/// <summary>Application-wide options (auto-connect, debug preview, control-bar buttons).</summary>
internal partial class GlobalSettingsWindow : Window
{
    private readonly WpfAppController _controller;
    private readonly List<ControlBarButtonState> _buttons;
    private readonly Dictionary<string, string> _hotkeys;
    private string? _capturingHotkey;

    private ControlBarButtonState? _dragState;
    private Point _dragStart;
    private Border? _dragGhost;

    private GlobalSettingsWindow(WpfAppController controller)
    {
        InitializeComponent();
        _controller = controller;
        PopulateLanguageOptions();
        AutoConnectCheck.IsChecked = controller.Root.AutoConnectLast;
        DebugPreviewCheck.IsChecked = controller.Root.DebugPreview;
        _buttons = ControlBarButtonCatalog.Normalize(controller.Root.ControlBarButtons);
        _hotkeys = HotkeyCatalog.Normalize(controller.Root.Hotkeys);
        BuildButtonRows();
        BuildHotkeyRows();
        SelectTab(GeneralTabButton);
    }

    private sealed record LanguageChoice(string Code, string Name);

    private void PopulateLanguageOptions()
    {
        var choices = new List<LanguageChoice> { new("", Loc.T("global.languageAuto")) };
        foreach (var language in Loc.AvailableLanguages)
            choices.Add(new LanguageChoice(language.Code, language.Name));

        LanguageCombo.ItemsSource = choices;
        LanguageCombo.DisplayMemberPath = nameof(LanguageChoice.Name);

        var current = _controller.Root.Language ?? "";
        LanguageCombo.SelectedItem = choices.FirstOrDefault(c =>
                                         string.Equals(c.Code, current, StringComparison.OrdinalIgnoreCase))
                                     ?? choices[0];
    }

    public static void ShowDialog(WpfAppController controller, Window? owner) =>
        new GlobalSettingsWindow(controller) { Owner = owner }.ShowDialog();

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
                Tag = state,
                AllowDrop = true,
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(4, 2, 4, 2),
                Margin = new Thickness(0, 1, 0, 1),
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var grip = new TextBlock
            {
                Text = "⠿",
                FontSize = 14,
                Foreground = (Brush)FindResource("Muted"),
                Cursor = Cursors.SizeAll,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                ToolTip = Loc.T("global.buttons.dragHint"),
            };
            Grid.SetColumn(grip, 0);
            grid.Children.Add(grip);

            var check = new CheckBox
            {
                Style = (Style)FindResource("DarkCheckBox"),
                Content = Loc.T(definition.LabelKey),
                IsChecked = state.Visible || definition.AlwaysVisible,
                IsEnabled = !definition.AlwaysVisible,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = definition.AlwaysVisible
                    ? Loc.T("global.buttons.alwaysVisibleHint")
                    : Loc.T("global.buttons.showHint"),
            };
            check.Checked += (_, _) => state.Visible = true;
            check.Unchecked += (_, _) => state.Visible = false;
            Grid.SetColumn(check, 1);
            grid.Children.Add(check);

            var up = SmallButton("▲", index > 0);
            up.Click += (_, _) => MoveButton(index, -1);
            Grid.SetColumn(up, 2);
            grid.Children.Add(up);

            var down = SmallButton("▼", index < _buttons.Count - 1);
            down.Click += (_, _) => MoveButton(index, 1);
            Grid.SetColumn(down, 3);
            grid.Children.Add(down);

            var insertLine = new Border
            {
                Height = 2,
                Background = (Brush)FindResource("Accent"),
                CornerRadius = new CornerRadius(1),
                Visibility = Visibility.Collapsed,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(2, 0, 2, 0),
                IsHitTestVisible = false,
            };

            var rowGrid = new Grid();
            rowGrid.Children.Add(grid);
            rowGrid.Children.Add(insertLine);
            row.Child = rowGrid;

            row.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (e.ChangedButton != MouseButton.Left || IsInteractive(e.OriginalSource))
                    return;
                _dragState = state;
                _dragStart = e.GetPosition(row);
            };
            row.PreviewMouseLeftButtonUp += (_, _) => _dragState = null;
            row.MouseMove += (_, e) =>
            {
                if (!ReferenceEquals(_dragState, state) ||
                    e.LeftButton != MouseButtonState.Pressed)
                    return;
                var point = e.GetPosition(row);
                if (Math.Abs(point.X - _dragStart.X) < 5 &&
                    Math.Abs(point.Y - _dragStart.Y) < 5)
                    return;

                _dragState = null;
                _dragGhost = CreateGhost(row);
                DragLayer.Children.Add(_dragGhost);
                UpdateGhostPosition(Mouse.GetPosition(DragLayer));
                var data = new DataObject(typeof(ControlBarButtonState), state);
                try
                {
                    DragDrop.DoDragDrop(row, data, DragDropEffects.Move);
                }
                finally
                {
                    RemoveGhost();
                }
            };

            row.DragOver += (_, e) =>
            {
                UpdateGhostPosition(e.GetPosition(DragLayer));
                var source = e.Data.GetData(typeof(ControlBarButtonState)) as ControlBarButtonState;
                if (source is null || ReferenceEquals(source, state))
                {
                    insertLine.Visibility = Visibility.Collapsed;
                    row.Background = Brushes.Transparent;
                    e.Effects = DragDropEffects.None;
                    e.Handled = true;
                    return;
                }

                var placeAfter = e.GetPosition(row).Y > row.ActualHeight / 2;
                insertLine.VerticalAlignment = placeAfter
                    ? VerticalAlignment.Bottom
                    : VerticalAlignment.Top;
                insertLine.Visibility = Visibility.Visible;
                row.Background = (Brush)FindResource("Surface2");
                e.Effects = DragDropEffects.Move;
                e.Handled = true;
            };
            row.DragLeave += (_, _) =>
            {
                insertLine.Visibility = Visibility.Collapsed;
                row.Background = Brushes.Transparent;
            };
            row.Drop += (_, e) =>
            {
                insertLine.Visibility = Visibility.Collapsed;
                row.Background = Brushes.Transparent;
                if (e.Data.GetData(typeof(ControlBarButtonState)) is not ControlBarButtonState source ||
                    row.Tag is not ControlBarButtonState target ||
                    ReferenceEquals(source, target))
                    return;

                var sourceIndex = _buttons.IndexOf(source);
                var targetIndex = _buttons.IndexOf(target);
                if (sourceIndex < 0 || targetIndex < 0)
                    return;

                var placeAfter = e.GetPosition(row).Y > row.ActualHeight / 2;
                _buttons.RemoveAt(sourceIndex);
                if (sourceIndex < targetIndex)
                    targetIndex--;
                if (placeAfter)
                    targetIndex++;

                targetIndex = Math.Clamp(targetIndex, 0, _buttons.Count);
                _buttons.Insert(targetIndex, source);
                BuildButtonRows();
                e.Handled = true;
            };

            ButtonsList.Children.Add(row);
        }
    }

    private static bool IsInteractive(object? source)
    {
        var current = source as DependencyObject;
        while (current is not null)
        {
            if (current is ButtonBase)
                return true;
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
    }

    private Border CreateGhost(Border row)
    {
        return new Border
        {
            Width = Math.Max(1, row.ActualWidth),
            Height = Math.Max(1, row.ActualHeight),
            Background = (Brush)FindResource("Surface"),
            BorderBrush = (Brush)FindResource("Accent"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Opacity = 0.7,
            IsHitTestVisible = false,
            Child = new Rectangle
            {
                Fill = new VisualBrush(row)
                {
                    Stretch = Stretch.Fill,
                    AutoLayoutContent = false,
                },
            },
        };
    }

    private void UpdateGhostPosition(Point cursor)
    {
        if (_dragGhost is null)
            return;
        Canvas.SetLeft(_dragGhost, cursor.X + 14);
        Canvas.SetTop(_dragGhost, cursor.Y + 10);
    }

    private void RemoveGhost()
    {
        if (_dragGhost is null)
            return;
        DragLayer.Children.Remove(_dragGhost);
        _dragGhost = null;
    }

    private Button SmallButton(string glyph, bool enabled) => new()
    {
        Content = glyph,
        Width = 30,
        Height = 26,
        Margin = new Thickness(4, 0, 0, 0),
        Padding = new Thickness(0),
        FontSize = 10,
        Focusable = false,
        IsEnabled = enabled,
        Style = (Style)FindResource("SecondaryButton"),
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

    private void GeneralTab_Click(object sender, RoutedEventArgs e) => SelectTab(GeneralTabButton);

    private void ButtonsTab_Click(object sender, RoutedEventArgs e) => SelectTab(ButtonsTabButton);

    private void HotkeysTab_Click(object sender, RoutedEventArgs e) => SelectTab(HotkeysTabButton);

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
            panel.Visibility = isActive ? Visibility.Visible : Visibility.Collapsed;
            button.Style = (Style)FindResource(isActive ? "SecondaryButton" : "GhostButton");
            button.Foreground = (Brush)FindResource(isActive ? "AccentText" : "Muted");
            button.Background = (Brush)FindResource(isActive ? "Accent" : "Transparent");
        }
    }

    // ------------------------------------------------------------------
    // hotkeys

    private void BuildHotkeyRows()
    {
        HotkeysList.Children.Clear();
        SetHotkeyStatus("");

        foreach (var definition in HotkeyCatalog.All)
        {
            var actionId = definition.Id;
            var capturing = string.Equals(_capturingHotkey, actionId, StringComparison.OrdinalIgnoreCase);

            var row = new Border
            {
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(4, 3, 4, 3),
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var label = new TextBlock
            {
                Text = Loc.T(definition.LabelKey),
                Foreground = (Brush)FindResource("Text"),
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);

            var gestureBorder = new Border
            {
                Background = (Brush)FindResource("Surface2"),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = capturing
                        ? Loc.T("global.hotkeys.capture")
                        : _hotkeys.TryGetValue(actionId, out var value) ? value : definition.Default,
                    Foreground = (Brush)FindResource(capturing ? "Accent" : "Text"),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 12,
                },
            };
            Grid.SetColumn(gestureBorder, 1);
            grid.Children.Add(gestureBorder);

            var change = TextButton(capturing
                ? Loc.T("global.hotkeys.cancel")
                : Loc.T("global.hotkeys.change"));
            change.Click += (_, _) =>
            {
                _capturingHotkey = capturing ? null : actionId;
                BuildHotkeyRows();
                Focus();
            };
            Grid.SetColumn(change, 2);
            grid.Children.Add(change);

            var reset = TextButton(Loc.T("global.hotkeys.reset"), secondary: false);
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

            row.Child = grid;
            HotkeysList.Children.Add(row);
        }
    }

    private Button TextButton(string text, bool secondary = true) => new()
    {
        Content = text,
        Height = 26,
        MinWidth = 30,
        Padding = new Thickness(10, 0, 10, 0),
        Margin = new Thickness(6, 0, 0, 0),
        FontSize = 11.5,
        Focusable = false,
        Style = (Style)FindResource(secondary ? "SecondaryButton" : "GhostButton"),
    };

    private void ResetHotkeys_Click(object sender, RoutedEventArgs e)
    {
        var defaults = HotkeyCatalog.CreateDefaults();
        foreach (var pair in defaults)
            _hotkeys[pair.Key] = pair.Value;
        _capturingHotkey = null;
        BuildHotkeyRows();
    }

    private void SetHotkeyStatus(string text) => HotkeyStatus.Text = text;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (_capturingHotkey is null)
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            _capturingHotkey = null;
            BuildHotkeyRows();
            return;
        }

        if (key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;

        var gesture = new HotkeyGesture(
            (Keyboard.Modifiers & ModifierKeys.Control) != 0,
            (Keyboard.Modifiers & ModifierKeys.Alt) != 0,
            (Keyboard.Modifiers & ModifierKeys.Shift) != 0,
            (Keyboard.Modifiers & ModifierKeys.Windows) != 0,
            KeyInterop.VirtualKeyFromKey(key));

        if (!gesture.IsValid)
        {
            SetHotkeyStatus(Loc.T("global.hotkeys.invalid"));
            return;
        }

        var actionId = _capturingHotkey;
        var text = gesture.Format();
        var conflict = _hotkeys.FirstOrDefault(pair =>
            !string.Equals(pair.Key, actionId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(pair.Value, text, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrEmpty(conflict.Key))
        {
            var definition = HotkeyCatalog.Find(conflict.Key);
            SetHotkeyStatus(string.Format(
                Loc.T("global.hotkeys.conflict"),
                Loc.T(definition?.LabelKey ?? conflict.Key)));
            return;
        }

        _hotkeys[actionId] = text;
        _capturingHotkey = null;
        BuildHotkeyRows();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _controller.Root.AutoConnectLast = AutoConnectCheck.IsChecked == true;
        _controller.Root.Language = (LanguageCombo.SelectedItem as LanguageChoice)?.Code ?? "";
        _controller.ApplyDebugPreview(DebugPreviewCheck.IsChecked == true);
        _controller.Root.ControlBarButtons = ControlBarButtonCatalog.Normalize(_buttons);
        _controller.Root.Hotkeys = HotkeyCatalog.Normalize(_hotkeys);
        _controller.ApplyControlBarButtons();
        _controller.SaveRoot();
        Loc.SetLanguage(_controller.Root.Language);
        Log.WriteRaw("INFO",
            $"global settings: autoConnectLast={_controller.Root.AutoConnectLast}, " +
            $"language='{_controller.Root.Language}', " +
            $"debugPreview={_controller.Root.DebugPreview}, " +
            $"controlBarButtons={_controller.Root.ControlBarButtons?.Count ?? 0}");
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
