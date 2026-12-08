using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using Rdp.Shared;
using RabbitRDP.Localization;

namespace RabbitRDP;

/// <summary>
/// System tray icon and menu. Creation is best-effort: environments without a
/// tray (some Linux desktops without StatusNotifier) keep running without it.
/// </summary>
internal sealed class TrayService : IDisposable
{
    private readonly TrayIcon? _tray;
    private readonly Window _window;
    private readonly Action _quit;
    private readonly Action _openLicense;
    private readonly NativeMenu _menu = new();

    public TrayService(Window window, Action quit, Action openLicense)
    {
        _window = window;
        _quit = quit;
        _openLicense = openLicense;

        try
        {
            using var iconStream =
                AssetLoader.Open(new Uri("avares://RabbitRDP/Assets/favicon.png"));

            var tray = new TrayIcon
            {
                Icon = new WindowIcon(iconStream),
                ToolTipText = "RabbitRDP",
            };

            BuildMenu();
            tray.Menu = _menu;
            tray.Clicked += (_, _) => Show(_window);
            tray.IsVisible = true;

            _tray = tray;
            Loc.LanguageChanged += OnLanguageChanged;
        }
        catch (Exception ex)
        {
            Log.WriteRaw("WARN", $"tray is not available: {ex.Message}");
        }
    }

    public bool IsAvailable => _tray is not null;

    private void OnLanguageChanged() => Dispatcher.UIThread.Post(BuildMenu);

    private void BuildMenu()
    {
        _menu.Items.Clear();
        _menu.Items.Add(Item(Loc.T("Подключения…"), () => Show(_window)));
        _menu.Items.Add(Item(Loc.T("Лицензия…"), _openLicense));
        _menu.Items.Add(new NativeMenuItemSeparator());
        _menu.Items.Add(Item(Loc.T("Выход"), _quit));
    }

    private static NativeMenuItem Item(string header, Action action)
    {
        var item = new NativeMenuItem(header);
        item.Click += (_, _) => action();
        return item;
    }

    private static void Show(Window window)
    {
        if (!window.IsVisible)
            window.Show();

        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;

        window.Activate();
    }

    public void Dispose()
    {
        Loc.LanguageChanged -= OnLanguageChanged;

        if (_tray is null)
            return;

        _tray.IsVisible = false;
        _tray.Dispose();
    }
}
