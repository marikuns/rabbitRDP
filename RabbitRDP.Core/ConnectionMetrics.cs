namespace Rdp.Shared;

/// <summary>
/// Snapshot of the current session's network and graphics metrics.
/// Zero values mean “not available yet”.
/// </summary>
public readonly record struct ConnectionMetrics(
    int RttMs,
    int RttBaseMs,
    long BytesReceived,
    long BytesSent,
    int BandwidthKbps,
    bool UdpActive,
    long FramesTotal,
    long BytesGraphics);
