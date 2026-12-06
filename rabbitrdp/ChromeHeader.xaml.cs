using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RabbitRDP.Licensing;

namespace RabbitRDP;

/// <summary>Modern Windows-style title bar shared by all RabbitRDP dialogs and windows.</summary>
public partial class ChromeHeader : UserControl
{
    private Window? _window;
    private bool _canResize;

    public ChromeHeader()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        try
        {
            HeaderIcon.Source = new BitmapImage(
                new Uri("pack://application:,,,/Assets/favicon.png", UriKind.Absolute));
        }
        catch
        {
            // icon is optional
        }
    }

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(ChromeHeader),
            new PropertyMetadata("", OnTitleChanged));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    private static void OnTitleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var header = (ChromeHeader)d;
        if (header.TitleText is not null)
            header.TitleText.Text = e.NewValue as string ?? "";
    }

    public string Subtitle
    {
        get => SubtitleText.Text;
        set
        {
            SubtitleText.Text = value;
            SubtitleText.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>Shows the Boosty and Telegram shortcuts next to the caption buttons.</summary>
    public bool ShowSupportLinks
    {
        get => SupportPanel.Visibility == Visibility.Visible;
        set => SupportPanel.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _window = Window.GetWindow(this);
        if (_window is null)
            return;

        // Caption buttons follow the window: fixed-size dialogs get minimize and
        // close, resizable windows also get maximize/restore.
        _canResize = _window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
        MaximizeButton.Visibility = _canResize ? Visibility.Visible : Visibility.Collapsed;
        _window.StateChanged += OnWindowStateChanged;
        LicenseRuntime.Changed += UpdateTierBadge;
        Loc.LanguageChanged += OnLanguageChanged;
        UpdateTierBadge();
        UpdateMaximizeButton();
    }

    private void OnLanguageChanged() => UpdateMaximizeButton();

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        LicenseRuntime.Changed -= UpdateTierBadge;
        Loc.LanguageChanged -= OnLanguageChanged;
        if (_window is not null)
            _window.StateChanged -= OnWindowStateChanged;
        _window = null;
    }

    private void UpdateTierBadge()
    {
        var cosmetics = LicenseCosmeticsProvider.For(LicenseRuntime.State);
        if (!cosmetics.HasBadge)
        {
            TierBadge.Visibility = Visibility.Collapsed;
            return;
        }

        TierBadgeText.Text = cosmetics.Badge;
        try
        {
            TierBadge.Background = new SolidColorBrush(
                (Color)ColorConverter.ConvertFromString(cosmetics.Accent));
        }
        catch
        {
            TierBadge.Background = new SolidColorBrush(Color.FromRgb(0xE0, 0xA4, 0x58));
        }
        TierBadge.Visibility = Visibility.Visible;
    }

    private void OnWindowStateChanged(object? sender, EventArgs e) => UpdateMaximizeButton();

    private void UpdateMaximizeButton()
    {
        var maximized = _window?.WindowState == WindowState.Maximized;
        MaximizeGlyph.Text = maximized ? "\uE923" : "\uE922";
        MaximizeButton.ToolTip = maximized ? Loc.T("chrome.restore") : Loc.T("chrome.maximize");
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;

        // Caption and support buttons must not start a window drag or, on a
        // double click, toggle maximize instead of activating the button.
        if (IsInsideButton(e.OriginalSource as DependencyObject))
            return;

        if (e.ClickCount == 2 && _canResize)
        {
            ToggleMaximize();
            return;
        }

        if (e.ButtonState != MouseButtonState.Pressed)
            return;

        try
        {
            (_window ?? Window.GetWindow(this))?.DragMove();
        }
        catch
        {
            // drag interrupted
        }
    }

    private void Boosty_Click(object sender, RoutedEventArgs e) =>
        SupportLinks.Open(SupportLinks.Boosty);

    private void Telegram_Click(object sender, RoutedEventArgs e) =>
        SupportLinks.Open(SupportLinks.Telegram);

    /// <summary>True when the routed event originates from a button template.</summary>
    private static bool IsInsideButton(DependencyObject? source)
    {
        while (source is Visual)
        {
            if (source is Button)
                return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    private void Minimize_Click(object sender, RoutedEventArgs e)
    {
        if (_window is not null)
            _window.WindowState = WindowState.Minimized;
    }

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void ToggleMaximize()
    {
        if (_window is null || !_canResize)
            return;

        _window.WindowState = _window.WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void Close_Click(object sender, RoutedEventArgs e) =>
        (_window ?? Window.GetWindow(this))?.Close();
}
