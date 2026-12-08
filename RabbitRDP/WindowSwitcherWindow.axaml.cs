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
using RabbitRDP.Localization;

namespace RabbitRDP;

/// <summary>Topmost panel listing RabbitRDP monitor windows; shown on a long hotkey press.</summary>
public sealed partial class WindowSwitcherWindow : Window
{
    private const double PreviewMaxWidth = 300;
    private const double PreviewMaxHeight = 220;

    private readonly IReadOnlyList<MonitorWindow> _windows;
    private readonly Action<MonitorWindow> _activate;
    private readonly DispatcherTimer _previewTimer;
    private readonly List<(Image Image, TextBlock Placeholder, MonitorWindow Window)> _previews = new();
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

        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _previewTimer.Tick += (_, _) => RefreshPreviews();

        BuildRows();

        Opened += (_, _) =>
        {
            Dispatcher.UIThread.Post(PositionOnCursorScreen, DispatcherPriority.Loaded);
            _previewTimer.Start();
        };
        Closed += (_, _) => _previewTimer.Stop();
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
        _previews.Clear();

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
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            };

            var preview = CreatePreview(window);
            Grid.SetColumn(preview, 0);
            grid.Children.Add(preview);

            var info = new StackPanel
            {
                Margin = new Thickness(12, 0, 2, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 4,
            };

            var titleRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            };

            var badge = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(6),
                Background = GetBrush("Surface2"),
                Child = new TextBlock
                {
                    Text = (window.Index + 1).ToString(),
                    Foreground = GetBrush("Accent"),
                    FontSize = 11.5,
                    FontWeight = FontWeight.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            Grid.SetColumn(badge, 0);
            titleRow.Children.Add(badge);

            var title = new TextBlock
            {
                Text = window.DisplayTitle,
                Foreground = GetBrush("Text"),
                FontSize = 13,
                FontWeight = FontWeight.SemiBold,
                Margin = new Thickness(8, 0, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(title, 1);
            titleRow.Children.Add(title);

            info.Children.Add(titleRow);
            info.Children.Add(new TextBlock
            {
                Text = StateText(window),
                Foreground = GetBrush(window.WindowState == WindowState.Minimized
                    ? "Muted"
                    : window.IsFullscreen ? "Accent" : "Text"),
                FontSize = 11.5,
                Margin = new Thickness(32, 0, 0, 0),
            });

            Grid.SetColumn(info, 1);
            grid.Children.Add(info);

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

    private Border CreatePreview(MonitorWindow window)
    {
        var source = window.PreviewSource;
        var size = PreviewSize(source);

        var image = new Image
        {
            Source = source,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            IsVisible = source is not null,
        };
        var placeholder = new TextBlock
        {
            Text = Loc.T("нет кадра"),
            Foreground = GetBrush("Muted"),
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = source is null,
        };

        var content = new Grid();
        content.Children.Add(image);
        content.Children.Add(placeholder);

        var preview = new Border
        {
            Width = size.Width,
            Height = size.Height,
            Background = GetBrush("Surface2"),
            BorderBrush = GetBrush("Border"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Center,
            Child = content,
        };

        _previews.Add((image, placeholder, window));
        return preview;
    }

    private static Size PreviewSize(IImage? source)
    {
        if (source is null || source.Size.Width <= 0 || source.Size.Height <= 0)
            return new Size(PreviewMaxWidth, Math.Round(PreviewMaxWidth * 9 / 16));

        var scale = Math.Min(PreviewMaxWidth / source.Size.Width,
                             PreviewMaxHeight / source.Size.Height);
        return new Size(Math.Max(1, Math.Round(source.Size.Width * scale)),
                        Math.Max(1, Math.Round(source.Size.Height * scale)));
    }

    private void RefreshPreviews()
    {
        foreach (var (image, placeholder, window) in _previews)
        {
            var source = window.PreviewSource;
            if (!ReferenceEquals(image.Source, source))
                image.Source = source;

            image.IsVisible = source is not null;
            placeholder.IsVisible = source is null;
            if (source is not null)
                image.InvalidateVisual();
        }
    }

    private static string StateText(MonitorWindow window) =>
        window.WindowState == WindowState.Minimized ? Loc.T("свёрнуто")
        : window.IsFullscreen ? "fullscreen"
        : Loc.T("окно");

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
