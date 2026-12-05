using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using RabbitRDP.Avalonia.Controls;

namespace RabbitRDP.Avalonia;

/// <summary>Modal prompt for creating or unlocking the password vault.</summary>
public partial class MasterPasswordWindow : Window
{
    private readonly bool _create;

    public string Password => PasswordInput.Text ?? "";

    /// <summary>Parameterless constructor for the XAML runtime loader.</summary>
    public MasterPasswordWindow() : this(create: false, error: null) { }

    public MasterPasswordWindow(bool create, string? error)
    {
        InitializeComponent();
        WindowFrameBehavior.Attach(this, Frame);

        _create = create;
        Header.Title = create ? "Создание мастер-пароля" : "Мастер-пароль";
        PromptText.Text = create
            ? "Придумайте мастер-пароль для сохранённых паролей подключений."
            : "Введите мастер-пароль, чтобы расшифровать сохранённые пароли.";
        ConfirmPanel.IsVisible = create;
        OkButton.Content = create ? "Создать" : "Разблокировать";
        HintText.Text = create
            ? "Минимум 8 символов. Мастер-пароль не хранится на диске; " +
              "при утере сохранённые пароли придётся ввести заново."
            : "Мастер-пароль не хранится на диске.";

        if (!string.IsNullOrEmpty(error))
        {
            ErrorText.Text = error;
            ErrorText.IsVisible = true;
        }

        Loaded += (_, _) => PasswordInput.Focus();
    }

    public static Task<string?> AskUnlockAsync(Window? owner, string? error = null) =>
        ShowAsync(create: false, error, owner);

    public static Task<string?> AskCreateAsync(Window? owner) =>
        ShowAsync(create: true, error: null, owner);

    private static async Task<string?> ShowAsync(bool create, string? error, Window? owner)
    {
        var window = new MasterPasswordWindow(create, error);
        var target = ResolveOwner(owner);
        if (target is null)
            return null;

        if (owner is null)
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        return await window.ShowDialog<string?>(target);
    }

    private static Window? ResolveOwner(Window? owner) =>
        owner ?? (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)
            ?.MainWindow;

    private void Ok_Click(object? sender, RoutedEventArgs e)
    {
        var password = Password;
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

            if ((ConfirmInput.Text ?? "") != password)
            {
                ShowError("Пароли не совпадают.");
                return;
            }
        }

        Close(password);
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.IsVisible = true;
        PasswordInput.Focus();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(null);
}
