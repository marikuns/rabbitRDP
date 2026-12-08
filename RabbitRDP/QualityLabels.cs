using RabbitRDP.Localization;
namespace RabbitRDP;

/// <summary>Russian quality-preset labels for the Avalonia client.</summary>
internal static class QualityLabels
{
    public static string DisplayName(string? profile) => profile?.Trim().ToLowerInvariant() switch
    {
        QualityPresets.Internet => Loc.T("Интернет"),
        QualityPresets.Low => Loc.T("Слабый канал"),
        QualityPresets.Custom => Loc.T("Свой"),
        _ => "LAN",
    };
}
