using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using RabbitRDP.Controls;
using RabbitRDP.Localization;

namespace RabbitRDP;

/// <summary>Small modal dialog for the machine identity fields.</summary>
public partial class ProfileEditWindow : Window
{
    private readonly ConnectionProfile _profile;

    /// <summary>Parameterless constructor for the XAML runtime loader.</summary>
    public ProfileEditWindow() : this(new ConnectionProfile(), isNew: true) { }

    public ProfileEditWindow(ConnectionProfile profile, bool isNew)
    {
        InitializeComponent();
        WindowFrameBehavior.Attach(this, Frame);

        _profile = profile;
        Header.Title = isNew ? Loc.T("Новая машина") : Loc.T("Изменить машину");

        NameBox.Text = profile.Name;
        HostBox.Text = profile.Host;
        PortBox.Text = (profile.Port == 0 ? 3389 : profile.Port).ToString();
        DomainBox.Text = profile.Domain;
        UserBox.Text = profile.Username;
        PasswordInput.Text = profile.Password;
        SavePasswordCheck.IsChecked = profile.SavePassword;

        Loaded += (_, _) => HostBox.Focus();
    }

    /// <summary>Shows the dialog; on OK the profile is updated in place.</summary>
    public static async Task<bool> EditAsync(Window owner, ConnectionProfile profile, bool isNew)
    {
        var window = new ProfileEditWindow(profile, isNew);
        return await window.ShowDialog<bool>(owner);
    }

    private async void Ok_Click(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(HostBox.Text))
        {
            await MessageWindow.InfoAsync(this, "RabbitRDP", Loc.T("Адрес сервера обязателен."));
            return;
        }

        if (!int.TryParse(PortBox.Text?.Trim(), out var port) || port is < 1 or > 65535)
        {
            await MessageWindow.InfoAsync(this, "RabbitRDP", Loc.T("Порт должен быть числом 1–65535."));
            return;
        }

        _profile.Name = NameBox.Text?.Trim() ?? "";
        _profile.Host = HostBox.Text.Trim();
        _profile.Port = port;
        _profile.Domain = DomainBox.Text?.Trim() ?? "";
        _profile.Username = UserBox.Text?.Trim() ?? "";

        var password = PasswordInput.Text ?? "";
        var passwordChanged = password != _profile.Password;
        var saveChanged = (SavePasswordCheck.IsChecked == true) != _profile.SavePassword;
        _profile.SavePassword = SavePasswordCheck.IsChecked == true;
        _profile.Password = password;
        if (passwordChanged || saveChanged)
            _profile.PasswordDirty = true;

        Close(true);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
