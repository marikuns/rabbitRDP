using System.Windows.Forms;

namespace RabbitRDP;

/// <summary>Local monitor rectangles in device pixels (Windows/WPF client).</summary>
internal static class LocalScreens
{
    public static List<MonitorLayout> Capture()
    {
        var screens = Screen.AllScreens;
        var result = new List<MonitorLayout>(Math.Min(screens.Length, 16));
        var virtualBounds = SystemInformation.VirtualScreen;
        for (var i = 0; i < screens.Length && result.Count < 16; i++)
        {
            var bounds = screens[i].Bounds;
            result.Add(new MonitorLayout(
                bounds.X - virtualBounds.X,
                bounds.Y - virtualBounds.Y,
                bounds.Width,
                bounds.Height,
                screens[i].Primary));
        }
        return result;
    }
}
