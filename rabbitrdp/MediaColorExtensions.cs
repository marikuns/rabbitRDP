using System.Windows.Media;

namespace RabbitRDP;

/// <summary>Converts between the portable core color and WPF's <see cref="Color"/>.</summary>
internal static class MediaColorExtensions
{
    public static Color ToMediaColor(this RgbColor color) =>
        Color.FromArgb(color.A, color.R, color.G, color.B);
}
