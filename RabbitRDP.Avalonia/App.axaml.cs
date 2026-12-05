using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace RabbitRDP.Avalonia;

public partial class App : Application
{
    private TrayService? _tray;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // The tray owns the lifetime: closing the window hides it instead of
            // quitting. When the platform has no tray, closing still exits.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            var window = new MainWindow();
            desktop.MainWindow = window;

            _tray = new TrayService(window, () => desktop.Shutdown(), () => ShowWindow(window));
            if (_tray.IsAvailable)
            {
                window.Closing += (_, e) =>
                {
                    e.Cancel = true;
                    window.Hide();
                };
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void ShowWindow(Window window)
    {
        if (!window.IsVisible)
            window.Show();

        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;

        window.Activate();
    }
}
