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
    long BytesGraphics)
{
    /// <summary>
    /// Best available received-byte counter for the bitrate. RDPGFX payload
    /// counters also grow for graphics delivered over the UDP tunnel, where
    /// the transport counter can stay almost flat.
    /// </summary>
    public long EffectiveBytesReceived => Math.Max(BytesReceived, BytesGraphics);
}
