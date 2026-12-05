using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using RabbitRDP.Avalonia.Controls;
using Rdp.Shared;

namespace RabbitRDP.Avalonia;

/// <summary>Asks the user to confirm a changed RDP server certificate.</summary>
public sealed partial class CertificateWindow : Window
{
    /// <summary>Parameterless constructor for the XAML runtime loader.</summary>
    public CertificateWindow()
        : this(new CertificateInfo("", 0, "", "", "", "", "", "")) { }

    public CertificateWindow(CertificateInfo info)
    {
        InitializeComponent();
        WindowFrameBehavior.Attach(this, Frame);

        EndpointText.Text = info.Endpoint;
        NewSubjectText.Text = Value(info.Subject);
        NewIssuerText.Text = Value(info.Issuer);
        NewFingerprintText.Text = Value(info.Fingerprint);
        OldSubjectText.Text = Value(info.OldSubject);
        OldIssuerText.Text = Value(info.OldIssuer);
        OldFingerprintText.Text = Value(info.OldFingerprint);
    }

    public static async Task<CertificateDecision> ShowDialogAsync(CertificateInfo info, Window? owner)
    {
        var window = new CertificateWindow(info);
        var target = owner ??
                     (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)
                     ?.MainWindow;
        if (target is null)
            return CertificateDecision.Reject;

        return await window.ShowDialog<CertificateDecision>(target);
    }

    private void Trust_Click(object? sender, RoutedEventArgs e) =>
        Close(CertificateDecision.Trust);

    private void TrustOnce_Click(object? sender, RoutedEventArgs e) =>
        Close(CertificateDecision.TrustOnce);

    private void Cancel_Click(object? sender, RoutedEventArgs e) =>
        Close(CertificateDecision.Reject);

    private static string Value(string text) => string.IsNullOrWhiteSpace(text) ? "—" : text;
}
