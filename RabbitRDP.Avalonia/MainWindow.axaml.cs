using Avalonia.Controls;
using RabbitRDP.Avalonia.Controls;

namespace RabbitRDP.Avalonia;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        WindowFrameBehavior.Attach(this, Frame);
    }
}
