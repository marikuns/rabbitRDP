using System.Windows;
using System.Windows.Media;
using RabbitRDP.Licensing;

namespace RabbitRDP;

/// <summary>Free/Pro/VIP status, offline key entry and donation links.</summary>
internal partial class LicenseWindow : Window
{
    private static LicenseWindow? _open;

    public static void ShowSingle()
    {
        if (_open is { IsLoaded: true })
        {
            _open.Activate();
            _open.RefreshState();
            return;
        }

        var window = new LicenseWindow();
        _open = window;
        window.Closed += (_, _) => _open = null;
        window.Show();
    }

    private LicenseWindow()
    {
        InitializeComponent();

        Loaded += (_, _) =>
        {
            LicenseRuntime.Changed += OnRuntimeChanged;
            RefreshState();
        };
        Closed += (_, _) => LicenseRuntime.Changed -= OnRuntimeChanged;

        RefreshState();
    }

    private void OnRuntimeChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RefreshState);
            return;
        }
        RefreshState();
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        var manager = LicenseRuntime.Current;
        if (manager is null)
            return;

        var result = manager.ApplyKey(KeyBox.Text);
        StatusText.Text = result.Message;
        if (result.Success)
            KeyBox.Clear();
        RefreshState();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        var manager = LicenseRuntime.Current;
        if (manager is null)
            return;

        if (!MessageWindow.Ask(this, "Удалить ключ",
                "Ключ будет удалён с этого компьютера, приложение вернётся в Free. Продолжить?",
                "Удалить"))
        {
            return;
        }

        manager.ClearKey();
        StatusText.Text = "Ключ удалён. Приложение работает в Free.";
        KeyBox.Clear();
        RefreshState();
    }

    private void BuyPro_Click(object sender, RoutedEventArgs e) => SupportLinks.Open(SupportLinks.Pricing);
    private void BuyVip_Click(object sender, RoutedEventArgs e) => SupportLinks.Open(SupportLinks.Pricing);

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void RefreshState()
    {
        var state = LicenseRuntime.State;
        var cosmetics = LicenseCosmeticsProvider.For(state);
        var accent = ParseColor(cosmetics.Accent);

        StateText.Text = LicensePresentation.StatusTitle(state);
        StateText.Foreground = accent is Color color
            ? new SolidColorBrush(color)
            : (Brush)FindResource("Text");
        StateSummaryText.Text = LicensePresentation.StatusSummary(state);

        var details = new List<string> { LicensePresentation.KeyHint(state) };
        if (state.Payload is { } payload)
        {
            details.Add($"Редакция: {LicensePresentation.EditionName(payload.Edition)}");
            if (payload.Lid.Length >= 8)
                details.Add($"ID ключа: {payload.Lid[..8]}");
            if (payload.Iat > 0)
            {
                var date = DateTimeOffset.FromUnixTimeSeconds(payload.Iat).ToLocalTime();
                details.Add($"Выпущен: {date:dd.MM.yyyy}");
            }
        }
        else if (!string.IsNullOrWhiteSpace(state.Reason))
        {
            details.Add($"Причина: {state.Reason}");
        }

        DetailsText.Text = string.Join("\n", details);

        ClearButton.Visibility = state.IsPaid ? Visibility.Visible : Visibility.Collapsed;
        CloseButton.Content = "Закрыть";
    }

    private static Color? ParseColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return null;
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }
        catch
        {
            return null;
        }
    }
}
