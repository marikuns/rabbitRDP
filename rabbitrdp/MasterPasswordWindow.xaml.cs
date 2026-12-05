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

        Header.Title = create ? "Создание мастер-пароля" : "Мастер-пароль";
        PromptText.Text = create
            ? "Придумайте мастер-пароль для сохранённых паролей подключений."
            : "Введите мастер-пароль, чтобы расшифровать сохранённые пароли.";
        ConfirmPanel.Visibility = create ? Visibility.Visible : Visibility.Collapsed;
        HintText.Text = create
            ? "Минимум 8 символов. Мастер-пароль не хранится на диске; " +
              "при утере сохранённые пароли придётся ввести заново."
            : "Мастер-пароль не хранится на диске.";

        if (!string.IsNullOrEmpty(error))
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
        }

        Loaded += (_, _) => PasswordBox.Focus();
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
            ShowError("Введите мастер-пароль.");
            return;
        }

        if (_create)
        {
            if (password.Length < 8)
            {
                ShowError("Мастер-пароль должен быть не короче 8 символов.");
                return;
            }
            if (ConfirmBox.Password != password)
            {
                ShowError("Пароли не совпадают.");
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
