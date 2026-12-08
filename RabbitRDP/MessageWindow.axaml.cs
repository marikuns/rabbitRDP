using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using RabbitRDP.Controls;
using RabbitRDP.Localization;

namespace RabbitRDP;

/// <summary>Small dark confirmation/info dialog (replaces the system message box).</summary>
public partial class MessageWindow : Window
{
    /// <summary>Parameterless constructor for the XAML runtime loader.</summary>
    public MessageWindow() : this("RabbitRDP", "", ask: true, "OK") { }

    public MessageWindow(string title, string message, bool ask, string okText)
    {
        InitializeComponent();
        WindowFrameBehavior.Attach(this, Frame);

        Header.Title = title;
        MessageText.Text = message;
        OkButton.Content = okText;
        CancelButton.IsVisible = ask;
        if (!ask)
            OkButton.Margin = default;

        Loaded += (_, _) => OkButton.Focus();
    }

    /// <summary>Yes/No-style confirmation; true when confirmed.</summary>
    public static async Task<bool> AskAsync(Window? owner, string title, string message,
                                            string? okText = null)
    {
        var window = new MessageWindow(title, message, ask: true, okText ?? Loc.T("Удалить"));
        var target = ResolveOwner(owner);
        if (target is null)
            return false;

        if (owner is null)
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        return await window.ShowDialog<bool>(target);
    }

    public static async Task InfoAsync(Window? owner, string title, string message)
    {
        var window = new MessageWindow(title, message, ask: false, "OK");
        var target = ResolveOwner(owner);
        if (target is null)
            return;

        if (owner is null)
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        await window.ShowDialog(target);
    }

    private static Window? ResolveOwner(Window? owner) =>
        owner ?? (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)
            ?.MainWindow;

    private void Ok_Click(object? sender, RoutedEventArgs e) => Close(true);

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
