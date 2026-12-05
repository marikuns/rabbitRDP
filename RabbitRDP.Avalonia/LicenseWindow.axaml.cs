using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using RabbitRDP.Avalonia.Controls;
using RabbitRDP.Licensing;

namespace RabbitRDP.Avalonia;

/// <summary>Free/Pro/VIP status, offline key entry and donation links.</summary>
public partial class LicenseWindow : Window
{
    private static LicenseWindow? _open;

    public LicenseWindow()
    {
        InitializeComponent();
        WindowFrameBehavior.Attach(this, Frame);

        Loaded += (_, _) =>
        {
            LicenseRuntime.Changed += OnRuntimeChanged;
            RefreshState();
        };
        Closed += (_, _) => LicenseRuntime.Changed -= OnRuntimeChanged;

        RefreshState();
    }

    public static void ShowSingle(Window? owner = null)
    {
        if (_open is { IsVisible: true })
        {
            _open.Activate();
            _open.RefreshState();
            return;
        }

        var window = new LicenseWindow();
        _open = window;
        window.Closed += (_, _) => _open = null;

        if (owner is not null)
            window.Show(owner);
        else
            window.Show();
    }

    private void OnRuntimeChanged() => Dispatcher.UIThread.Post(RefreshState);

    private void Apply_Click(object? sender, RoutedEventArgs e)
    {
        var manager = LicenseRuntime.Current;
        if (manager is null)
        {
            StatusText.Text = "Ключ не инициализирован.";
            return;
        }

        var result = manager.ApplyKey(KeyBox.Text);
        StatusText.Text = result.Message;
        if (result.Success)
            KeyBox.Text = "";

        RefreshState();
    }

    private async void Clear_Click(object? sender, RoutedEventArgs e)
    {
        var manager = LicenseRuntime.Current;
        if (manager is null)
            return;

        var confirmed = await MessageWindow.AskAsync(
            this,
            "Удалить ключ",
            "Ключ будет удалён с этого устройства, приложение вернётся в Free. Продолжить?",
            "Удалить");

        if (!confirmed)
            return;

        manager.ClearKey();
        StatusText.Text = "Ключ удалён. Приложение работает в Free.";
        KeyBox.Text = "";
        RefreshState();
    }

    private void BuyPro_Click(object? sender, RoutedEventArgs e) =>
        SupportLinks.Open(SupportLinks.Pricing);

    private void BuyVip_Click(object? sender, RoutedEventArgs e) =>
        SupportLinks.Open(SupportLinks.Pricing);

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    private void RefreshState()
    {
        var state = LicenseRuntime.State;
        var cosmetics = LicenseCosmeticsProvider.For(state);
        var accent = RgbColor.Parse(cosmetics.Accent, RgbColor.FromArgb(0xFFECECEF));

        StateText.Text = LicensePresentation.StatusTitle(state);
        StateText.Foreground = new SolidColorBrush(
            Color.FromArgb(accent.A, accent.R, accent.G, accent.B));
        StateSummaryText.Text = LicensePresentation.StatusSummary(state);

        var details = new List<string> { LicensePresentation.KeyHint(state) };
        if (state.Payload is { } payload)
        {
            details.Add($"Редакция: {LicensePresentation.EditionName(payload.Edition)}");
            if (payload.Lid.Length >= 8)
                details.Add($"ID лицензии: {payload.Lid[..8]}");
            if (payload.Iat > 0)
            {
                var date = DateTimeOffset.FromUnixTimeSeconds(payload.Iat).ToLocalTime();
                details.Add($"Выдана: {date:dd.MM.yyyy}");
            }
        }
        else if (!string.IsNullOrWhiteSpace(state.Reason))
        {
            details.Add($"Причина: {state.Reason}");
        }

        DetailsText.Text = string.Join("\n", details);
        ClearButton.IsVisible = state.IsPaid;
    }
}
