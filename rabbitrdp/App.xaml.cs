using System.Windows;
using System.Windows.Media;
using RabbitRDP.Licensing;
using WinForms = System.Windows.Forms;

namespace RabbitRDP;

/// <summary>
/// Application lifetime: loads the config, owns the controller + tray icon,
/// keeps running across reconnects (windows are recreated) and stays in the
/// tray when the last monitor window is closed; exit is via the tray menu.
/// </summary>
public partial class App : Application
{
    private WpfAppController? _controller;
    private WinForms.NotifyIcon? _tray;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        KeyboardHook.Install();

        DispatcherUnhandledException += (_, args) =>
        {
            Log.WriteRaw("FATAL", $"UI exception: {args.Exception}");
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.WriteRaw("FATAL", $"unhandled exception: {args.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, args) =>
            Log.WriteRaw("ERROR", $"unobserved task exception: {args.Exception}");

        var configPath = Path.Combine(AppContext.BaseDirectory, "config.json");
        var examplePath = Path.Combine(AppContext.BaseDirectory, "config.example.json");
        if (!File.Exists(configPath) && File.Exists(examplePath))
        {
            try { File.Copy(examplePath, configPath); } catch { /* ignore */ }
        }
        var (root, profile, monitors) = ConfigLoader.Load(configPath, LocalScreens.Capture());

        Log.Init("rabbitrdp");
        Loc.Initialize(root.Language);
        Log.WriteRaw("INFO", $"RabbitRDP starting, config: {configPath}");
        Log.WriteRaw("INFO",
            $"saved machines: {root.Connections.Count}{(root.Connections.Count > 0 ? $", last: '{root.LastConnection}'" : "")}");

        VaultBootstrap.InitializeOnStartup(configPath, root);
        InitializeLicense();
        LicenseRuntime.Changed += ApplyLicenseAccent;
        ApplyLicenseAccent();

        _controller = new WpfAppController(configPath, root, profile, monitors);
        MonitorWindow.Controller = _controller;

        _controller.WindowsChanged += SubscribeWindows;
        CreateTray();

        var autoConnect = root.AutoConnectLast
                          && profile is not null
                          && !string.IsNullOrWhiteSpace(profile.Host);

        if (!autoConnect)
        {
            // default: start with the connection manager and let the user pick a machine
            Log.WriteRaw("INFO", "startup: opening the connection manager");
            if (!ConnectionsWindow.ShowStartup(_controller, out var chosen))
            {
                Log.WriteRaw("INFO", "nothing chosen: exit");
                Shutdown();
                return;
            }
            _controller.Connect(chosen!);
        }
        else
        {
            Log.WriteRaw("INFO", $"startup: auto-connect to '{ConfigLoader.DisplayName(profile!)}'");
            try
            {
                _controller.Start();
            }
            catch (Exception ex)
            {
                Log.WriteRaw("FATAL", $"start failed: {ex}");
                MessageWindow.Info(null, Loc.T("app.startupErrorTitle"), ex.Message);
                Shutdown();
                return;
            }
        }

        SubscribeWindows();
        Log.WriteRaw("INFO", "main dispatcher running");
    }

    private void CreateTray()
    {
        _tray = new WinForms.NotifyIcon
        {
            Icon = LoadAppIcon(),
            Text = "RabbitRDP",
            ContextMenuStrip = BuildTrayMenu(),
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => SettingsWindow.ShowSingle(_controller!);
        Loc.LanguageChanged += RebuildTrayMenu;
    }

    private WinForms.ContextMenuStrip BuildTrayMenu()
    {
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add(Loc.T("tray.connections"), null, (_, _) => ConnectionsWindow.ShowSingle(_controller!));
        menu.Items.Add(Loc.T("tray.settings"), null, (_, _) => SettingsWindow.ShowSingle(_controller!));
        menu.Items.Add(Loc.T("tray.reconnect"), null, (_, _) =>
        {
            var cfg = _controller!.Config;
            _controller.SaveConfig();
            _controller.Reconnect(cfg);
        });
        menu.Items.Add(Loc.T("tray.controlBar"), null, (_, _) => _controller!.ToggleControlBar(null));
        menu.Items.Add(Loc.T("tray.license"), null, (_, _) => LicenseWindow.ShowSingle());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(Loc.T("tray.exit"), null, (_, _) => ExitApp());
        return menu;
    }

    private void RebuildTrayMenu()
    {
        if (_tray is null)
            return;
        var previous = _tray.ContextMenuStrip;
        _tray.ContextMenuStrip = BuildTrayMenu();
        previous?.Dispose();
    }

    private static System.Drawing.Icon LoadAppIcon()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "app.ico");
            if (File.Exists(path))
                return new System.Drawing.Icon(path);
        }
        catch
        {
            // fall back to the stock icon
        }
        return System.Drawing.SystemIcons.Application;
    }

    private void SubscribeWindows()
    {
        if (_controller is null)
            return;
        foreach (var w in _controller.Windows)
        {
            w.Closed -= OnWindowClosed;
            w.Closed += OnWindowClosed;
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_exiting || _controller is null)
            return;
        if (_controller.IsReconnecting)
            return;
        if (_controller.Windows.Any(w => !ReferenceEquals(w, sender) && w.IsVisible))
            return;

        Log.WriteRaw("INFO", "all monitor windows closed; staying in tray");
        _controller.StopSessionIfNoWindows();
    }

    public void ExitApp()
    {
        if (_exiting)
            return;
        _exiting = true;

        Log.WriteRaw("INFO", "application exit");
        KeyboardHook.Uninstall();
        Loc.LanguageChanged -= RebuildTrayMenu;
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.Dispose();
            _tray = null;
        }
        _controller?.Teardown(true);
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        KeyboardHook.Uninstall();
        VaultSession.Lock();
        base.OnExit(e);
    }

    /// <summary>Applies the Pro/VIP accent to the shared window frame resource.</summary>
    private static void ApplyLicenseAccent()
    {
        var cosmetics = LicenseCosmeticsProvider.For(LicenseRuntime.State);
        var hex = string.IsNullOrWhiteSpace(cosmetics.Accent) ? "#3A3A45" : cosmetics.Accent;
        try
        {
            Current.Resources["LicenseAccentBrush"] = new SolidColorBrush(
                (Color)ColorConverter.ConvertFromString(hex));
        }
        catch
        {
            // Keep the default border if the accent cannot be parsed.
        }
    }

    /// <summary>Loads and verifies the saved Pro/VIP key. Never touches the network.</summary>
    private static void InitializeLicense()
    {
        try
        {
            var manager = LicenseManager.Create();
            LicenseRuntime.Initialize(manager);
            manager.Initialize();

            Log.WriteRaw("INFO", manager.State.ToLogLine());
            if (!string.IsNullOrWhiteSpace(manager.LastError))
                Log.WriteRaw("WARN", $"license: {manager.LastError}");
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"license: initialization failed: {ex.Message}");
            LicenseRuntime.Initialize(LicenseManager.Create());
        }
    }
}
