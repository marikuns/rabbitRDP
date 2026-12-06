using System.Windows;

namespace RabbitRDP;

/// <summary>Small dark confirmation/info dialog (replaces the light system MessageBox).</summary>
internal partial class MessageWindow : Window
{
    private MessageWindow(string title, string message, bool ask, string okText)
    {
        InitializeComponent();
        Header.Title = title;
        MessageText.Text = message;
        OkButton.Content = okText;
        CancelButton.Visibility = ask ? Visibility.Visible : Visibility.Collapsed;
        if (!ask)
            OkButton.Margin = new Thickness(0);
        Loaded += (_, _) => OkButton.Focus();
    }

    /// <summary>Yes/No-style confirmation; true when confirmed.</summary>
    public static bool Ask(Window? owner, string title, string message, string? okText = null)
    {
        var window = new MessageWindow(title, message, ask: true,
            okText ?? Loc.T("common.delete")) { Owner = owner };
        return window.ShowDialog() == true;
    }

    public static void Info(Window? owner, string title, string message)
    {
        var window = new MessageWindow(title, message, ask: false, Loc.T("common.ok")) { Owner = owner };
        window.ShowDialog();
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
