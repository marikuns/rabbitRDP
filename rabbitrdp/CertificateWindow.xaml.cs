using System.Windows;
using Rdp.Shared;

namespace RabbitRDP;

/// <summary>Asks the user to confirm a changed RDP server certificate.</summary>
internal partial class CertificateWindow : Window
{
    internal bool TrustOnce { get; private set; }

    internal CertificateWindow(CertificateInfo info)
    {
        InitializeComponent();

        EndpointText.Text = info.Endpoint;
        NewSubjectText.Text = Value(info.Subject);
        NewIssuerText.Text = Value(info.Issuer);
        NewFingerprintText.Text = Value(info.Fingerprint);
        OldSubjectText.Text = Value(info.OldSubject);
        OldIssuerText.Text = Value(info.OldIssuer);
        OldFingerprintText.Text = Value(info.OldFingerprint);
    }

    private void Trust_Click(object sender, RoutedEventArgs e)
    {
        TrustOnce = false;
        DialogResult = true;
    }

    private void TrustOnce_Click(object sender, RoutedEventArgs e)
    {
        TrustOnce = true;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private static string Value(string text) => string.IsNullOrWhiteSpace(text) ? "—" : text;
}
