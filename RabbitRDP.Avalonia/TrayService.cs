using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Rdp.Shared;

namespace RabbitRDP.Avalonia;

/// <summary>
/// System tray icon and menu. Creation is best-effort: environments without a
/// tray (some Linux desktops without StatusNotifier) keep running without it.
/// </summary>
internal sealed class TrayService : IDisposable
{
    private readonly TrayIcon? _tray;

    public TrayService(Window window, Action quit, Action openLicense)
    {
        try
        {
            using var iconStream =
                AssetLoader.Open(new Uri("avares://RabbitRDP.Avalonia/Assets/favicon.png"));

            var tray = new TrayIcon
            {
                Icon = new WindowIcon(iconStream),
                ToolTipText = "RabbitRDP",
            };

            var menu = new NativeMenu();
            menu.Items.Add(Item("Подключения…", () => Show(window)));
            menu.Items.Add(Item("Лицензия…", openLicense));
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(Item("Выход", quit));
            tray.Menu = menu;
            tray.Clicked += (_, _) => Show(window);
            tray.IsVisible = true;

            _tray = tray;
        }
        catch (Exception ex)
        {
            Log.WriteRaw("WARN", $"tray is not available: {ex.Message}");
        }
    }

    public bool IsAvailable => _tray is not null;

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
        if (_tray is null)
            return;

        _tray.IsVisible = false;
        _tray.Dispose();
    }
}
