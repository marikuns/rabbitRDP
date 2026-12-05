using System.Diagnostics;

namespace RabbitRDP;

/// <summary>Community and donation links shared by the title bar and dialogs.</summary>
internal static class SupportLinks
{
    public const string Boosty = "https://boosty.to/rabbitrdp";
    public const string Telegram = "https://t.me/rabbitRDP";
    public const string Pricing = "https://rabbitrdp.ru/#pricing";

    public static void Open(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.WriteRaw("WARN", $"cannot open support link '{url}': {ex.Message}");
        }
    }
}
