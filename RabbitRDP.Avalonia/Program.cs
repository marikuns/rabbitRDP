using System;
using Avalonia;
using Avalonia.Fonts.Inter;
using Rdp.Shared;

namespace RabbitRDP.Avalonia;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        Log.Init("rabbitrdp");
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
