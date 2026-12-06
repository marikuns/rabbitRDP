using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using RabbitRDP.Avalonia.Controls;
using Rdp.Shared;

namespace RabbitRDP.Avalonia;

/// <summary>Application-wide options: auto-connect, debug preview, control-bar buttons.</summary>
public sealed partial class GlobalSettingsWindow : Window
{
    private readonly AppController _controller;
    private readonly List<ControlBarButtonState> _buttons;

    /// <summary>Parameterless constructor for the XAML runtime loader.</summary>
    public GlobalSettingsWindow()
        : this(new AppController(System.IO.Path.Combine(AppContext.BaseDirectory, "config.json"))) { }

    public GlobalSettingsWindow(AppController controller)
    {
        InitializeComponent();
        WindowFrameBehavior.Attach(this, Frame);

        _controller = controller;
        AutoConnectCheck.IsChecked = controller.Root.AutoConnectLast;
        DebugPreviewCheck.IsChecked = controller.Root.DebugPreview;
        _buttons = ControlBarButtonCatalog.Normalize(controller.Root.ControlBarButtons);
        BuildButtonRows();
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

    private static ControlTheme GetTheme(string key)
    {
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

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        _controller.Root.AutoConnectLast = AutoConnectCheck.IsChecked == true;
        _controller.Root.DebugPreview = DebugPreviewCheck.IsChecked == true;
        _controller.Root.ControlBarButtons = ControlBarButtonCatalog.Normalize(_buttons);
        _controller.SaveRoot();
        _controller.ApplyControlBarButtons();
        _controller.ApplyDebugPreview(_controller.Root.DebugPreview);

        Log.WriteRaw("INFO",
            $"global settings: autoConnectLast={_controller.Root.AutoConnectLast}, " +
            $"debugPreview={_controller.Root.DebugPreview}, " +
            $"controlBarButtons={_controller.Root.ControlBarButtons?.Count ?? 0}");

        Close(true);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
