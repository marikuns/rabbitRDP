using Avalonia.Controls;
using Avalonia.Interactivity;
using RabbitRDP.Avalonia.Controls;

namespace RabbitRDP.Avalonia;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        WindowFrameBehavior.Attach(this, Frame);
    }

    private async void ShowInfo_Click(object? sender, RoutedEventArgs e) =>
        await MessageWindow.InfoAsync(this, "Проверка", "Это тестовое сообщение RabbitRDP.");

    private async void ShowAsk_Click(object? sender, RoutedEventArgs e) =>
        await MessageWindow.AskAsync(this, "Удалить подключение?",
                                     "Подключение «Рабочий стол» будет удалено.",
                                     "Удалить");

    private async void ShowCreatePassword_Click(object? sender, RoutedEventArgs e) =>
        await MasterPasswordWindow.AskCreateAsync(this);

    private async void ShowUnlockPassword_Click(object? sender, RoutedEventArgs e) =>
        await MasterPasswordWindow.AskUnlockAsync(this);

    private void ShowLicense_Click(object? sender, RoutedEventArgs e) =>
        LicenseWindow.ShowSingle(this);
}
