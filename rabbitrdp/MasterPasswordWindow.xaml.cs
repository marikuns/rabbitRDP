using System.Windows;

namespace RabbitRDP;

/// <summary>Modal prompt for creating or unlocking the password vault.</summary>
internal sealed partial class MasterPasswordWindow : Window
{
    private readonly bool _create;

    public string Password => PasswordBox.Password;

    private MasterPasswordWindow(bool create, string? error)
    {
        InitializeComponent();
        _create = create;

        ApplyLanguage();
        Loc.LanguageChanged += ApplyLanguage;
        Closed += (_, _) => Loc.LanguageChanged -= ApplyLanguage;

        if (!string.IsNullOrEmpty(error))
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
        }

        Loaded += (_, _) => PasswordBox.Focus();
    }

    private void ApplyLanguage()
    {
        Header.Title = _create ? Loc.T("master.createTitle") : Loc.T("master.title");
        PromptText.Text = _create
            ? Loc.T("master.promptCreate")
            : Loc.T("master.promptUnlock");
        ConfirmPanel.Visibility = _create ? Visibility.Visible : Visibility.Collapsed;
        HintText.Text = _create
            ? Loc.T("master.hintCreate")
            : Loc.T("master.hintUnlock");
    }

    public static string? AskUnlock(Window? owner, string? error = null)
    {
        var window = new MasterPasswordWindow(create: false, error) { Owner = owner };
        window.WindowStartupLocation = owner is null
            ? WindowStartupLocation.CenterScreen
            : WindowStartupLocation.CenterOwner;
        return window.ShowDialog() == true ? window.Password : null;
    }

    public static string? AskCreate(Window? owner)
    {
        var window = new MasterPasswordWindow(create: true, null) { Owner = owner };
        window.WindowStartupLocation = owner is null
            ? WindowStartupLocation.CenterScreen
            : WindowStartupLocation.CenterOwner;
        return window.ShowDialog() == true ? window.Password : null;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var password = PasswordBox.Password;
        if (string.IsNullOrEmpty(password))
        {
            ShowError(Loc.T("master.error.empty"));
            return;
        }

        if (_create)
        {
            if (password.Length < 8)
            {
                ShowError(Loc.T("master.error.tooShort"));
                return;
            }
            if (ConfirmBox.Password != password)
            {
                ShowError(Loc.T("master.error.mismatch"));
                return;
            }
        }

        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        PasswordBox.Focus();
    }
}
