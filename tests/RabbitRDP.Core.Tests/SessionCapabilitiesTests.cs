using Rdp.Shared;

namespace RabbitRDP.Core.Tests;

public sealed class SessionCapabilitiesTests
{
    private static SessionCapabilityState State(SessionCapabilities caps, bool connected,
                                                bool audio = true, bool microphone = true,
                                                bool clipboard = true) =>
        new(caps, audio, microphone, clipboard, connected);

    [Fact]
    public void EnabledAndConnectedCapabilityIsAvailable()
    {
        var state = State(SessionCapabilities.AudioPlayback | SessionCapabilities.AudioCapture |
                          SessionCapabilities.Clipboard |
                          SessionCapabilities.ClipboardVerified, connected: true);

        Assert.Equal(CapabilityStatus.Available,
                     state.Resolve(SessionCapabilities.AudioPlayback));
        Assert.Equal(CapabilityStatus.Available,
                     state.Resolve(SessionCapabilities.AudioCapture));
        Assert.Equal(CapabilityStatus.Available,
                     state.Resolve(SessionCapabilities.Clipboard));
    }

    [Fact]
    public void ClipboardChannelWithoutTransferIsNegotiated()
    {
        var state = State(SessionCapabilities.Clipboard, connected: true);

        Assert.Equal(CapabilityStatus.Negotiated,
                     state.Resolve(SessionCapabilities.Clipboard));
    }

    [Fact]
    public void ClipboardTransferMarksCapabilityAvailable()
    {
        var state = State(SessionCapabilities.Clipboard |
                          SessionCapabilities.ClipboardVerified, connected: true);

        Assert.Equal(CapabilityStatus.Available,
                     state.Resolve(SessionCapabilities.Clipboard));
    }

    [Fact]
    public void DisabledProfileCapabilityWinsOverNegotiation()
    {
        var state = State(SessionCapabilities.AudioPlayback, connected: true, audio: false);

        Assert.Equal(CapabilityStatus.DisabledByProfile,
                     state.Resolve(SessionCapabilities.AudioPlayback));
    }

    [Fact]
    public void EnabledButNotNegotiatedCapabilityIsUnsupportedByServer()
    {
        var state = State(SessionCapabilities.None, connected: true);

        Assert.Equal(CapabilityStatus.UnsupportedByServer,
                     state.Resolve(SessionCapabilities.Clipboard));
    }

    [Fact]
    public void CapabilityIsPendingWhileDisconnected()
    {
        var state = State(SessionCapabilities.Clipboard, connected: false);

        Assert.Equal(CapabilityStatus.Pending, state.Resolve(SessionCapabilities.Clipboard));
    }

    [Fact]
    public void PrintersAreAlwaysNotImplemented()
    {
        var connected = State(SessionCapabilities.Printers, connected: true);
        var disconnected = State(SessionCapabilities.None, connected: false);

        Assert.Equal(CapabilityStatus.NotImplemented,
                     connected.Resolve(SessionCapabilities.Printers));
        Assert.Equal(CapabilityStatus.NotImplemented,
                     disconnected.Resolve(SessionCapabilities.Printers));
    }
}
