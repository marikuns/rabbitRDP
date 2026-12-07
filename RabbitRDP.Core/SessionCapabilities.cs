namespace Rdp.Shared;

/// <summary>
/// Features negotiated for the current RDP session. Mirrors the native
/// <c>SRDP_CAP_*</c> mask reported by <see cref="Native.srdp_capabilities"/>.
/// </summary>
[Flags]
public enum SessionCapabilities
{
    None = 0,
    AudioPlayback = 1 << 0,
    AudioCapture = 1 << 1,
    Clipboard = 1 << 2,
    Printers = 1 << 3,
    /// <summary>At least one clipboard text exchange succeeded in this session.</summary>
    ClipboardVerified = 1 << 4,
    /// <summary>The display control channel is up and the server sent its caps.</summary>
    DisplayControl = 1 << 5,
}

/// <summary>Why a capability is or is not usable in the current session.</summary>
public enum CapabilityStatus
{
    /// <summary>The session is still connecting; the capability is not decided yet.</summary>
    Pending,
    /// <summary>The channel is up, but no successful data exchange was observed yet.</summary>
    Negotiated,
    /// <summary>Enabled in the profile, negotiated with the server and verified.</summary>
    Available,
    /// <summary>The user disabled the capability in the connection profile.</summary>
    DisabledByProfile,
    /// <summary>Enabled in the profile, but the server did not accept the channel.</summary>
    UnsupportedByServer,
    /// <summary>The client does not implement this capability yet (printers).</summary>
    NotImplemented,
}

/// <summary>
/// Snapshot of the capability state used by the window chrome. Keeps the
/// profile switches and the live connection state together so both clients
/// resolve the same status without duplicating the rules.
/// </summary>
public readonly record struct SessionCapabilityState(
    SessionCapabilities Capabilities,
    bool AudioEnabled,
    bool MicrophoneEnabled,
    bool ClipboardEnabled,
    bool Connected)
{
    public CapabilityStatus Resolve(SessionCapabilities capability)
    {
        // Printer redirection (rdpdr + printer device) is not implemented.
        if (capability == SessionCapabilities.Printers)
            return CapabilityStatus.NotImplemented;

        var enabled = capability switch
        {
            SessionCapabilities.AudioPlayback => AudioEnabled,
            SessionCapabilities.AudioCapture => MicrophoneEnabled,
            SessionCapabilities.Clipboard => ClipboardEnabled,
            // display control has no profile switch: it is used whenever the
            // server negotiates the channel and caps.
            SessionCapabilities.DisplayControl => true,
            _ => false,
        };

        if (!enabled)
            return CapabilityStatus.DisabledByProfile;
        if (!Connected)
            return CapabilityStatus.Pending;
        if ((Capabilities & capability) == 0)
            return CapabilityStatus.UnsupportedByServer;

        // Clipboard is only "available" after a real text exchange; a bare
        // channel connection does not prove that copy/paste works.
        if (capability == SessionCapabilities.Clipboard &&
            (Capabilities & SessionCapabilities.ClipboardVerified) == 0)
            return CapabilityStatus.Negotiated;

        return CapabilityStatus.Available;
    }
}
