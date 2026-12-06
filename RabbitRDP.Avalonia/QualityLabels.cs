namespace RabbitRDP.Avalonia;

/// <summary>Russian quality-preset labels for the Avalonia client.</summary>
internal static class QualityLabels
{
    public static string DisplayName(string? profile) => profile?.Trim().ToLowerInvariant() switch
    {
        QualityPresets.Internet => "Интернет",
        QualityPresets.Low => "Слабый канал",
        QualityPresets.Custom => "Свой",
        _ => "LAN",
    };
}
