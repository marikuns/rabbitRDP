namespace RabbitRDP;

/// <summary>
/// Configuration bounds and eligibility rules for automatic reconnection after
/// an unexpected connection loss (Pro/VIP only).
/// </summary>
public static class AutoReconnectPolicy
{
    public const int MinSeconds = 5;
    public const int MaxSeconds = 300;
    public const int DefaultSeconds = 30;

    public static int NormalizeSeconds(int seconds) =>
        Math.Clamp(seconds, MinSeconds, MaxSeconds);

    public static bool CanStart(bool isPaid, bool settingEnabled, bool wasConnected,
                                DisconnectReasonKind reason) =>
        isPaid
        && settingEnabled
        && wasConnected
        && reason is DisconnectReasonKind.ConnectionLost or DisconnectReasonKind.SessionEnded;
}
