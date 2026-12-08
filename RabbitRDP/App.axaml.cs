using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using RabbitRDP.Localization;
using RabbitRDP.Platform;
using RabbitRDP.Licensing;
using Rdp.Shared;

namespace RabbitRDP;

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

            GlobalKeyboardHook.Install();
            desktop.Exit += (_, _) => GlobalKeyboardHook.Uninstall();

            var controller = new AppController(ConfigPath());
            Loc.Initialize(controller.Root.Language);
            MonitorWindow.Controller = controller;

            // persist the last geometry/fullscreen state even if the debounce timer
            // has not fired before the user quits
            desktop.ShutdownRequested += (_, _) =>
            {
                controller.CaptureWindowLayouts();
                controller.SaveRoot();
            };

            var manager = new ConnectionsWindow(controller);
            desktop.MainWindow = manager;

            _tray = new TrayService(manager, () => desktop.Shutdown(),
                                    () => LicenseWindow.ShowSingle(manager));
            if (_tray.IsAvailable)
            {
                manager.Closing += (_, e) =>
                {
                    e.Cancel = true;
                    manager.Hide();
                };
            }

            controller.WindowsChanged += () => AttachWindowCloseHandlers(controller, manager);

            var profile = LastProfile(controller);
            if (controller.Root.AutoConnectLast && profile is not null &&
                !string.IsNullOrWhiteSpace(profile.Host))
            {
                Log.WriteRaw("INFO",
                    $"startup: auto-connect to '{ConfigLoader.DisplayName(profile)}'");
                manager.Hide();

                var needsUnlock = profile.SavePassword &&
                                  string.IsNullOrEmpty(profile.Password) &&
                                  (!string.IsNullOrEmpty(profile.PasswordEncrypted) ||
                                   !string.IsNullOrEmpty(profile.LegacyPassword));
                Dispatcher.UIThread.Post(async () =>
                {
                    if (needsUnlock && !await controller.EnsureVaultUnlockedAsync(manager))
                    {
                        // no master password: do not connect with an empty one
                        manager.Show();
                        manager.Activate();
                        return;
                    }

                    controller.Connect(profile);
                });
            }
            else
            {
                Log.WriteRaw("INFO", "startup: opening the connection manager");
                manager.Show();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void AttachWindowCloseHandlers(AppController controller, ConnectionsWindow manager)
    {
        foreach (var window in controller.Windows.ToList())
        {
            window.Closed += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                if (controller.IsReconnecting)
                    return;

                controller.StopSessionIfNoWindows();
                if (controller.Windows.Any(w => w.IsVisible))
                    return;

                // the session is over: bring the machine list back
                if (!manager.IsVisible)
                    manager.Show();
                manager.Activate();
            });
        }
    }

    private static ConnectionProfile? LastProfile(AppController controller)
    {
        var root = controller.Root;
        if (!string.IsNullOrEmpty(root.LastConnectionId))
            return root.Connections.FirstOrDefault(p =>
                string.Equals(p.Id, root.LastConnectionId, StringComparison.Ordinal));
        if (!string.IsNullOrEmpty(root.LastConnection))
            return root.Connections.FirstOrDefault(p =>
                string.Equals(p.Name, root.LastConnection, StringComparison.Ordinal));
        return null;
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
