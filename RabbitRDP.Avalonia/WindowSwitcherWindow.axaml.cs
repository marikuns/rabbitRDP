using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace RabbitRDP.Avalonia;

/// <summary>Topmost panel listing RabbitRDP monitor windows; shown on a long hotkey press.</summary>
public sealed partial class WindowSwitcherWindow : Window
{
    private readonly IReadOnlyList<MonitorWindow> _windows;
    private readonly Action<MonitorWindow> _activate;
    private bool _closing;
    private bool _activated;

    /// <summary>Parameterless constructor for the XAML runtime loader.</summary>
    public WindowSwitcherWindow()
        : this(Array.Empty<MonitorWindow>(), _ => { })
    {
    }

    public WindowSwitcherWindow(IReadOnlyList<MonitorWindow> windows,
                                Action<MonitorWindow> activate)
    {
        InitializeComponent();
        _windows = windows;
        _activate = activate;
        BuildRows();

        Opened += (_, _) =>
            Dispatcher.UIThread.Post(PositionOnCursorScreen, DispatcherPriority.Loaded);
        Activated += (_, _) => _activated = true;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                ClosePanel();
            }
        };
        Deactivated += (_, _) =>
        {
            if (_activated)
                ClosePanel();
        };
    }

    private void BuildRows()
    {
        WindowList.Children.Clear();
        foreach (var window in _windows)
        {
            var row = new Border
            {
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 7, 8, 7),
                Margin = new Thickness(0, 1, 0, 1),
                Cursor = new Cursor(StandardCursorType.Hand),
            };

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            };

            var badge = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(7),
                Background = GetBrush("Surface2"),
                Margin = new Thickness(0, 0, 10, 0),
                Child = new TextBlock
                {
                    Text = (window.Index + 1).ToString(),
                    Foreground = GetBrush("Accent"),
                    FontSize = 12,
                    FontWeight = FontWeight.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            Grid.SetColumn(badge, 0);
            grid.Children.Add(badge);

            var title = new TextBlock
            {
                Text = window.DisplayTitle,
                Foreground = GetBrush("Text"),
                FontSize = 12.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(title, 1);
            grid.Children.Add(title);

            var state = new TextBlock
            {
                Text = StateText(window),
                Foreground = GetBrush(window.WindowState == WindowState.Minimized
                    ? "Muted"
                    : window.IsFullscreen ? "Accent" : "Text"),
                FontSize = 11,
                Margin = new Thickness(10, 0, 2, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(state, 2);
            grid.Children.Add(state);

            row.Child = grid;
            row.PointerEntered += (_, _) => row.Background = GetBrush("Surface2");
            row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
            row.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                ClosePanel();
                _activate(window);
            };
            WindowList.Children.Add(row);
        }
    }

    private static string StateText(MonitorWindow window) =>
        window.WindowState == WindowState.Minimized ? "свёрнуто"
        : window.IsFullscreen ? "fullscreen"
        : "окно";

    private void PositionOnCursorScreen()
    {
        Screen? screen;
        if (Platform.WindowPlacementService.TryGetCursorPosition(out var cursor))
            screen = Screens.ScreenFromPoint(cursor) ?? Screens.Primary;
        else
            screen = Screens.Primary;

        if (screen is null)
            return;

        var scaling = screen.Scaling <= 0 ? 1 : screen.Scaling;
        var width = Math.Max(1, (int)Math.Round(Bounds.Width * scaling));
        var height = Math.Max(1, (int)Math.Round(Bounds.Height * scaling));
        var x = screen.Bounds.X + Math.Max(0, (screen.Bounds.Width - width) / 2);
        var y = screen.Bounds.Y + Math.Max(0, (screen.Bounds.Height - height) / 2);
        Position = new PixelPoint(x, y);
        Opacity = 1;
    }

    private void ClosePanel()
    {
        if (_closing)
            return;
        _closing = true;
        Close();
    }

    private static IBrush GetBrush(string key) =>
        Application.Current?.FindResource(key) as IBrush ?? Brushes.Transparent;
}
