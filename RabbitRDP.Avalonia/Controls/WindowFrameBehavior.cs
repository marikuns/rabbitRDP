using Avalonia.Controls;
using Avalonia.Media;

namespace RabbitRDP.Avalonia.Controls;

/// <summary>
/// Makes the rounded <c>windowFrame</c> actually shape the window. When the
/// platform/compositor cannot do transparency, falls back to an opaque window
/// with the same inner layout (square outer corners, no shadow).
/// </summary>
public static class WindowFrameBehavior
{
    private static readonly IBrush FallbackBackground = new SolidColorBrush(Color.Parse("#141418"));

    public static void Attach(Window window, Border frame)
    {
        void Apply()
        {
            if (window.ActualTransparencyLevel != WindowTransparencyLevel.None)
                return;

            window.Background = FallbackBackground;
            frame.Margin = default;
            frame.BoxShadow = default;
        }

        if (window.IsVisible)
            Apply();
        else
            window.Opened += (_, _) => Apply();
    }
}
