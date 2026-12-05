using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using RabbitRDP.Licensing;
using Rdp.Shared;

namespace RabbitRDP.Avalonia;

public partial class App : Application
{
    private TrayService? _tray;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            InitializeLicense();

            // The tray owns the lifetime: closing the window hides it instead of
            // quitting. When the platform has no tray, closing still exits.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            var controller = new AppController(ConfigPath());
            var window = new ConnectionsWindow(controller);
            desktop.MainWindow = window;

            _tray = new TrayService(window, () => desktop.Shutdown(),
                                    () => LicenseWindow.ShowSingle(window));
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

    private static string ConfigPath()
    {
        var configPath = Path.Combine(AppContext.BaseDirectory, "config.json");
        var examplePath = Path.Combine(AppContext.BaseDirectory, "config.example.json");
        if (!File.Exists(configPath) && File.Exists(examplePath))
        {
            try
            {
                File.Copy(examplePath, configPath);
            }
            catch
            {
                // ignore: the manager starts with an empty list
            }
        }

        return configPath;
    }

    private static void InitializeLicense()
    {
        try
        {
            var manager = LicenseManager.Create();
            manager.Initialize();
            LicenseRuntime.Initialize(manager);
        }
        catch (Exception ex)
        {
            Log.WriteRaw("WARN", $"license initialization failed: {ex.Message}");
        }
    }
}
