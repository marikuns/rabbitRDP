using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using RabbitRDP.Licensing;
using RabbitRDP.Localization;

namespace RabbitRDP.Controls;

/// <summary>Custom title bar shared by every RabbitRDP window.</summary>
public partial class ChromeHeader : UserControl
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<ChromeHeader, string>(nameof(Title), "");

    public static readonly StyledProperty<string> SubtitleProperty =
        AvaloniaProperty.Register<ChromeHeader, string>(nameof(Subtitle), "");

    private Window? _window;
    private bool _canResize;

    static ChromeHeader()
    {
        TitleProperty.Changed.AddClassHandler<ChromeHeader>((header, args) =>
            header.TitleText.Text = args.NewValue as string ?? "");
        SubtitleProperty.Changed.AddClassHandler<ChromeHeader>((header, args) =>
        {
            var text = args.NewValue as string ?? "";
            header.SubtitleText.Text = text;
            header.SubtitleText.IsVisible = !string.IsNullOrEmpty(text);
        });
    }

    public ChromeHeader()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Subtitle
    {
        get => GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    /// <summary>Shows the Boosty and Telegram shortcuts next to the caption buttons.</summary>
    public bool ShowSupportLinks
    {
        get => SupportPanel.IsVisible;
        set => SupportPanel.IsVisible = value;
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window is null)
            return;

        _canResize = _window.CanResize;
        MaximizeButton.IsVisible = _canResize;
        _window.PropertyChanged += OnWindowPropertyChanged;
        LicenseRuntime.Changed += UpdateTierBadge;
        UpdateTierBadge();
        UpdateMaximizeButton();
    }

    private void OnUnloaded(object? sender, RoutedEventArgs e)
    {
        LicenseRuntime.Changed -= UpdateTierBadge;
        if (_window is not null)
            _window.PropertyChanged -= OnWindowPropertyChanged;
        _window = null;
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty)
            UpdateMaximizeButton();
    }

    private void UpdateMaximizeButton()
    {
        var maximized = _window?.WindowState == WindowState.Maximized;
        MaximizeGlyph.Symbol = maximized ? Icons.Restore : Icons.Maximize;
        ToolTip.SetTip(MaximizeButton, maximized ? Loc.T("Восстановить") : Loc.T("Развернуть"));
    }

    private void UpdateTierBadge()
    {
        var cosmetics = LicenseCosmeticsProvider.For(LicenseRuntime.State);
        if (!cosmetics.HasBadge)
        {
            TierBadge.IsVisible = false;
            return;
        }

        TierBadgeText.Text = cosmetics.Badge;
        var color = RgbColor.Parse(cosmetics.Accent, RgbColor.FromArgb(0xFFE0A458));
        TierBadge.Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
        TierBadge.IsVisible = true;
    }

    private void OnRootPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed)
            return;

        // Caption and support buttons must not start a window drag or, on a
        // double click, toggle maximize instead of activating the button.
        if (FindButton(e.Source as Visual) is not null)
            return;

        if (e.ClickCount == 2 && _canResize)
        {
            ToggleMaximize();
            return;
        }

        try
        {
            _window?.BeginMoveDrag(e);
        }
        catch
        {
            // drag interrupted
        }
    }

    private static Button? FindButton(Visual? source)
    {
        while (source is not null)
        {
            if (source is Button button)
                return button;
            source = source.GetVisualParent();
        }
        return null;
    }

    private void Boosty_Click(object? sender, RoutedEventArgs e) =>
        SupportLinks.Open(SupportLinks.Boosty);

    private void Telegram_Click(object? sender, RoutedEventArgs e) =>
        SupportLinks.Open(SupportLinks.Telegram);

    private void Minimize_Click(object? sender, RoutedEventArgs e)
    {
        if (_window is not null)
            _window.WindowState = WindowState.Minimized;
    }

    private void Maximize_Click(object? sender, RoutedEventArgs e) => ToggleMaximize();

    private void ToggleMaximize()
    {
        if (_window is null || !_canResize)
            return;

        _window.WindowState = _window.WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void Close_Click(object? sender, RoutedEventArgs e) =>
        (_window ?? TopLevel.GetTopLevel(this) as Window)?.Close();
}
