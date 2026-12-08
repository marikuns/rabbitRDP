using FluentIcons.Common;

namespace RabbitRDP;

/// <summary>
/// Semantic icon map shared by every window. Views reference these names, so
/// replacing the icon set later only touches this file.
/// </summary>
public static class Icons
{
    // window chrome
    public const Symbol Minimize = Symbol.Subtract;
    public const Symbol Maximize = Symbol.Square;
    public const Symbol Restore = Symbol.SquareMultiple;
    public const Symbol Close = Symbol.Dismiss;

    // control bar / navigation
    public const Symbol Connections = Symbol.PlugConnected;
    public const Symbol Connect = Symbol.PlugConnected;
    public const Symbol Settings = Symbol.Settings;
    public const Symbol Fullscreen = Symbol.FullScreenMaximize;
    public const Symbol Pin = Symbol.Pin;
    public const Symbol Unpin = Symbol.PinOff;
    public const Symbol PanelKeep = Symbol.Eye;
    public const Symbol PanelUnkeep = Symbol.EyeOff;
    public const Symbol Fit = Symbol.ArrowFit;
    public const Symbol SizeToWindow = Symbol.ArrowMinimize;
    public const Symbol ConnectionInfo = Symbol.DataUsage;
    public const Symbol Reconnect = Symbol.ArrowClockwise;
    public const Symbol Disconnect = Symbol.Power;

    // session capability indicators
    public const Symbol AudioPlayback = Symbol.Speaker2;
    public const Symbol AudioCapture = Symbol.Mic;
    public const Symbol Clipboard = Symbol.Clipboard;
    public const Symbol Printers = Symbol.Print;

    // settings sections
    public const Symbol Connection = Symbol.PlugConnected;
    public const Symbol Desktop = Symbol.Desktop;
    public const Symbol Display = Symbol.Window;
    public const Symbol Quality = Symbol.Gauge;
    public const Symbol Audio = Symbol.Speaker2;
    public const Symbol Advanced = Symbol.Wrench;
    public const Symbol Palette = Symbol.Color;

    // common actions
    public const Symbol Add = Symbol.Add;
    public const Symbol Delete = Symbol.Delete;
    public const Symbol Copy = Symbol.Copy;
    public const Symbol Save = Symbol.Save;
    public const Symbol ChevronLeft = Symbol.ChevronLeft;
    public const Symbol ChevronRight = Symbol.ChevronRight;
    public const Symbol More = Symbol.MoreHorizontal;
    public const Symbol Heart = Symbol.Heart;
    public const Symbol Send = Symbol.Send;
    public const Symbol Link = Symbol.Link;
    public const Symbol Update = Symbol.ArrowSync;

    // dialogs / status
    public const Symbol Keyboard = Symbol.Keyboard;
    public const Symbol Debug = Symbol.Bug;
    public const Symbol Info = Symbol.Info;
    public const Symbol Check = Symbol.Checkmark;
    public const Symbol Warning = Symbol.Alert;
    public const Symbol Eye = Symbol.Eye;
    public const Symbol EyeOff = Symbol.EyeOff;
}
