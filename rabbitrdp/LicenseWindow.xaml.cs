using System.Globalization;
using System.Windows;
using System.Windows.Media;
using RabbitRDP.Licensing;

namespace RabbitRDP;

/// <summary>Free/Pro/VIP status, offline key entry and donation links.</summary>
internal partial class LicenseWindow : Window
{
    private static LicenseWindow? _open;
    private string _lastStatusKey = "";
    private string _lastStatusRaw = "";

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
            Loc.LanguageChanged += OnLanguageChanged;
            RefreshState();
        };
        Closed += (_, _) =>
        {
            LicenseRuntime.Changed -= OnRuntimeChanged;
            Loc.LanguageChanged -= OnLanguageChanged;
        };

        RefreshState();
    }

    private void OnLanguageChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(ApplyLanguage);
            return;
        }
        ApplyLanguage();
    }

    private void ApplyLanguage()
    {
        RefreshStatus();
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
        SetStatus(result.Message);
        if (result.Success)
            KeyBox.Clear();
        RefreshState();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        var manager = LicenseRuntime.Current;
        if (manager is null)
            return;

        if (!MessageWindow.Ask(this, Loc.T("license.clearTitle"),
                Loc.T("license.clearMessage"),
                Loc.T("common.delete")))
        {
            return;
        }

        manager.ClearKey();
        _lastStatusKey = "license.clearedStatus";
        _lastStatusRaw = "";
        StatusText.Text = Loc.T(_lastStatusKey);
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
        StateSummaryText.Text = state.Mode switch
        {
            LicenseMode.Pro => Loc.T("license.summary.pro"),
            LicenseMode.Vip => Loc.T("license.summary.vip"),
            _ => Loc.T("license.summary.free"),
        };

        var details = new List<string>
        {
            state.Mode switch
            {
                LicenseMode.Pro => Loc.T("license.keyHint.pro"),
                LicenseMode.Vip => Loc.T("license.keyHint.vip"),
                _ => Loc.T("license.keyHint.free"),
            },
        };
        if (state.Payload is { } payload)
        {
            details.Add(Loc.F("license.detail.edition", LicensePresentation.EditionName(payload.Edition)));
            if (payload.Lid.Length >= 8)
                details.Add(Loc.F("license.detail.keyId", payload.Lid[..8]));
            if (payload.Iat > 0)
            {
                var date = DateTimeOffset.FromUnixTimeSeconds(payload.Iat).ToLocalTime();
                details.Add(Loc.F("license.detail.issued", date.ToString("d", CultureInfo.CurrentCulture)));
            }
        }
        else if (!string.IsNullOrWhiteSpace(state.Reason))
        {
            details.Add(Loc.F("license.detail.reason", LocalizeReason(state.Reason)));
        }

        DetailsText.Text = string.Join("\n", details);

        ClearButton.Visibility = state.IsPaid ? Visibility.Visible : Visibility.Collapsed;
        CloseButton.Content = Loc.T("common.close");
    }

    private void SetStatus(string reason)
    {
        _lastStatusKey = "";
        _lastStatusRaw = reason ?? "";
        StatusText.Text = LocalizeReason(_lastStatusRaw);
    }

    private void RefreshStatus()
    {
        if (_lastStatusKey.Length > 0)
            StatusText.Text = Loc.T(_lastStatusKey);
        else if (_lastStatusRaw.Length > 0)
            StatusText.Text = LocalizeReason(_lastStatusRaw);
    }

    /// <summary>Maps free-text license messages produced by the licensing library to UI keys.</summary>
    private static string LocalizeReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return "";

        var message = reason.Trim();
        return message switch
        {
            "Ключ не инициализирован." or "License not initialized." =>
                Loc.T("license.reason.notInitialized"),
            "Ключ не задан." or "No key is set." =>
                Loc.T("license.reason.notSet"),
            "Ключ удалён." or "The key was removed." =>
                Loc.T("license.reason.removed"),
            "Ключ применён." or "Key applied." =>
                Loc.T("license.reason.applied"),
            "Неизвестная редакция ключа." or "Unknown key edition." =>
                Loc.T("license.reason.unknownEdition"),
            "Неверный формат ключа." or "Invalid key format." =>
                Loc.T("license.reason.format"),
            "Ключ повреждён." or "The key is corrupted." =>
                Loc.T("license.reason.corrupted"),
            "Ключ выпущен для другого продукта." or "The key was issued for a different product." =>
                Loc.T("license.reason.wrongProduct"),
            "Версия формата ключа не поддерживается." or "The key format version is not supported." =>
                Loc.T("license.reason.version"),
            "Ключ подписи неизвестен. Обновите приложение." or "Unknown signing key. Update the app." =>
                Loc.T("license.reason.unknownSigningKey"),
            "Подпись ключа недействительна." or "The key signature is invalid." =>
                Loc.T("license.reason.signature"),
            _ => message,
        };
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
