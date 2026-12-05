using System.Windows;
using System.Windows.Controls;

namespace RabbitRDP;

/// <summary>Small modal dialog for the machine identity fields.</summary>
internal sealed partial class ProfileEditWindow : Window
{
    private readonly ConnectionProfile _profile;

    private ProfileEditWindow(ConnectionProfile profile, bool isNew)
    {
        InitializeComponent();
        _profile = profile;
        Header.Title = isNew ? "Новая машина" : "Изменить машину";

        foreach (var box in new[] { NameBox, HostBox, PortBox, DomainBox, UserBox })
        {
            box.Style = (Style)FindResource("DarkTextBox");
            box.VerticalAlignment = VerticalAlignment.Center;
            box.VerticalContentAlignment = VerticalAlignment.Center;
        }
        PasswordBox.Style = (Style)FindResource("DarkPasswordBox");
        PasswordBox.VerticalAlignment = VerticalAlignment.Center;
        PasswordBox.VerticalContentAlignment = VerticalAlignment.Center;

        NameBox.Text = profile.Name;
        HostBox.Text = profile.Host;
        PortBox.Text = (profile.Port == 0 ? 3389 : profile.Port).ToString();
        DomainBox.Text = profile.Domain;
        UserBox.Text = profile.Username;
        PasswordBox.Password = profile.Password;
        SavePasswordCheck.IsChecked = profile.SavePassword;

        Loaded += (_, _) => HostBox.Focus();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(HostBox.Text))
        {
            MessageWindow.Info(this, "RabbitRDP", "Поле «Сервер» обязательно.");
            return;
        }

        if (!int.TryParse(PortBox.Text.Trim(), out var port) || port is < 1 or > 65535)
        {
            MessageWindow.Info(this, "RabbitRDP", "Порт должен быть числом 1–65535.");
            return;
        }

        _profile.Name = NameBox.Text.Trim();
        _profile.Host = HostBox.Text.Trim();
        _profile.Port = port;
        _profile.Domain = DomainBox.Text.Trim();
        _profile.Username = UserBox.Text.Trim();

        var passwordChanged = PasswordBox.Password != _profile.Password;
        var saveChanged = (SavePasswordCheck.IsChecked == true) != _profile.SavePassword;
        _profile.SavePassword = SavePasswordCheck.IsChecked == true;
        _profile.Password = PasswordBox.Password;
        if (passwordChanged || saveChanged)
            _profile.PasswordDirty = true;

        DialogResult = true;
    }

    /// <summary>Shows the dialog; on OK the profile is updated in place.</summary>
    public static bool Edit(Window owner, ConnectionProfile profile, bool isNew)
    {
        var window = new ProfileEditWindow(profile, isNew) { Owner = owner };
        return window.ShowDialog() == true;
    }
}
