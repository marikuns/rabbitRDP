namespace RabbitRDP;

/// <summary>High-level cause of a session state transition to disconnected/error.</summary>
public enum DisconnectReasonKind
{
    AnotherUser,
    IdleTimeout,
    Logoff,
    ServerError,
    AccessDenied,
    ConnectFailed,
    ConnectionLost,
    SessionEnded,
}

/// <summary>
/// Classifies the FreeRDP error info text shared by the monitor overlay and the
/// auto-reconnect policy. The text is matched case-insensitively because the
/// engine reports reasons in English and some servers/localizations use Russian.
/// </summary>
public static class DisconnectReasonClassifier
{
    public static DisconnectReasonKind Classify(int state, string? info, bool wasConnected)
    {
        var reason = info?.Trim() ?? "";

        if (Contains(reason, "another user") || Contains(reason, "other connection") ||
            Contains(reason, "another connection") || Contains(reason, "другой пользователь"))
            return DisconnectReasonKind.AnotherUser;

        if (Contains(reason, "idle timeout") || Contains(reason, "тайм-аут"))
            return DisconnectReasonKind.IdleTimeout;

        if (Contains(reason, "logoff") || Contains(reason, "log off") ||
            Contains(reason, "заверш"))
            return DisconnectReasonKind.Logoff;

        if (Contains(reason, "out of memory") || Contains(reason, "driver") ||
            Contains(reason, "crash") || Contains(reason, "not ready"))
            return DisconnectReasonKind.ServerError;

        if (Contains(reason, "denied") || Contains(reason, "privileges") ||
            Contains(reason, "not allowed"))
            return DisconnectReasonKind.AccessDenied;

        if (!wasConnected)
            return DisconnectReasonKind.ConnectFailed;

        return state == 3
            ? DisconnectReasonKind.ConnectionLost
            : DisconnectReasonKind.SessionEnded;
    }

    private static bool Contains(string text, string value) =>
        text.Contains(value, StringComparison.OrdinalIgnoreCase);
}
